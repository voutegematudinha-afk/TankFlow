using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using TankFlow.Domain.Production;
using TankFlow.Infrastructure.Persistence;

namespace TankFlow.API.Endpoints;

internal static class FloorEndpoints
{
    internal record FloorStep(string Name, string? Owner, string? Instructions, decimal? PlannedHours, DateOnly? PlannedEnd, string? DependsOn);
    internal record FloorEntry(string Action, int Revision, string? Note, decimal? Hours);
    internal record Event(DateTime At, string Title, string? Actor, string? Detail, string? Source=null);
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static string Actor(HttpContext c) => (string)c.Items["TankFlowSessionUsername"]!;
    static string Key() => "floor-" + Guid.NewGuid().ToString("N");
    static IResult Invalid(string message) => Results.BadRequest(new { message });
    static IResult Conflict(string message) => Results.Conflict(new { message });
    // These fields also appear in older HTML templates.
    static bool Text(string? s, int max) => s == null || s.Length <= max && !s.Any(c => c is '<' or '>' || char.IsControl(c) && c is not ('\r' or '\n'));
    internal static async Task Append(TankFlowDbContext db, string parent, string title, string actor, string? detail, string? source=null)
    {
        var e = new Event(DateTime.UtcNow,title,actor,detail,source);
        await Insert(db, Key(), "floor-event", parent, JsonSerializer.Serialize(e,Json));
    }
    static Task<int> Insert(TankFlowDbContext db,string key,string type,string parent,string payload) =>
        db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO TankFlowCustomRecords (Id,RecordType,ParentId,Payload,UpdatedAt) VALUES ({key},{type},{parent},{payload},{DateTime.UtcNow.ToString("O")})");
    static IQueryable<string> Rows(TankFlowDbContext db,string type,string parent) => db.Database.SqlQuery<string>(
        $"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE ParentId={parent} AND RecordType={type} ORDER BY UpdatedAt,Id");
    static Task<string?> Row(TankFlowDbContext db,string key,string parent) => db.Database.SqlQuery<string>(
        $"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE Id={key} AND ParentId={parent} AND RecordType='order-process'").SingleOrDefaultAsync();
    internal static async Task<IResult?> Check(TankFlowDbContext db, Guid id, bool production)
    {
        var order = await db.ProductionOrders.Where(o=>o.Id==id).Select(o=>new {o.Status}).SingleOrDefaultAsync();
        if (order == null) return Results.NotFound();
        if (order.Status is ProductionOrderStatus.Completed or ProductionOrderStatus.Cancelled ||
            (await Rows(db,"archive-state",id.ToString()).ToListAsync()).Any(s=>JsonNode.Parse(s)?["status"]?.ToString()=="closed"))
            return Conflict("OP encerrada: roteiro disponível para consulta.");
        if(production && order.Status == ProductionOrderStatus.OnHold) return Conflict("OP em HOLD: fabricação bloqueada.");
        if(production && (await Rows(db,"order-meta",id.ToString()).ToListAsync()).Any(s=>DateOnly.TryParse(JsonNode.Parse(s)?["dateStart"]?.ToString(),out var start) && start>DateOnly.FromDateTime(DateTime.Today)))
            return Conflict("A fabricação ainda não atingiu a data de início prevista.");
        return null;
    }
    private sealed record LegacyItem(string Id,string Kind,string Stamp,string Description);
    internal static void MapFloor(this WebApplication app)
    {
        var group = app.MapGroup("/api/production-orders/{id:guid}/floor");
        group.AddEndpointFilter(async (context,next)=>{context.HttpContext.Response.Headers.CacheControl="no-store";return await next(context);});
        group.MapGet("", Read);
        group.MapPost("/steps", Create);
        group.MapPost("/steps/{step}/entries", Record);
    }

    static async Task<IResult> Create(Guid id, FloorStep body,TankFlowDbContext db,HttpContext ctx)
    {
        if(string.IsNullOrWhiteSpace(body.Name) || !Text(body.Name,100) || !Text(body.Owner,100) ||
           !Text(body.Instructions,1200) || body.PlannedHours is <=0 or >10000 || body.DependsOn?.Length>80)
            return Invalid("Confira nome, instruções e horas previstas da etapa.");
        await using var tx=await db.Database.BeginTransactionAsync();
        if(await Check(db,id,false) is {} denied) return denied;
        var parent=id.ToString(); var key=Key();
        if(body.DependsOn != null && (!body.DependsOn.StartsWith("floor-",StringComparison.Ordinal) || await Row(db,body.DependsOn,parent)==null))
            return Invalid("Escolha uma etapa digital anterior desta OP.");
        var payload=JsonSerializer.Serialize(new { id=key,parentId=parent,processName=body.Name.Trim(),description=body.Instructions?.Trim(),
            owner=body.Owner?.Trim(),body.PlannedHours,body.PlannedEnd,body.DependsOn,status="Pendente",approval="Não aprovado",createdAt=DateTime.UtcNow,revision=1 },Json);
        await Insert(db,key,"order-process",parent,payload);
        await Append(db,parent,"Etapa planejada",Actor(ctx),body.Name);
        await tx.CommitAsync(); return Results.Ok(new { id=key });
    }

