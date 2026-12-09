using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TankFlow.Domain.Production;
using TankFlow.Infrastructure.Persistence;

namespace TankFlow.API.Intelligence;

internal sealed class AnalysisLimit : Exception;
internal sealed class UnknownOrder : Exception;
internal sealed class FactoryAnalysis(TankFlowDbContext db, string role, DateOnly today,
    Func<CancellationToken, Task<ILookup<string,string>>> coverage, CancellationToken ct)
{
    const int Max=10000;
    record Order(Guid Id,string Number,string Product,int Qty,ProductionOrderStatus Status,DateTime Created,DateTime? Start,DateTime? End,double Plan);
    sealed record Stored(string Id,string ParentId,string Payload);
    record Item(string Id,string Parent,JsonElement Data)
    {
        public string? S(string key)=>Data.TryGetProperty(key,out var p)?p.ToString():null;
        public double? N(string key)=>double.TryParse(S(key),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)&&double.IsFinite(n)?n:null;
    }
    readonly Dictionary<string,List<Item>> cache=new();
    List<Order> orders=[];
    static List<T> Bounded<T>(List<T> rows)=>rows.Count>Max?throw new AnalysisLimit():rows;
    async Task<List<Item>> Items(string type)
    {
        if(cache.TryGetValue(type,out var list))return list;
        var rows=Bounded(await db.Database.SqlQuery<Stored>($"SELECT Id, ParentId, Payload FROM TankFlowCustomRecords WHERE RecordType={type} ORDER BY UpdatedAt DESC,Id LIMIT {Max+1}").ToListAsync(ct));
        return cache[type]=rows.Select(r=>new Item(r.Id,r.ParentId,JsonSerializer.Deserialize<JsonElement>(r.Payload))).ToList();
    }
    static DateOnly? Day(string? s)=>s?.Length>=10 && DateOnly.TryParseExact(s[..10],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d:null;
    static string Num(double x)=>x.ToString("0.##",CultureInfo.GetCultureInfo("pt-BR"));
    static string Date(DateOnly d)=>d.ToString("dd/MM/yyyy");
    static IntelRow Row(Order o,string fact,string action,string src)=>new(o.Number,fact,action,src,o.Id.ToString(),"op");
    static readonly string[] Categories="indice proposta-tecnica-comercial desenho-projeto memorial-calculo eps-rqs-cqs-soldador calibracao-maquina-solda certificados-materiais consumiveis-solda relatorio-dimensional relatorio-lp relatorio-hidrostatico relatorio-pneumatico certificado-garantia art-obra-servico art-projeto".Split();
    public async Task<IntelAnswer> Run(IntelTool tool,string? number)
    {
        orders=Bounded(await db.ProductionOrders.AsNoTracking().OrderBy(o=>o.OrderNumber).Select(o=>new Order(o.Id,o.OrderNumber,o.ProductCode,o.Quantity,o.Status,o.CreatedAt,o.ActualStartDate,o.ActualEndDate,o.Operations.Sum(p=>(double)p.StandardHours))).Take(Max+1).ToListAsync(ct));
        var selected=orders.Where(o=>number==null || o.Number.Equals(number,StringComparison.OrdinalIgnoreCase)).ToList();
        if(number!=null && selected.Count==0)throw new UnknownOrder();
        var meta=(await Items("order-meta")).ToLookup(r=>r.Parent);
        var state=(await Items("archive-state")).ToLookup(r=>r.Parent);
        var hidden=(await Items("completed-hidden")).Select(r=>r.Parent).ToHashSet();
        var active=selected.Where(o=>!hidden.Contains(o.Id.ToString()) && state[o.Id.ToString()].FirstOrDefault()?.S("status")!="closed" &&
            o.Status!=ProductionOrderStatus.Cancelled && (o.Status!=ProductionOrderStatus.Completed || state[o.Id.ToString()].FirstOrDefault()?.S("status")=="reopened")).ToList();
        DateOnly? Due(Order o)=>Day(meta[o.Id.ToString()].FirstOrDefault()?.S("dateEnd"));
        var rows=new List<IntelRow>(); var notes=new List<string>();
        async Task Query(string key, bool alerts=false)
        {
            if(!IntelCatalog.Allowed(IntelCatalog.Tools.Single(t=>t.Id==key),role))return;
            ct.ThrowIfCancellationRequested();
            switch(key){
            case "daily":case "weekly":
                var first=key=="daily"?today:today.AddDays(-6);
                notes.Add($"Movimentação de {Date(first)} a {Date(today)}, por data local de abertura ou conclusão.");
                foreach(var o in selected){
                    bool In(DateTime d){var date=DateOnly.FromDateTime(DateTime.SpecifyKind(d,DateTimeKind.Utc).ToLocalTime());return date>=first && date<=today;}
                    if(In(o.Created))rows.Add(Row(o,$"Aberta em {o.Created:dd/MM/yyyy} (UTC)","Acompanhar o planejamento.","OP · abertura"));
                    if(o.Status==ProductionOrderStatus.Completed && o.End is {} e && In(e))rows.Add(Row(o,$"Concluída em {e:dd/MM/yyyy} (UTC)","Conferir o fechamento.","OP · conclusão"));
                }
                var laborDates=(await Items("order-labor")).ToLookup(i=>i.Parent);
                foreach(var o in selected){
                    var logs=laborDates[o.Id.ToString()].Where(l=>Day(l.S("workDate")??l.S("date")) is {} d && d>=first&&d<=today).ToList();
                    if(logs.Count==0)continue;
                    var hours=logs.Select(l=>l.N("hours")??l.N("Hours")).ToList();
                    rows.Add(Row(o,hours.All(h=>h>0)?$"{Num(hours.Sum()??0)} h apontadas no período":"Apontamentos com horas incompletas","Conferir os lançamentos por dia.","Mão de obra / data de trabalho"));
                } break;
            case "late":case "risk":case "missing":
                notes.Add(key=="risk"?"Triagem por regra: HOLD ou entrega em até 7 dias (inclui vencidas); sinal de atenção fundamentado no cadastro; confiança preditiva não quantificada.":key=="late"?"OP ativa com fim previsto anterior a hoje.":"OP ativa sem data final de planejamento válida.");
                foreach(var o in active.OrderBy(o=>Due(o)??DateOnly.MaxValue)){
                    var due=Due(o);int? days=due?.DayNumber-today.DayNumber;bool hold=o.Status==ProductionOrderStatus.OnHold;
                    if(key=="late" && !(days<0) || key=="risk"&&!hold&&!(days<=7) || key=="missing"&&due!=null)continue;
                    var work=meta[o.Id.ToString()].FirstOrDefault()?.S("projectWork");
                    var reason=(hold?"HOLD · ":"")+(days is null?"Sem prazo válido":days<0?$"{-days} dias em atraso":$"Entrega em {days} dia(s)")+(due is {} d?" · "+Date(d):"");
                    rows.Add(Row(o,reason+(string.IsNullOrWhiteSpace(work)?"":" · classe documental "+work),hold?"Revisar o bloqueio com o responsável.":"Conferir o prazo com o PCP.","Planejamento da OP"));
                }break;
            case "effort":case "overrun":case "cost":
                var labor=(await Items("order-labor")).ToLookup(x=>x.Parent);
                notes.Add(key=="cost"?"Soma de custos informados nos lançamentos; ausência de valor não significa custo zero.":"Horas-padrão das operações PCP × horas de mão de obra da OP, como no Dashboard. Não é uma comparação entre operadores.");
                foreach(var o in selected){
                    var logs=labor[o.Id.ToString()].ToList();
                    var nums=logs.Select(l=>key=="cost"?l.N("totalCost")??l.N("hours")*l.N("hourlyRate"):l.N("hours")??l.N("Hours")).ToList();
                    bool known=nums.Count>0 && nums.All(n=>key=="cost"?n>=0:n>0); double actual=nums.Sum()??0;
                    if(key=="overrun" && (!known||o.Plan<=0||actual<=o.Plan))continue;
                    if(key=="cost" && !logs.Any())continue;
                    rows.Add(Row(o,key=="cost"?(known?$"R$ {Num(actual)}":"Lançamentos com custo incompleto"):$"Previstas: {(o.Plan>0?Num(o.Plan):"sem base")} h · apontadas: {(known?Num(actual):"sem base completa")} h"+
                        (known && o.Plan>0?$" · consumo: {Num(100*actual/o.Plan)}%":"")+(key=="effort" && o.Status==ProductionOrderStatus.Completed && known && actual>0 && o.Plan>0?$" · índice final previsto/apontado: {Num(100*o.Plan/actual)}%":""),
                        known&&o.Plan>0&&actual>o.Plan&&key!="cost"?"Revisar os apontamentos e o planejamento.":"Conferir os registros da OP.","Operações PCP / mão de obra"));
                } break;
            case "forecast":
                notes.Add("Estimativa: mediana dos dias corridos entre início real e conclusão de OPs anteriores do mesmo produto e quantidade, já concluídas antes do início da OP analisada. Mínimo de 3 exemplos; até os 30 mais recentes. Confiança qualitativa, sem probabilidade calibrada; mudanças de roteiro ou turno reduzem a comparabilidade.");
                var byProduct=orders.Where(h=>h.Status==ProductionOrderStatus.Completed && h.Start.HasValue && h.End>h.Start && !string.IsNullOrWhiteSpace(h.Product))
                    .GroupBy(h=>(h.Product,h.Qty)).ToDictionary(g=>g.Key,g=>g.OrderBy(h=>h.End).ToArray());
                foreach(var o in active){
                    ct.ThrowIfCancellationRequested();
                    var group=byProduct.GetValueOrDefault((o.Product,o.Qty))??[];
                    int lo=0,hi=group.Length;
                    while(lo<hi){int mid=lo+(hi-lo)/2;if(group[mid].End<=o.Start)lo=mid+1;else hi=mid;}
                    var sample=group.Skip(Math.Max(0,lo-30)).Take(Math.Min(30,lo))
                        .Select(h=>(Days:(h.End!.Value-h.Start!.Value).TotalDays,h.Number)).OrderBy(h=>h.Days).ToArray();
                    string finding;
                    if(o.Start==null || sample.Length<3 || o.Status==ProductionOrderStatus.OnHold)finding=$"Sem previsão · {sample.Length} comparáveis; requer início real, ausência de HOLD e amostra suficiente.";
                    else{
                        double median=(sample[(sample.Length-1)/2].Days+sample[sample.Length/2].Days)/2;
                        var target=DateOnly.FromDateTime(o.Start.Value.AddDays(median));
                        var confidence=sample.Length>=8 && sample[^1].Days-sample[0].Days<=median/2?"moderada":"baixa";
                        finding=$"Estimativa de referência: {Date(target)} · mediana {Num(median)} dias · n={sample.Length} · confiança {confidence} · amostra: {string.Join(", ",sample.Take(5).Select(s=>s.Number))}"+
                            (target<today?" · data de referência já ultrapassada; replanejar.":"");
                    }
                    rows.Add(Row(o,finding,"Validar a estimativa com o PCP antes de assumir uma data.","Histórico real por produto e quantidade"));
                }break;
            case "bottleneck":
                var steps=(await Items("order-process")).ToLookup(s=>s.Parent);
                notes.Add("Ranking por número de etapas abertas impedidas ou com prazo vencido em cada OP; não mede capacidade instalada.");
                var delayed=active.Select(o=>(o,b:steps[o.Id.ToString()].Where(s=>s.S("status")!="Concluído" && (!string.IsNullOrWhiteSpace(s.S("impediment")) || Day(s.S("plannedEnd"))<today)).ToList())).Where(x=>x.b.Count>0).OrderByDescending(x=>x.b.Count);
                foreach(var (o,b) in delayed)rows.Add(Row(o,$"{b.Count} etapa(s) · "+string.Join(", ",b.Take(4).Select(x=>x.S("processName"))),"Abrir o roteiro e revisar o primeiro impedimento.","Etapas do roteiro"));
                break;
            case "quality":
                var inspections=db.Inspections.AsNoTracking().AsQueryable();
                if(number!=null){var id=selected.Single().Id;inspections=inspections.Where(i=>i.ProductionOrderId==id);}
                var inspect=Bounded(await inspections.OrderByDescending(i=>i.InspectedAt).Select(i=>new {i.ProductionOrderId,i.InspectionNumber,i.Result,i.InspectedAt}).Take(Max+1).ToListAsync(ct));
                var index=selected.ToDictionary(o=>o.Id);
                notes.Add("Inspeções registradas, mais recentes primeiro. O resultado vem do SGQ.");
                foreach(var i in inspect)if(index.TryGetValue(i.ProductionOrderId,out var o))rows.Add(Row(o,$"{i.InspectionNumber} · {i.Result} · {i.InspectedAt:dd/MM/yyyy}","Conferir a inspeção no histórico da OP.","Inspeções SGQ"));
                break;
            case "documents":
                var models=(await Items("databook-model")).ToLookup(m=>m.Parent);
                var files=await coverage(ct);
                notes.Add("Pastas do modelo da OP × arquivos fisicamente disponíveis, com os vínculos de materiais, soldagem e LP do Data Book. OPs futuras excluídas. Presença não é aprovação documental.");
                foreach(var o in active){
                    var id=o.Id.ToString();if(Day(meta[id].FirstOrDefault()?.S("dateStart"))>today)continue;
                    var keys=Categories.AsEnumerable();
                    var model=models[id].FirstOrDefault();
                    if(model!=null && model.Data.TryGetProperty("keys",out var k)){
                        if(k.ValueKind==JsonValueKind.String && !string.IsNullOrWhiteSpace(k.GetString()))k=JsonSerializer.Deserialize<JsonElement>(k.GetString()!);
                        if(k.ValueKind==JsonValueKind.Array && k.GetArrayLength()>0)keys=Categories.Intersect(k.EnumerateArray().Select(v=>v.ToString()));
                    }
                    var missing=keys.Except(files[id],StringComparer.OrdinalIgnoreCase).ToArray();
                    if(missing.Length>0)rows.Add(Row(o,$"{missing.Length} pasta(s) sem arquivo: "+string.Join(", ",missing),"Conferir as pastas no Data Book.","Modelo / anexos disponíveis"));
                }break;
            case "inputs":
                var materials=(await Items("order-material")).ToLookup(i=>i.Parent);var welders=(await Items("order-welder")).ToLookup(i=>i.Parent);
                notes.Add("Contagem de vínculos cadastrados, não quantidade liberada nem execução de solda.");
                foreach(var o in selected){var id=o.Id.ToString();int m=materials[id].Count(),w=welders[id].Count();if(m+w>0)rows.Add(Row(o,$"{m} registro(s) de materiais · {w} vínculo(s) de soldadores","Conferir os vínculos na ficha.","Materiais / Soldagem"));}
                break;
            case "calibration":case "maintenance":case "maintenance-repeat":
                var archived=(await Items("equipment-archive")).Select(i=>i.S("originalType")+":"+(i.S("originalId")??i.Parent)).ToHashSet();
                foreach(var type in key=="calibration"?new[]{"equipment-calibration","calibration-equipment"}:new[]{"machine-maintenance"}){
                    var cats=type=="calibration-equipment"?null:(await Items(type=="machine-maintenance"?"machine-category":"equipment-category")).Select(i=>i.Id).ToHashSet();
                    var hist=key=="maintenance-repeat"?(await Items("equipment-calibration-history")).Where(i=>i.S("equipmentType")==type && i.S("calibrationDate")!=i.S("previousCalibrationDate")).ToLookup(i=>i.Parent):null;
                    foreach(var asset in await Items(type)){
                        if(archived.Contains(type+":"+asset.Id)||cats!=null&&!cats.Contains(asset.S("categoryId")??""))continue;
                        var d=Day(asset.S("validityDate"));string finding;
                        if(hist!=null){
                            var days=hist[asset.Id].Select(h=>Day(h.S("calibrationDate"))).Where(x=>x.HasValue && x<=today).Distinct().OrderDescending().ToArray();
                            if(days.Length<2)continue;finding=$"{days.Length} datas distintas de manutenção · últimas: "+string.Join(", ",days.Take(3).Select(x=>Date(x!.Value)));
                        }else{if(d==null || (key=="calibration"&&!alerts?d>=today:d>today.AddDays(7)))continue;finding=$"{(d<today?"Vencida":"Próxima")} · {Date(d.Value)}";}
                        rows.Add(new(asset.S("tag")??asset.Id,finding,"Conferir o registro e seu histórico.",type,asset.Id,type));
                    }
                }
                notes.Add(key=="maintenance-repeat"?"Recorrência = duas ou mais datas distintas registradas no histórico da máquina. Não prova falha repetida.":"Validade de equipamentos ativos no cadastro; arquivados excluídos.");break;
            case "recurring":
                notes.Add("Reaberturas registradas na Central após uma resolução. Somente categorias permitidas neste perfil.");
                foreach(var t in await Items("pending-tracking")){
                    string[] parts=t.Parent.Split(':',2); if(parts.Length!=2 || !(t.N("reopenings")>0))continue;
                    if(parts[0]!="order" && !(role=="Admin" || role=="Qualidade" && parts[0] is "doc" or "equipment-calibration" or "calibration-equipment"))continue;
                    if(number!=null && !selected.Any(o=>o.Id.ToString()==parts[1]))continue;
                    rows.Add(new(t.S("reference")??parts[1],$"{t.N("reopenings")} reabertura(s)","Conferir o histórico da pendência.","Acompanhamento / Central",parts[1],parts[0] is "order" or "doc"?"op":parts[0]));
                }break;
            case "pending":
                await Query("risk"); if(role is "Admin" or "Qualidade"){if(number==null)await Query("calibration",true);await Query("documents");}if(role=="Admin" && number==null)await Query("maintenance");
                notes.Add("Alertas calculados na origem; registrar resolução na Central não elimina a condição que ainda existe.");break;
            case "management":
                var groups=new List<IntelRow[]>();
                foreach(var sub in new[]{"weekly","risk","documents","quality","maintenance","calibration","overrun","bottleneck"}){
                    int start=rows.Count;await Query(sub);var slice=rows.Skip(start).ToArray();groups.Add(slice);rows.RemoveRange(start,slice.Length);
                    notes.Add($"{IntelCatalog.Tools.Single(t=>t.Id==sub).Title}: {slice.Length} ocorrência(s).");
                }
                // Interleave sections so a large weekly report cannot hide other risk categories.
                for(int i=0;i<groups.Max(g=>g.Length);i++)foreach(var g in groups)if(i<g.Length)rows.Add(g[i]);
                break;
            }
        }
        await Query(tool.Id);
        return new(tool.Id,tool.Title,string.Join(" ",notes.Distinct()),DateTime.UtcNow,number??"Toda a fábrica · fontes permitidas ao perfil",rows.Count,rows.Take(100).ToList());
    }
}
