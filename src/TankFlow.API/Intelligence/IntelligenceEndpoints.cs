using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TankFlow.Infrastructure.Persistence;

namespace TankFlow.API.Intelligence;

internal static class IntelligenceEndpoints
{
    internal sealed record IntelRequest(string? Question,string? OrderNumber,string? Format);
    record Hit(string Actor,string Tool,string Outcome,string Format,DateTime At,long Milliseconds,string Engine,string? Model,int? InputTokens,int? OutputTokens);
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    internal static void MapIntelligence(this WebApplication app,Func<CancellationToken,Task<ILookup<string,string>>> coverage)
    {
        var group=app.MapGroup("/api/intelligence");
        var capacity=new SemaphoreSlim(3);
        group.AddEndpointFilter(async (context,next)=>{
            context.HttpContext.Response.Headers.CacheControl="no-store";
            if(!app.Configuration.GetValue("Intelligence:Enabled",true))return Results.NotFound(new {message="POLO Intelligence está desativado."});
            return await next(context);
        });
        static string Role(HttpContext c)=>(string)c.Items["TankFlowNormalizedRole"]!;
        static string Actor(HttpContext c)=>(string)c.Items["TankFlowSessionUsername"]!;
        group.MapGet("/tools",(HttpContext c)=>IntelCatalog.Tools.Where(t=>IntelCatalog.Allowed(t,Role(c))));
        group.MapGet("/history",async (TankFlowDbContext db,HttpContext c,CancellationToken ct)=>{
            var user=Actor(c);var cutoff=DateTime.UtcNow.AddDays(-30).ToString("O");
            var records=await db.Database.SqlQuery<string>($"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE RecordType='intel-audit' AND ParentId={user} AND UpdatedAt>={cutoff} ORDER BY UpdatedAt DESC LIMIT 25").ToListAsync(ct);
            return records.Select(s=>JsonSerializer.Deserialize<Hit>(s,Json)!).Where(h=>h.Outcome=="ok" && IntelCatalog.Tools.Any(t=>t.Id==h.Tool && IntelCatalog.Allowed(t,Role(c)))).Select(h=>new {h.Tool,h.At,h.Format});
        });
        group.MapGet("/audit",async (TankFlowDbContext db,HttpContext c,CancellationToken ct)=>{
            if(Role(c)!="Admin")return Results.StatusCode(403);
            var cutoff=DateTime.UtcNow.AddDays(-30).ToString("O");
            var log=await db.Database.SqlQuery<string>($"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE RecordType='intel-audit' AND UpdatedAt>={cutoff} ORDER BY UpdatedAt DESC LIMIT 100").ToListAsync(ct);
            return Results.Ok(log.Select(s=>JsonSerializer.Deserialize<Hit>(s,Json)));
        });
        group.MapPost("/query",async (IntelRequest req,TankFlowDbContext db,HttpContext c,IIntentProvider provider,CancellationToken ct)=>{
            if(!db.Database.IsSqlite())return Results.Json(new {message="A análise local desta versão requer SQLite."},statusCode:501);
            var q=req.Question?.Trim();var number=req.OrderNumber?.Trim();if(string.IsNullOrEmpty(number))number=null;
            var format=req.Format??"screen";
            if(string.IsNullOrEmpty(q)||q.Length>350||number?.Length>50||format is not ("screen" or "pdf" or "xlsx"))return Results.BadRequest(new {message="Confira a pergunta (até 350 caracteres), a OP e o formato."});
            if(!await capacity.WaitAsync(0,ct))return Results.Json(new {message="Outras análises em andamento. Tente novamente."},statusCode:429);
            try{
                var now=DateTime.UtcNow; var start=Stopwatch.StartNew();var actor=Actor(c);var role=Role(c);
                IntelPlan plan=new(null,"catalog");IntelTool? tool=null;
                var cap=Math.Clamp(app.Configuration.GetValue("Intelligence:QueriesPerMinute",12),1,60);
                var id="intel-"+Guid.NewGuid().ToString("N");var stamp=now.ToString("O");var since=now.AddMinutes(-1).ToString("O");
                void LimitHeaders()=>c.Response.Headers.RetryAfter="60";
                string Payload(string outcome)=>JsonSerializer.Serialize(new Hit(actor,tool?.Id??"unknown",outcome,format,now,start.ElapsedMilliseconds,plan.Engine,plan.Model,plan.InputTokens,plan.OutputTokens),Json);
                await using(var tx=await db.Database.BeginTransactionAsync(ct)){
                    var cutoff=now.AddDays(-30).ToString("O");
                    await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM TankFlowCustomRecords WHERE RecordType='intel-audit' AND UpdatedAt<{cutoff}",ct);
                    if(await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM TankFlowCustomRecords WHERE RecordType='intel-audit' AND ParentId={actor} AND UpdatedAt>={since}").SingleAsync(ct)>=cap){
                        LimitHeaders();return Results.Json(new{message="Limite de consultas atingido. Aguarde um minuto."},statusCode:429);}
                    await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES({id},'intel-audit',{actor},{Payload("started")},{stamp})",ct);
                    await tx.CommitAsync(ct);
                }
                string outcome="error";
                try{
                    plan=await provider.Route(q,role,ct);tool=IntelCatalog.Tools.FirstOrDefault(t=>t.Id==plan.Tool);
                    if(tool==null){outcome="unsupported";return Results.UnprocessableEntity(new {message="Não identifiquei uma consulta disponível. Escolha uma das sugestões. O assistente não executa alterações."});}
                    if(!IntelCatalog.Allowed(tool,role)){outcome="denied";return Results.Json(new {message="Consulta indisponível para seu perfil."},statusCode:403);}
                    var refMatch=System.Text.RegularExpressions.Regex.Matches(q,@"\bOP[-_/][\p{L}\p{N}_/-]+",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if(refMatch.Count>0){
                        var refs=refMatch.Select(m=>m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        if(refs.Count!=1 || number!=null && !number.Equals(refs[0],StringComparison.OrdinalIgnoreCase)){
                            outcome="scope";return Results.BadRequest(new{message="Informe uma OP por consulta e confira o filtro."});}
                        number=refs[0];
                    }
                    if(number!=null && tool.Id is "calibration" or "maintenance" or "maintenance-repeat" or "management"){
                        outcome="scope";return Results.BadRequest(new{message="Esta consulta é da fábrica. Remova o filtro de OP para continuar."});}
                    using var time=CancellationTokenSource.CreateLinkedTokenSource(ct);time.CancelAfter(TimeSpan.FromSeconds(15));
                    var result=await new FactoryAnalysis(db,role,DateOnly.FromDateTime(DateTime.Today),coverage,time.Token).Run(tool,number);
                    IResult response=format switch{
                        "pdf"=>Results.File(IntelExport.Pdf(result),"application/pdf",$"POLO-{tool.Id}.pdf"),
                        "xlsx"=>Results.File(IntelExport.Excel(result),"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",$"POLO-{tool.Id}.xlsx"),
                        _=>Results.Ok(result)};
                    outcome="ok";return response;
                }catch(ProviderUnavailable){outcome="provider-error";return Results.Json(new {message="O modelo local não está disponível. As consultas do catálogo continuam funcionando."},statusCode:503);}
                catch(UnknownOrder){outcome="not-found";return Results.NotFound(new {message="OP não encontrada. Confira o número."});}
                catch(AnalysisLimit){outcome="limit";return Results.UnprocessableEntity(new {message="Volume acima do limite desta análise local. Nenhum relatório parcial foi gerado."});}
                catch(OperationCanceledException) when(!ct.IsCancellationRequested){outcome="timeout";return Results.Json(new{message="A análise excedeu o tempo disponível. Tente novamente."},statusCode:503);}
                finally{await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE TankFlowCustomRecords SET Payload={Payload(outcome)} WHERE Id={id} AND RecordType='intel-audit'",CancellationToken.None);}
            }finally{capacity.Release();}
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(4096));
    }
}