    static async Task<IResult> Record(Guid id,string step,FloorEntry body,TankFlowDbContext db,HttpContext ctx)
    {
        if(!step.StartsWith("floor-",StringComparison.Ordinal) || step.Length>80 || !Text(body.Note,1200) ||
           body.Action is not ("start" or "finish" or "approve" or "hours" or "note" or "block" or "unblock") ||
           (body.Action=="hours" ? body.Hours is null or <=0 or >24 : body.Hours!=null) ||
           (body.Action is "note" or "block" or "unblock" && string.IsNullOrWhiteSpace(body.Note)))
            return Invalid("Ação inválida. Informe uma observação ou uma quantidade de horas válida.");
        await using var tx=await db.Database.BeginTransactionAsync();
        if(await Check(db,id,body.Action is "start" or "finish" or "hours") is {} denied) return denied;
        var parent=id.ToString(); var raw=await Row(db,step,parent);
        if(raw==null) return Results.NotFound();
        var p=JsonNode.Parse(raw)!.AsObject();
        var rev=p["revision"]!.GetValue<int>(); var finished=p["endedAt"]!=null; var started=p["startedAt"]!=null;
        if(rev!=body.Revision) return Conflict("A etapa mudou. Atualize antes de apontar.");
        if(finished && body.Action!="approve" || !finished && body.Action=="approve" || p["approval"]?.ToString()=="Aprovado")
            return Conflict("A situação da etapa não permite esta ação.");
        var blocked=p["impediment"]!=null;
        if(blocked && body.Action is "start" or "finish" or "hours" or "block" || !blocked && body.Action=="unblock" ||
           started && body.Action=="start" || !started && body.Action is "finish" or "hours") return Conflict("Confira o início e os impedimentos da etapa.");
        if(body.Action=="start" && p["dependsOn"]?.ToString() is {} dep &&
            (await Row(db,dep,parent) is not {} before || JsonNode.Parse(before)?["endedAt"]==null))
            return Conflict("Conclua a etapa anterior antes de iniciar.");
        string actor=Actor(ctx), now=DateTime.UtcNow.ToString("O"), name=p["processName"]!.ToString();
        string title;
        switch(body.Action)
        {
            case "start": p["startedAt"]=now; p["startedBy"]=actor; title="Etapa iniciada"; break;
            case "finish": p["endedAt"]=now; p["status"]="Concluído"; title="Etapa concluída"; break;
            case "approve": p["approval"]="Aprovado"; title="Etapa liberada"; break;
            case "block": p["impediment"]=body.Note; title="Impedimento registrado"; break;
            case "unblock": p.Remove("impediment"); title="Impedimento resolvido"; break;
            case "hours":
                var key=Key();
                await Insert(db,key,"order-labor",parent,JsonSerializer.Serialize(new { id=key,parentId=parent,stepId=step,workerName=actor,role=name,
                    hours=body.Hours,workDate=DateTime.Today.ToString("yyyy-MM-dd"),notes=body.Note },Json));
                title="Horas apontadas"; break;
            default: title="Observação"; break;
        }
        p["revision"]=rev+1; p["updatedAt"]=now;
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE TankFlowCustomRecords SET Payload={p.ToJsonString()}, UpdatedAt={now} WHERE Id={step} AND ParentId={parent} AND RecordType='order-process'");
        await Append(db,parent,title,actor,string.Join(" · ",new[]{name,body.Hours is {} h ? $"{h:G} h" : null,body.Note}.Where(s=>!string.IsNullOrWhiteSpace(s))));
        await tx.CommitAsync(); return Results.Ok(new { revision=rev+1 });
    }

    static async Task<IResult> Read(Guid id,TankFlowDbContext db)
    {
        var o=await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o=>o.Id==id);
        if(o==null) return Results.NotFound();
        var parent=id.ToString();
        var timeline=(await Rows(db,"floor-event",parent).ToListAsync()).Select(s=>JsonSerializer.Deserialize<Event>(s,Json)!).ToList();
        void Add(DateTime? date,string title,string? actor,string? detail)
        { if(date.HasValue) timeline.Add(new(DateTime.SpecifyKind(date.Value,DateTimeKind.Utc),title,actor,detail)); }
        var sources=timeline.Where(e=>e.Source!=null).Select(e=>e.Source).ToHashSet();
        if(!timeline.Any(e=>e.Title=="OP aberta")) Add(o.CreatedAt,"OP aberta",o.CreatedBy,o.OrderNumber);
        if(!sources.Contains("fabrication-start")) Add(o.ActualStartDate,"Início da fabricação",null,null);
        if(!timeline.Any(e=>e.Title=="OP concluída")) Add(o.ActualEndDate,"OP concluída",null,null);
        foreach(var op in o.Operations){if(!sources.Contains("start:"+op.Id)) Add(op.StartedAt,"Operação iniciada",op.OperatorId,op.Description);if(!sources.Contains("finish:"+op.Id)) Add(op.CompletedAt,"Operação finalizada",op.OperatorId,op.Description);}
        foreach(var m in o.MaterialIssues) if(!sources.Contains("material:"+m.Id)) Add(m.IssuedAt,"Material liberado",null,m.HeatNumber);
        foreach(var i in await db.Inspections.AsNoTracking().Where(i=>i.ProductionOrderId==id).ToListAsync()) Add(i.InspectedAt,"Inspeção · "+i.Result,i.CreatedBy,i.InspectionNumber+" · Inspetor: "+i.InspectorId);
        foreach(var d in await db.DataBooks.AsNoTracking().Where(d=>d.ProductionOrderId==id).ToListAsync()) Add(d.GeneratedAt,"Data Book gerado",d.GeneratedBy,d.Status);
        foreach(var s in await Rows(db,"audit-log",parent).ToListAsync()){
            var a=JsonNode.Parse(s); if(DateTime.TryParse(a?["at"]?.ToString(),null,System.Globalization.DateTimeStyles.AdjustToUniversal,out var at))
                Add(at,a?["action"]?.ToString()??"Registro",a?["user"]?.ToString(),a?["detail"]?.ToString());
        }
        // Use the recorded modification/upload date for old items; never reconstruct an author's name.
        var old=await db.Database.SqlQuery<LegacyItem>($"""
            SELECT Id,RecordType AS Kind,UpdatedAt AS Stamp,Payload AS Description FROM TankFlowCustomRecords
            WHERE ParentId={parent} AND RecordType IN ('order-material','order-welder','order-meta')
            UNION ALL SELECT a.Id,'file',a.UploadedAt,a.FileName FROM TankFlowAttachments a
            WHERE (a.ParentId={parent} AND a.ParentType IN ('databook-docs','floor-photo'))
            OR (a.ParentType IN ('material','order-welder','lp-report') AND a.ParentId IN
            (SELECT Id FROM TankFlowCustomRecords WHERE ParentId={parent} AND RecordType IN ('order-material','order-welder','lp-report')))
            """).ToListAsync();
        foreach(var item in old){
            if(sources.Contains((item.Kind=="file"?"file:":"record:")+item.Id) ||
                item.Kind=="order-meta" && timeline.Any(e=>e.Title is "Planejamento inicial" or "planejamento_alterado")) continue;
            var label=item.Kind switch {"file"=>"Documento anexado","order-meta"=>"Planejamento · última atualização disponível",
                "order-welder"=>"Soldagem · última atualização disponível",_=>"Material · última atualização disponível"};
            var detail=item.Kind=="file"?item.Description:JsonNode.Parse(item.Description)?[item.Kind switch
                {"order-welder"=>"welderName","order-material"=>"materialName",_=>"responsible"}]?.ToString();
            if(DateTime.TryParse(item.Stamp,null,System.Globalization.DateTimeStyles.AdjustToUniversal,out var date))Add(date,label,null,detail);
        }
        var steps=(await Rows(db,"order-process",parent).ToListAsync()).Select(s=>JsonNode.Parse(s)!).ToList();
        var labor=(await Rows(db,"order-labor",parent).ToListAsync()).Select(s=>JsonNode.Parse(s)!).ToList();
        foreach(var s in steps.Where(s=>s["id"]?.ToString().StartsWith("floor-")!=true)){
            foreach(var (field,label) in new[]{("createdAt","Processo cadastrado"),("startedAt","Processo iniciado"),("endedAt","Processo concluído")})
                if(DateTime.TryParse(s[field]?.ToString(),null,System.Globalization.DateTimeStyles.AdjustToUniversal,out var date)) Add(date,label,null,s["processName"]?.ToString());
        }
        return Results.Ok(new {o.OrderNumber,status=o.Status.ToString(),locked=await Check(db,id,false)!=null,steps,labor=labor.Select(l=>new {stepId=l["stepId"],hours=l["hours"]??l["Hours"],workDate=l["workDate"]??l["date"]}),
            operations=o.Operations.Select(op=>new {op.Description,op.StandardHours,op.ActualHours,op.StartedAt,op.CompletedAt}),
            timeline=timeline.OrderByDescending(e=>e.At) });
    }
}
