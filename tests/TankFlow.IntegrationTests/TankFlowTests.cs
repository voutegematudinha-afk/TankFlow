using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PdfSharp.Pdf.IO;
using TankFlow.Infrastructure.Persistence;
using TankFlow.API.Services;
using TankFlow.API.Endpoints;
using Xunit;

namespace TankFlow.IntegrationTests;

public sealed class TankFlowTests : IDisposable
{
    private readonly TestApp _app = new();
    private readonly HttpClient _client;

    public TankFlowTests() => _client = _app.CreateClient();

    private async Task Login()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { username = "teste", password = TestApp.Password });
        response.EnsureSuccessStatusCode();
        var session = await response.Content.ReadFromJsonAsync<JsonElement>();
        _client.DefaultRequestHeaders.Add("X-TankFlow-Session", session.GetProperty("token").GetString());
    }

    private async Task<Guid> CreateOrder()
    {
        var response = await _client.PostAsJsonAsync("/api/production-orders", new
        {
            orderNumber = "OP-TESTE-" + Guid.NewGuid().ToString("N"), productId = Guid.NewGuid(),
            productCode = "TQ-ÁÇ", productDescription = "Tanque de teste", quantity = 1, customerName = "Cliente São José"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> GetJson(string path) => await _client.GetFromJsonAsync<JsonElement>(path);
    private async Task Post(string path, object? body = null)
    {
        var response = await _client.PostAsJsonAsync(path, body ?? new { });
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task FloorRouteConnectsPlanningDependenciesLaborAuditAndCompletion()
    {
        await Login();
        var id=await CreateOrder(); var path=$"/api/production-orders/{id}/floor";
        async Task<string> Add(string name,string? depends=null)
        {
            var response=await _client.PostAsJsonAsync(path+"/steps",new {name,plannedHours=2.5,dependsOn=depends});
            response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        }
        var first=await Add("Preparação"); var second=await Add("Montagem",first);
        var other=await CreateOrder();
        Assert.Equal(HttpStatusCode.BadRequest,(await _client.PostAsJsonAsync($"/api/production-orders/{other}/floor/steps",new{name="Inválida",dependsOn=first})).StatusCode);
        async Task<HttpStatusCode> Act(string step,string action,int revision,double? hours=null,string? note=null)=>
            (await _client.PostAsJsonAsync(path+$"/steps/{step}/entries",new {action,revision,hours,note,actor="outro"})).StatusCode;
        Assert.Equal(HttpStatusCode.Conflict,await Act(second,"start",1));
        Assert.Equal(HttpStatusCode.OK,await Act(first,"start",1));
        Assert.Equal(HttpStatusCode.OK,await Act(first,"block",2,note:"Aguardando chapa"));
        Assert.Equal(HttpStatusCode.Conflict,await Act(first,"finish",3));
        Assert.Equal(HttpStatusCode.OK,await Act(first,"unblock",3,note:"Chapa liberada"));
        Assert.Equal(HttpStatusCode.BadRequest,await Act(first,"hours",4,-1));
        Assert.Equal(HttpStatusCode.OK,await Act(first,"hours",4,2));
        Assert.Equal(HttpStatusCode.Conflict,await Act(first,"hours",4,2));
        Assert.Equal(HttpStatusCode.OK,await Act(first,"finish",5));
        Assert.Equal(HttpStatusCode.Conflict,await Act(first,"note",6,note:"Alteração tardia"));
        Assert.Equal(HttpStatusCode.OK,await Act(first,"approve",6));
        Assert.Equal(HttpStatusCode.OK,await Act(second,"start",1));
        Assert.Equal(HttpStatusCode.OK,await Act(second,"finish",2));
        Assert.Equal(HttpStatusCode.OK,await Act(second,"approve",3));
        Assert.Equal(HttpStatusCode.Conflict,(await _client.PostAsJsonAsync("/api/custom-records/order-process",new{id=first,parentId=id,processName="Troca"})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await _client.DeleteAsync("/api/custom-records/order-process/"+first)).StatusCode);
        await Post($"/api/production-orders/{id}/complete");
        Assert.Equal(HttpStatusCode.Conflict,(await _client.PostAsJsonAsync(path+"/steps",new{name="Extra"})).StatusCode);
        var state=await GetJson(path);
        Assert.True(state.GetProperty("locked").GetBoolean());
        Assert.Equal(2,state.GetProperty("steps").GetArrayLength());
        Assert.Equal(2,state.GetProperty("labor")[0].GetProperty("hours").GetDouble());
        Assert.Single((await GetJson("/api/custom-records/order-labor?parentId="+id)).EnumerateArray());
        Assert.Contains(state.GetProperty("timeline").EnumerateArray(), e=>e.GetProperty("title").GetString()=="Horas apontadas" && e.GetProperty("actor").GetString()=="teste");
        Assert.Empty((await GetJson($"/api/production-orders/{other}/floor")).GetProperty("steps").EnumerateArray());
    }

    [Fact]
    public async Task IntelligenceAnalysesMatchSourceRecordsAndExcludeArchivedAssets()
    {
        await Login();var id=await CreateOrder();var number=(await GetJson($"/api/production-orders/{id}")).GetProperty("orderNumber").GetString();
        var category=Guid.NewGuid().ToString();var equip=Guid.NewGuid().ToString();var old=DateTime.Today.AddDays(-9).ToString("yyyy-MM-dd");
        await Post("/api/custom-records/equipment-category",new{id=category});
        await Post("/api/custom-records/equipment-calibration",new{id=equip,tag="TAG-TEST",categoryId=category,validityDate=old});
        await Post("/api/custom-records/order-labor",new{id=Guid.NewGuid(),parentId=id,hours=9000,workDate=DateTime.Today.ToString("yyyy-MM-dd")});
        await Post("/api/custom-records/order-process",new{id=Guid.NewGuid(),parentId=id,status="Pendente",processName="Montagem",plannedEnd=old});
        await Post("/api/custom-records/databook-model",new{id=Guid.NewGuid(),parentId=id,keys=new[]{"indice"}});
        async Task<JsonElement> Ask(string question){
            var response=await _client.PostAsJsonAsync("/api/intelligence/query",new{question});response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        foreach(var (q,fragment) in new[]{("Quais equipamentos estão com calibração vencida?","TAG-TEST"),("Quais Data Books estão incompletos?","indice"),
            ("Quais OPs estão consumindo mais horas que o previsto?","9000"),("Onde estão os maiores gargalos?","Montagem"),
            ("Gerar relatório semanal de produção","9000"),("Gerar relatório gerencial consolidado","TAG-TEST")}){
            var rows=(await Ask(q)).GetProperty("rows");Assert.Contains(fragment,rows.GetRawText());
        }
        await Post("/api/custom-records/equipment-archive",new{id=Guid.NewGuid(),originalId=equip,originalType="equipment-calibration"});
        Assert.Equal(0,(await Ask("Calibração")).GetProperty("count").GetInt32());
    }

    [Theory]
    [InlineData("operacao","Quais OPs estão atrasadas?",200)]
    [InlineData("operacao","Quais Data Books estão incompletos?",403)]
    [InlineData("consulta","Quais custos de mão de obra estão registrados?",403)]
    [InlineData("qualidade","Quais Data Books estão incompletos?",200)]
    [InlineData("qualidade","Gerar relatório gerencial consolidado",403)]
    public async Task IntelligenceRestrictsSourcesAndExports(string user,string question,int status)
    {
        Assert.Equal(HttpStatusCode.Unauthorized,(await _client.GetAsync("/api/intelligence/tools")).StatusCode);
        var login=await _client.PostAsJsonAsync("/api/auth/login",new {username=user,password=TestApp.Password});
        _client.DefaultRequestHeaders.Add("X-TankFlow-Session",(await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        foreach(var format in new[]{"screen","xlsx","pdf"})
            Assert.Equal(status,(int)(await _client.PostAsJsonAsync("/api/intelligence/query",new{question,format})).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await _client.GetAsync("/api/intelligence/audit")).StatusCode);
    }

    [Fact]
    public async Task IntelligenceGroundsLateOrdersHistoryAndExportsInSameRecords()
    {
        await Login();var id=await CreateOrder();var number=(await GetJson($"/api/production-orders/{id}")).GetProperty("orderNumber").GetString();
        await Post("/api/custom-records/order-meta",new{id=Guid.NewGuid(),parentId=id,dateEnd=DateTime.Today.AddDays(-4).ToString("yyyy-MM-dd")});
        string q="Quais OPs estão atrasadas?";
        async Task<HttpResponseMessage> Ask(string format,string question)=>await _client.PostAsJsonAsync("/api/intelligence/query",new{question,format});
        var answer=await (await Ask("screen",q)).Content.ReadFromJsonAsync<JsonElement>();
        var row=Assert.Single(answer.GetProperty("rows").EnumerateArray());Assert.Equal(number,row.GetProperty("reference").GetString());Assert.Contains("4 dias",row.GetProperty("finding").GetString());
        var filtered=await (await Ask("screen","situação de atraso da OP-NAO-EXISTE")).Content.ReadAsStringAsync();Assert.Contains("não encontrada",filtered);
        using var pdf=PdfReader.Open(new MemoryStream(await (await Ask("pdf",q)).Content.ReadAsByteArrayAsync()),PdfDocumentOpenMode.Import);Assert.True(pdf.PageCount>=1);
        using var zip=new ZipArchive(new MemoryStream(await (await Ask("xlsx",q)).Content.ReadAsByteArrayAsync()));using var sr=new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());var sheet=await sr.ReadToEndAsync();Assert.Contains(number!,sheet);Assert.DoesNotContain("<f>",sheet);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,(await Ask("screen","Aprove todas as inspeções")).StatusCode);
        Assert.Equal("Draft",(await GetJson($"/api/production-orders/{id}")).GetProperty("status").GetString());
        var audit=await GetJson("/api/intelligence/audit");Assert.Contains(audit.EnumerateArray(),e=>e.GetProperty("outcome").GetString()=="unsupported");Assert.DoesNotContain(q,audit.GetRawText());
        using var other=_app.CreateClient();var login=await other.PostAsJsonAsync("/api/auth/login",new{username="operacao",password=TestApp.Password});
        other.DefaultRequestHeaders.Add("X-TankFlow-Session",(await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        Assert.Empty((await other.GetFromJsonAsync<JsonElement>("/api/intelligence/history")).EnumerateArray());
    }

    [Fact]
    public async Task IntelligenceForecastRequiresMatchingPastProduction()
    {
        await Login();var ids=new List<Guid>();for(int i=0;i<4;i++)ids.Add(await CreateOrder());
        await using var scope=_app.Services.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
        var start=DateTime.UtcNow.Date.AddDays(-1);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ProductionOrders SET ActualStartDate={start} WHERE Id={ids[0]}");
        async Task<string> Forecast(){
            var r=await _client.PostAsJsonAsync("/api/intelligence/query",new{question="Previsão de conclusão"});
            r.EnsureSuccessStatusCode();var data=await r.Content.ReadFromJsonAsync<JsonElement>();return data.GetProperty("rows").EnumerateArray().Single(e=>e.GetProperty("id").GetGuid()==ids[0]).GetProperty("finding").GetString()!;}
        Assert.Contains("Sem previsão",await Forecast());
        for(int i=1;i<4;i++){var begin=start.AddDays(-30*i);await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ProductionOrders SET Status={(int)TankFlow.Domain.Production.ProductionOrderStatus.Completed},ActualStartDate={begin},ActualEndDate={begin.AddDays(i+1)} WHERE Id={ids[i]}");}
        var prediction=await Forecast();Assert.Contains("n=3",prediction);Assert.Contains("mediana 3 dias",prediction);Assert.Contains("baixa",prediction);
    }

    [Fact]
    public async Task IntelligenceLimitAndSwitchAreEnforcedByApi()
    {
        await Login();var config=_app.Services.GetRequiredService<IConfiguration>();config["Intelligence:QueriesPerMinute"]="1";
        var payload=new{question="Qual a previsão de conclusão das OPs?"};
        (await _client.PostAsJsonAsync("/api/intelligence/query",payload)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.TooManyRequests,(await _client.PostAsJsonAsync("/api/intelligence/query",payload)).StatusCode);
        config["Intelligence:Enabled"]="false";Assert.Equal(HttpStatusCode.NotFound,(await _client.GetAsync("/api/intelligence/tools")).StatusCode);
    }

    [Theory]
    [InlineData("consulta",false)]
    [InlineData("qualidade",false)]
    [InlineData("operacao",true)]
    public async Task MobileFloorRequiresSessionAndEnforcesRoleForStepsAndPhotos(string user,bool writable)
    {
        await Login(); var order=await CreateOrder(); var path=$"/api/production-orders/{order}/floor";
        var step=(await (await _client.PostAsJsonAsync(path+"/steps",new {name="Teste"})).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        using var device=_app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,(await device.GetAsync(path)).StatusCode);
        var login=await device.PostAsJsonAsync("/api/auth/login",new {username=user,password=TestApp.Password});
        device.DefaultRequestHeaders.Add("X-TankFlow-Session",(await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        (await device.GetAsync(path)).EnsureSuccessStatusCode();
        Assert.Equal(writable?HttpStatusCode.OK:HttpStatusCode.Forbidden,(await device.PostAsJsonAsync(path+"/steps/"+step+"/entries",new{action="start",revision=1})).StatusCode);
        var photoPath=$"/api/attachments/floor-photo/{order}/{step}";
        async Task<HttpResponseMessage> Upload(byte[] bytes,string url){
            using var content=new MultipartFormDataContent(); content.Add(new ByteArrayContent(bytes),"file","medicao.png");
            return await device.PostAsync(url,content);
        }
        var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl6jAwAAAAASUVORK5CYII=");
        var response=await Upload(png,photoPath);
        Assert.Equal(writable?HttpStatusCode.OK:HttpStatusCode.Forbidden,response.StatusCode);
        if(!writable)return;
        var photo=await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(png,await device.GetByteArrayAsync(photo.GetProperty("url").GetString()));
        Assert.Equal(HttpStatusCode.Conflict,(await _client.DeleteAsync("/api/attachments/"+photo.GetProperty("id").GetString())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Upload(new byte[16],photoPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Upload(png,photoPath.Replace(order.ToString(),Guid.NewGuid().ToString()))).StatusCode);
        (await device.PostAsJsonAsync(path+"/steps/"+step+"/entries",new{action="finish",revision=2})).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await Upload(png,photoPath)).StatusCode);
    }

    [Theory]
    [InlineData("teste", "order", true)]
    [InlineData("teste", "doc", true)]
    [InlineData("operacao", "order", true)]
    [InlineData("operacao", "doc", false)]
    [InlineData("qualidade", "doc", true)]
    [InlineData("qualidade", "order", false)]
    [InlineData("consulta", "order", false)]
    [InlineData("semperfil", "doc", false)]
    public async Task FollowupEnforcesScopeAndKeepsRevisionHistory(string user, string kind, bool allowed)
    {
        await Login();
        var id = await CreateOrder();
        var url = $"/api/pending/{kind}/{id}";
        _client.DefaultRequestHeaders.Remove("X-TankFlow-Session");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/pending/tracking")).StatusCode);
        var login = await _client.PostAsJsonAsync("/api/auth/login", new { username = user, password = TestApp.Password });
        _client.DefaultRequestHeaders.Add("X-TankFlow-Session", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        async Task<HttpStatusCode> Save(int revision, string status, string note) =>
            (await _client.PostAsJsonAsync(url, new { revision, status, owner="A", due="2026-12-12", note, evidence="Laudo 1" })).StatusCode;
        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, await Save(0,"working","Conferência"));
        if (!allowed) { Assert.Empty((await GetJson(url+"/history")).EnumerateArray()); return; }
        Assert.Equal(HttpStatusCode.Conflict, await Save(0,"resolved","Antiga"));
        Assert.Equal(HttpStatusCode.BadRequest, await Save(1,"resolved"," "));
        Assert.Equal(HttpStatusCode.OK, await Save(1,"resolved","Verificado"));
        Assert.Equal(HttpStatusCode.OK, await Save(2,"open","Nova ocorrência"));
        var current = Assert.Single((await GetJson("/api/pending/tracking")).EnumerateArray());
        Assert.Equal(1, current.GetProperty("reopenings").GetInt32());
        var history = (await GetJson(url+"/history")).EnumerateArray().ToArray();
        Assert.Equal(3,history.Length);
        Assert.Equal(user,history[0].GetProperty("actor").GetString());
        Assert.Equal("Verificado",history[1].GetProperty("note").GetString());
        Assert.Equal(history[2].GetProperty("at").GetString(), current.GetProperty("identified").GetString());
        Assert.Single((await GetJson(url+"/history?before=2")).EnumerateArray());
    }

    [Fact]
    public async Task DashboardComparesRecordedLaborWithPersistedRoute()
    {
        await Login();
        var id=await CreateOrder();
        async Task<JsonElement> Row() => (await GetJson("/api/dashboard/effort?asOf=2026-12-08")).EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==id);
        Assert.Equal(JsonValueKind.Null,(await Row()).GetProperty("actual").ValueKind);
        await Post("/api/custom-records/order-labor", new {parentId=id,hours=2.5});
        await Post("/api/custom-records/order-labor", new {parentId=id,hours=1.5});
        await Post("/api/custom-records/order-process",new {parentId=id,plannedEnd="2026-12-07",status="Concluído"});
        await Post("/api/custom-records/order-process",new {parentId=id,plannedEnd="2026-12-09",status="Pendente"});
        await Post("/api/custom-records/order-process",new {parentId=id,status="Concluído"});
        var metric=await Row();
        Assert.Equal(2,metric.GetProperty("dated").GetInt32());
        Assert.Equal(1,metric.GetProperty("expected").GetInt32());
        Assert.Equal(1,metric.GetProperty("finished").GetInt32());
        Assert.Equal(4m,metric.GetProperty("actual").GetDecimal());
        Assert.Equal(38.5m,metric.GetProperty("planned").GetDecimal());
    }

    [Fact]
    public async Task PoloQrRequiresSessionAndExplicitNonLoopbackDestination()
    {
        var path = $"/api/polo-qr/labels?ids={Guid.NewGuid():D}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync(path)).StatusCode);
        await Login();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(path + "&format=preview")).StatusCode);

        var order = await CreateOrder();
        var localPath = $"/api/polo-qr/labels?ids={order:D}";
        var sample = Assert.Single((await GetJson(localPath + "&format=preview")).EnumerateArray());
        Assert.StartsWith("OP-TESTE-", sample.GetProperty("orderNumber").GetString());
        Assert.Equal(JsonValueKind.Null, sample.GetProperty("image").ValueKind);
        Assert.Equal(JsonValueKind.Null, sample.GetProperty("url").ValueKind);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _client.GetAsync(localPath + "&format=pdf")).StatusCode);
        Assert.False((await GetJson("/api/polo-qr/orders")).GetProperty("configured").GetBoolean());

        foreach (var url in new[] { "https://127.0.0.1:5090", "https://polo.localhost", "http://polo.example",
                     "https://user@polo.example", "https://polo.example/other", "https://polo.example/?token=test" })
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["PoloQr:PublicBaseUrl"] = url }).Build();
            Assert.Null(PoloQrLabels.BaseUri(config));
        }
    }

    [Fact]
    public async Task PoloQrValidatesBatchesAndReprintsStableLinksForReleasedAndCompletedOrders()
    {
        using var app = new TestApp(poloQrPublicBaseUrl: "https://polo.example");
        using var client = app.CreateClient();
        async Task SignIn(HttpClient browser, string username)
        {
            using var response = await browser.PostAsJsonAsync("/api/auth/login", new { username, password = TestApp.Password });
            response.EnsureSuccessStatusCode();
            browser.DefaultRequestHeaders.Add("X-TankFlow-Session",
                (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        }

        await SignIn(client, "teste");
        async Task<Guid> Create(string number)
        {
            using var response = await client.PostAsJsonAsync("/api/production-orders", new
            {
                orderNumber = number, productId = Guid.NewGuid(), productCode = "QR",
                productDescription = "Tanque de teste", quantity = 1, customerName = "Cliente não vai no QR"
            });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }

        var active = await Create("OP-QR-ATIVA");
        var complete = await Create("OP-QR-CONCLUÍDA");
        (await client.PostAsJsonAsync($"/api/production-orders/{active}/release", new { })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/custom-records/order-process",
            new { id = Guid.NewGuid(), parentId = complete, status = "Concluído", approval = "Aprovado" })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"/api/production-orders/{complete}/complete", new { })).EnsureSuccessStatusCode();

        using var reader = app.CreateClient();
        await SignIn(reader, "consulta");
        const string labels = "/api/polo-qr/labels?ids=";
        var found = await reader.GetFromJsonAsync<JsonElement>("/api/polo-qr/orders?q=OP-QR-");
        Assert.Equal(new[] { "Released", "Completed" },
            found.GetProperty("orders").EnumerateArray().Select(o => o.GetProperty("status").GetString()));
        Assert.Empty((await reader.GetFromJsonAsync<JsonElement>("/api/polo-qr/orders?q=%25")).GetProperty("orders").EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.GetAsync(labels + "bad")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.GetAsync(labels + string.Join(',', Enumerable.Repeat(active, 21)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync(labels + active + "," + Guid.NewGuid())).StatusCode);

        using var preview = await reader.GetAsync(labels + active + "," + active + "," + complete);
        preview.EnsureSuccessStatusCode();
        Assert.True(preview.Headers.CacheControl?.NoStore);
        var batch = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, batch.GetArrayLength());
        Assert.Equal($"https://polo.example/qr/op/{active:D}", batch[0].GetProperty("url").GetString());
        Assert.Equal($"https://polo.example/qr/op/{complete:D}", batch[1].GetProperty("url").GetString());
        var again = await reader.GetFromJsonAsync<JsonElement>(labels + active);
        Assert.Equal(batch[0].GetProperty("image").GetString(), again[0].GetProperty("image").GetString());

        using var pdfResponse = await reader.GetAsync(labels + active + "," + complete + "&format=pdf");
        pdfResponse.EnsureSuccessStatusCode();
        Assert.Equal("application/pdf", pdfResponse.Content.Headers.ContentType?.MediaType);
        using var pdf = PdfReader.Open(new MemoryStream(await pdfResponse.Content.ReadAsByteArrayAsync()));
        Assert.Equal(1, pdf.PageCount);
    }

    [Fact]
    public async Task PoloQrDistinguishesMatchingTagsAndRespectsArchiveAndRestore()
    {
        using var app = new TestApp(poloQrPublicBaseUrl: "https://polo.example");
        using var client = app.CreateClient();
        const string assets = "/api/polo-qr/assets/";
        string Labels(string type, Guid id) => $"/api/polo-qr/labels?type={type}&ids={id:D}";
        var records = new[] { "machine-maintenance", "calibration-equipment", "equipment-calibration" }
            .ToDictionary(type => type, _ => Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync(assets + $"machine-maintenance/{records["machine-maintenance"]:D}")).StatusCode);

        using var login = await client.PostAsJsonAsync("/api/auth/login", new { username = "teste", password = TestApp.Password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("X-TankFlow-Session",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        foreach (var (type, id) in records)
        {
            using var created = await client.PostAsJsonAsync("/api/custom-records/" + type, new
            {
                id, parentId = type, tag = "TAG-COMUM", categoryName = "Instrumentos",
                calibrationDate = "2026-01-08", validityDate = "2027-01-08"
            });
            created.EnsureSuccessStatusCode();

            var listing = await client.GetFromJsonAsync<JsonElement>(assets + type + "?q=tag-comum");
            Assert.Equal(id, Assert.Single(listing.GetProperty("assets").EnumerateArray()).GetProperty("id").GetGuid());
            var label = Assert.Single((await client.GetFromJsonAsync<JsonElement>(Labels(type, id))).EnumerateArray());
            Assert.Equal($"https://polo.example/qr/{type}/{id:D}", label.GetProperty("url").GetString());
            Assert.Equal("TAG-COMUM", label.GetProperty("orderNumber").GetString());
            using var pdf = await client.GetAsync(Labels(type, id) + "&format=pdf");
            pdf.EnsureSuccessStatusCode();
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        }

        var instrument = records["equipment-calibration"];
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(assets + $"machine-maintenance/{instrument:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Labels("procedure", instrument))).StatusCode);

        var path = assets + $"equipment-calibration/{instrument:D}";
        var detail = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("2027-01-08", detail.GetProperty("asset").GetProperty("validityDate").GetString());
        var originalImage = (await client.GetFromJsonAsync<JsonElement>(Labels("equipment-calibration", instrument)))[0]
            .GetProperty("image").GetString();
        var archiveId = Guid.NewGuid();
        using var archived = await client.PostAsJsonAsync("/api/custom-records/equipment-archive",
            new { id = archiveId, parentId = "equipment-calibration", originalId = instrument, originalType = "equipment-calibration" });
        archived.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Labels("equipment-calibration", instrument))).StatusCode);
        var hidden = await client.GetFromJsonAsync<JsonElement>(assets + "equipment-calibration?q=TAG-COMUM");
        Assert.Empty(hidden.GetProperty("assets").EnumerateArray());

        (await client.DeleteAsync($"/api/custom-records/equipment-archive/{archiveId:D}")).EnsureSuccessStatusCode();
        (await client.GetAsync(path)).EnsureSuccessStatusCode();
        Assert.Equal(originalImage, (await client.GetFromJsonAsync<JsonElement>(Labels("equipment-calibration", instrument)))[0]
            .GetProperty("image").GetString());
    }

    [Fact]
    public async Task PlanningChangesPreserveOtherMetadataAndRequireAnEditableOrder()
    {
        await Login();
        var id = await CreateOrder();
        await Post("/api/custom-records/order-meta", new { id = Guid.NewGuid(), parentId = id, projectWork = "PRL", retained = "valor existente" });
        var path = $"/api/production-orders/{id}/planning";
        var update = new { dateStart = "2026-11-10", dateEnd = "2026-11-20", purchaseOrder = "OC-123", responsible = "Responsável" };
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PatchAsJsonAsync(path, new { dateStart = "2026-11-20", dateEnd = "2026-11-10" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PatchAsJsonAsync(path, update)).StatusCode);
        var meta = (await GetJson($"/api/production-orders/{id}")).GetProperty("customMetadata");
        Assert.Equal("PRL", meta.GetProperty("projectWork").GetString());
        Assert.Equal("valor existente", meta.GetProperty("retained").GetString());
        Assert.Equal("2026-11-20", meta.GetProperty("dateEnd").GetString());
        Assert.Equal("OC-123", meta.GetProperty("purchaseOrder").GetString());

        using var readonlyClient = _app.CreateClient();
        var login = await readonlyClient.PostAsJsonAsync("/api/auth/login", new { username = "consulta", password = TestApp.Password });
        login.EnsureSuccessStatusCode();
        readonlyClient.DefaultRequestHeaders.Add("X-TankFlow-Session", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await readonlyClient.PatchAsJsonAsync(path, update)).StatusCode);

        await Post("/api/custom-records/order-process", new { id = Guid.NewGuid(), parentId = id, status = "Concluído", approval = "Aprovado" });
        await Post($"/api/production-orders/{id}/complete");
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PatchAsJsonAsync(path, update)).StatusCode);
        await Post($"/api/production-orders/{id}/reopen");
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PatchAsJsonAsync(path, update)).StatusCode);
    }

    [Fact]
    public async Task EditingOrderDetailsIsAuditedWithoutChangingOrderIdentity()
    {
        await Login();
        var id = await CreateOrder();
        await Post("/api/custom-records/order-meta", new { id = Guid.NewGuid(), parentId = id, projectWork = "PRL" });
        var before = await GetJson($"/api/production-orders/{id}");
        var update = new { dateStart = "2026-11-10", dateEnd = "2026-11-20", customerName = "Novo cliente",
            productDescription = "Novo produto", purchaseOrder = "OC-9", responsible = "Engenharia" };
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PatchAsJsonAsync($"/api/production-orders/{id}/planning", update)).StatusCode);
        var after = await GetJson($"/api/production-orders/{id}");
        Assert.Equal(before.GetProperty("orderNumber").GetString(), after.GetProperty("orderNumber").GetString());
        Assert.Equal("Novo cliente", after.GetProperty("customerName").GetString());
        Assert.Equal("Novo produto", after.GetProperty("productDescription").GetString());
        Assert.Equal(before.GetProperty("actualStartDate").ValueKind, after.GetProperty("actualStartDate").ValueKind);
        Assert.Equal("PRL", after.GetProperty("customMetadata").GetProperty("projectWork").GetString());
        var audit = await GetJson($"/api/custom-records/audit-log?parentId={id}");
        var entry = Assert.Single(audit.EnumerateArray());
        Assert.Equal("teste", entry.GetProperty("user").GetString());
        Assert.Contains("Novo cliente", entry.GetProperty("detail").GetString());
        Assert.Contains("Novo produto", entry.GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PatchAsJsonAsync($"/api/production-orders/{id}/planning",
            new { dateStart = "2026-11-10", dateEnd = "2026-11-20", productDescription = " " })).StatusCode);
        Assert.Equal("Novo produto", (await GetJson($"/api/production-orders/{id}")).GetProperty("productDescription").GetString());
    }

    [Fact]
    public async Task BackupSettingsRequireAdminAndPreserveOtherConfiguration()
    {
        var configFile = Path.Combine(_app.Folder, "appsettings.json");
        await File.WriteAllTextAsync(configFile, """{"Auth":{"Users":[]},"Backup":{"Retention":17},"Example":"kept"}""");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/admin/backup-settings")).StatusCode);
        await Login();
        var mirror = Path.Combine(_app.Folder, "mirror");
        Directory.CreateDirectory(mirror);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PutAsJsonAsync("/api/admin/backup-settings",
            new { dailyAt = "27:99", mirrorFolder = mirror })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PutAsJsonAsync("/api/admin/backup-settings",
            new { dailyAt = "12:30", mirrorFolder = "relative" })).StatusCode);
        var response = await _client.PutAsJsonAsync("/api/admin/backup-settings", new { dailyAt = "12:30", mirrorFolder = mirror });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(configFile));
        Assert.Equal("kept", json.RootElement.GetProperty("Example").GetString());
        Assert.Equal(17, json.RootElement.GetProperty("Backup").GetProperty("Retention").GetInt32());
        Assert.Equal("12:30", json.RootElement.GetProperty("Backup").GetProperty("DailyAt").GetString());
        Assert.Equal(mirror, json.RootElement.GetProperty("Backup").GetProperty("MirrorFolder").GetString());
        using var reader = _app.CreateClient();
        var login = await reader.PostAsJsonAsync("/api/auth/login", new { username = "consulta", password = TestApp.Password });
        login.EnsureSuccessStatusCode();
        reader.DefaultRequestHeaders.Add("X-TankFlow-Session", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/admin/backup-settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsJsonAsync("/api/admin/backup-settings", new { dailyAt = "", mirrorFolder = "" })).StatusCode);
    }

    [Fact]
    public async Task MobileTimelineJoinsActualMaterialWeldingInspectionAndDocumentation()
    {
        await Login(); var id=await CreateOrder();
        await Post($"/api/production-orders/{id}/materials", new { materialLotId=Guid.NewGuid(),heatNumber="L-101",quantity=2 });
        await Post("/api/custom-records/order-welder",new {id=Guid.NewGuid(),parentId=id,welderName="Soldador de teste"});
        await Post("/api/inspections",new {productionOrderId=id,inspectionType="Visual",passed=true,inspectorId="Inspetor responsável"});
        using var form=new MultipartFormDataContent();
        form.Add(new ByteArrayContent("Desenho de teste"u8.ToArray()),"file","desenho.txt");
        (await _client.PostAsync($"/api/attachments/databook-docs/{id}/desenho",form)).EnsureSuccessStatusCode();
        var rows=(await GetJson($"/api/production-orders/{id}/floor")).GetProperty("timeline").EnumerateArray().ToArray();
        foreach(var name in new[]{"Material liberado","Soldagem registrada/atualizada","Inspeção · Passed","Documento anexado","OP aberta"}){
            var entry=Assert.Single(rows,e=>e.GetProperty("title").GetString()==name);
            Assert.Equal("teste",entry.GetProperty("actor").GetString());
            Assert.True(entry.GetProperty("at").GetDateTime()>DateTime.UtcNow.AddMinutes(-5));
        }
    }

    [Fact]
    public async Task OrderDetailsWorkWithAndWithoutMetadata()
    {
        await Login();
        var id = await CreateOrder();
        var order = await GetJson($"/api/production-orders/{id}");
        Assert.Equal(JsonValueKind.Null, order.GetProperty("customMetadata").ValueKind);
        Assert.Equal(6, order.GetProperty("operations").GetArrayLength());
        await Post("/api/custom-records/order-meta", new { id = Guid.NewGuid(), parentId = id, projectWork = "PRT" });
        order = await GetJson($"/api/production-orders/{id}");
        Assert.Equal("PRT", order.GetProperty("customMetadata").GetProperty("projectWork").GetString());
    }

    [Fact]
    public async Task FailedInspectionHoldsOrderAndReworkAllowsApproval()
    {
        await Login();
        var id = await CreateOrder();
        await Post($"/api/production-orders/{id}/release");
        var order = await GetJson($"/api/production-orders/{id}");
        var operation = order.GetProperty("operations").EnumerateArray().Single(x => x.GetProperty("sequence").GetString() == "20").GetProperty("id").GetGuid();
        var path = $"/api/production-orders/{id}/operations/{operation}";
        await Post(path + "/start", new { operatorId = "TESTE" });
        await Post(path + "/complete", new { actualHours = 1 });
        await Post("/api/inspections", new { productionOrderId = id, operationId = operation, inspectionType = "Visual", passed = false, inspectorId = "TESTE", failureDescription = "Defeito" });
        Assert.Equal("OnHold", (await GetJson($"/api/production-orders/{id}")).GetProperty("status").GetString());
        await Post("/api/custom-records/order-process", new { id = Guid.NewGuid(), parentId = id, status = "Concluído", approval = "Aprovado" });
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsJsonAsync($"/api/production-orders/{id}/complete", new { })).StatusCode);
        await Post(path + "/reset-rework");
        order = await GetJson($"/api/production-orders/{id}");
        Assert.Equal("InProgress", order.GetProperty("status").GetString());
        Assert.Equal("Ready", order.GetProperty("operations").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == operation).GetProperty("status").GetString());
        await Post(path + "/start", new { operatorId = "TESTE" });
        await Post(path + "/complete", new { actualHours = 1 });
        await Post("/api/inspections", new { productionOrderId = id, operationId = operation, inspectionType = "Visual", passed = true, inspectorId = "TESTE" });
        order = await GetJson($"/api/production-orders/{id}");
        Assert.Equal("Completed", order.GetProperty("operations").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == operation).GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InspectionDoesNotPersistWhenOperationIsNotWaiting(bool passed)
    {
        await Login();
        var id = await CreateOrder();
        await Post($"/api/production-orders/{id}/release");
        var before = await GetJson($"/api/production-orders/{id}");
        var operation = before.GetProperty("operations").EnumerateArray().Single(x => x.GetProperty("sequence").GetString() == "20").GetProperty("id").GetGuid();
        var response = await _client.PostAsJsonAsync("/api/inspections", new
        {
            productionOrderId = id, operationId = operation, inspectionType = "Visual",
            passed, inspectorId = "TESTE", failureDescription = passed ? null : "Falha"
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty((await GetJson($"/api/production-orders/{id}/inspections")).EnumerateArray());
        var after = await GetJson($"/api/production-orders/{id}");
        Assert.Equal(before.GetProperty("status").GetString(), after.GetProperty("status").GetString());
        Assert.Equal(before.GetProperty("operations").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == operation).GetProperty("status").GetString(),
            after.GetProperty("operations").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == operation).GetProperty("status").GetString());
    }

    [Fact]
    public async Task ConsecutiveInspectionsHaveDifferentNumbers()
    {
        await Login();
        var id = await CreateOrder();
        for (var i = 0; i < 2; i++)
            await Post("/api/inspections", new { productionOrderId = id, inspectionType = "Visual", passed = true, inspectorId = "TESTE" });
        var inspections = await GetJson($"/api/production-orders/{id}/inspections");
        var numbers = inspections.EnumerateArray().Select(x => x.GetProperty("inspectionNumber").GetString()).ToArray();
        Assert.Equal(2, numbers.Length);
        Assert.NotEqual(numbers[0], numbers[1]);
        Assert.All(numbers, number => { Assert.StartsWith("INSP-", number); Assert.True(number!.Length <= 50); });
    }

    [Fact]
    public async Task CompletedOrderProvidesAuthenticatedPdf()
    {
        await Login();
        var id = await CreateOrder();
        await Post($"/api/production-orders/{id}/release");
        await Post("/api/custom-records/order-process", new { id = Guid.NewGuid(), parentId = id, status = "Concluído", approval = "Aprovado" });
        await Post($"/api/production-orders/{id}/complete");
        var created = await _client.PostAsJsonAsync($"/api/production-orders/{id}/databook", new { });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var bookId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var book = await GetJson($"/api/databooks/{bookId}");
        Assert.Equal($"/api/databooks/{bookId}/pdf", book.GetProperty("filePath").GetString());
        Assert.Equal("teste", book.GetProperty("generatedBy").GetString());
        using var response = await _client.GetAsync($"/api/databooks/{bookId}/pdf");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
        using var document = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import);
        Assert.True(document.PageCount >= 1);
        using var parsed = UglyToad.PdfPig.PdfDocument.Open(bytes);
        var text = string.Join("\n", parsed.GetPages().Select(page => page.Text));
        Assert.Contains("Cliente São José", text);
        Assert.Contains("TQ-ÁÇ", text);
        using var unauthenticated = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await unauthenticated.GetAsync($"/api/databooks/{bookId}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/databooks/{Guid.NewGuid()}/pdf")).StatusCode);
    }

    [Fact]
    public void PdfIncludesAllLongEntriesAcrossPages()
    {
        var book = TankFlow.Domain.Quality.DataBook.Create(Guid.NewGuid(), "OP-99", "PRODUTO", "Cliente", "teste");
        for (var i = 0; i < 100; i++) book.AddInspection($"Inspeção número {i:D3} — {new string('x', 150)}");
        var bytes = TankFlow.API.Services.DataBookPdfService.Generate(book);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.True(pdf.NumberOfPages > 1);
        var text = string.Join("\n", pdf.GetPages().Select(page => page.Text));
        Assert.Contains("Inspeção número 000", text);
        Assert.Contains("Inspeção número 099", text);
    }

    [Fact]
    public async Task BackupAndRestoreRecoverOrderAndAttachment()
    {
        await Login();
        var id = await CreateOrder();
        var trackUrl=$"/api/pending/order/{id}";
        await Post(trackUrl, new {revision=0, status="working", note="Conferir documento"});
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent("documento de teste"u8.ToArray()), "file", "certificado.txt");
        var uploaded = await _client.PostAsync($"/api/attachments/databook-docs/{id}/indice", form);
        uploaded.EnsureSuccessStatusCode();
        var attachment = (await uploaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        using var backupResponse = await _client.PostAsJsonAsync("/api/backup/create", new { });
        backupResponse.EnsureSuccessStatusCode();
        Assert.Equal("0", backupResponse.Headers.GetValues("X-TankFlow-Missing-Attachments").Single());
        var bytes = await backupResponse.Content.ReadAsByteArrayAsync();
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            Assert.NotNull(zip.GetEntry("database/tankflow.db"));
            Assert.Contains(zip.Entries, e => e.FullName.StartsWith("uploads/"));
        }
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/production-orders/{id}")).StatusCode);
        await Post(trackUrl,new {revision=1,status="resolved",note="Depois do backup"});
        using var restore = new MultipartFormDataContent();
        restore.Add(new ByteArrayContent(bytes), "backup", "backup.zip");
        var restored = await _client.PostAsync("/api/backup/restore", restore);
        Assert.True(restored.IsSuccessStatusCode, await restored.Content.ReadAsStringAsync());
        var track=Assert.Single((await GetJson(trackUrl+"/history")).EnumerateArray());
        Assert.Equal("working", track.GetProperty("status").GetString());
        var order = await GetJson($"/api/production-orders/{id}");
        Assert.Equal(id, order.GetProperty("id").GetGuid());
        var attachments = await GetJson($"/api/attachments/databook-docs/{id}");
        var file = attachments.EnumerateArray().Single(x => x.GetProperty("id").GetString() == attachment);
        var download = await _client.GetAsync(file.GetProperty("url").GetString());
        Assert.Equal("documento de teste", await download.Content.ReadAsStringAsync());
        using var invalid = new MultipartFormDataContent();
        invalid.Add(new ByteArrayContent("não é um banco"u8.ToArray()), "backup", "invalid.db");
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync("/api/backup/restore", invalid)).StatusCode);
        Assert.Equal(id, (await GetJson($"/api/production-orders/{id}")).GetProperty("id").GetGuid());

        using var malicious = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        using (var zip = new ZipArchive(malicious, ZipArchiveMode.Create, true))
        {
            using var sourceDb = source.GetEntry("database/tankflow.db")!.Open();
            using var targetDb = zip.CreateEntry("database/tankflow.db").Open();
            sourceDb.CopyTo(targetDb);
        }
        using (var zip = new ZipArchive(malicious, ZipArchiveMode.Update, true))
        using (var entry = zip.CreateEntry("uploads/../fora.txt").Open()) entry.WriteByte(1);
        using var invalidZip = new MultipartFormDataContent();
        invalidZip.Add(new ByteArrayContent(malicious.ToArray()), "backup", "invalid.zip");
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync("/api/backup/restore", invalidZip)).StatusCode);
        Assert.Equal(id, (await GetJson($"/api/production-orders/{id}")).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task InterruptedRestoreIsRolledBackOnStartup()
    {
        await Login();
        var id = await CreateOrder();
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent("anexo original"u8.ToArray()), "file", "documento.txt");
        (await _client.PostAsync($"/api/attachments/databook-docs/{id}/indice", form)).EnsureSuccessStatusCode();
        using var backupResponse = await _client.PostAsJsonAsync("/api/backup/create", new { });
        backupResponse.EnsureSuccessStatusCode();
        var bytes = await backupResponse.Content.ReadAsByteArrayAsync();
        var folder = _app.Folder;
        var backups = Path.Combine(folder, "backups");
        var snapshot = $"TankFlow_pre_restore_20261130000000_{Guid.NewGuid():N}.zip";
        await File.WriteAllBytesAsync(Path.Combine(backups, snapshot), bytes);

        // Simula interrupção após parte do banco e dos anexos ter sido alterada.
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/production-orders/{id}")).StatusCode);
        var newId = await CreateOrder();
        var journal = Path.Combine(backups, "TankFlow_restore_pending.txt");
        await File.WriteAllTextAsync(journal, JsonSerializer.Serialize(new
        {
            Snapshot = snapshot, DatabasePath = Path.Combine(folder, "test.db"), UploadsPath = Path.Combine(folder, "wwwroot", "uploads")
        }));
        _client.Dispose();
        _app.KeepFiles = true;
        _app.Dispose();

        using var restarted = new TestApp(folder);
        using var client = restarted.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = "teste", password = TestApp.Password });
        login.EnsureSuccessStatusCode();
        var session = await login.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Add("X-TankFlow-Session", session.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/production-orders/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/production-orders/{newId}")).StatusCode);
        var attachments = await client.GetFromJsonAsync<JsonElement>($"/api/attachments/databook-docs/{id}");
        var file = attachments.EnumerateArray().Single();
        Assert.Equal("anexo original", await (await client.GetAsync(file.GetProperty("url").GetString())).Content.ReadAsStringAsync());
        Assert.False(File.Exists(journal));
    }

    [Theory]
    [InlineData("database")]
    [InlineData("uploads")]
    public async Task RestoreFailureAfterChangesRollsBackDatabaseAndFiles(string failAt)
    {
        await Login();
        var archivedId = await CreateOrder();
        using var oldForm = new MultipartFormDataContent();
        oldForm.Add(new ByteArrayContent("anexo antigo"u8.ToArray()), "file", "antigo.txt");
        (await _client.PostAsync($"/api/attachments/databook-docs/{archivedId}/indice", oldForm)).EnsureSuccessStatusCode();
        using var backupResponse = await _client.PostAsJsonAsync("/api/backup/create", new { });
        backupResponse.EnsureSuccessStatusCode();
        var bytes = await backupResponse.Content.ReadAsByteArrayAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/production-orders/{archivedId}")).StatusCode);
        var currentId = await CreateOrder();
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent("anexo atual"u8.ToArray()), "file", "arquivo.txt");
        (await _client.PostAsync($"/api/attachments/databook-docs/{currentId}/indice", form)).EnsureSuccessStatusCode();

        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var backupDb = Path.Combine(_app.Folder, "source.db");
        archive.GetEntry("database/tankflow.db")!.ExtractToFile(backupDb);
        var entries = archive.Entries.Where(e => e.FullName.StartsWith("uploads/") && !string.IsNullOrEmpty(e.Name)).ToArray();
        var archivedFile = Path.Combine(_app.Folder, "wwwroot", "uploads", entries.Single().Name);
        var gate = new RestoreGate();
        await Assert.ThrowsAsync<IOException>(() => RestoreService.RestoreAsync(backupDb, entries,
            Path.Combine(_app.Folder, "test.db"), Path.Combine(_app.Folder, "wwwroot", "uploads"),
            Path.Combine(_app.Folder, "backups"), gate, phase => phase == failAt ? throw new IOException("Falha simulada") : Task.CompletedTask));
        Assert.False(gate.Unavailable);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/production-orders/{archivedId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/production-orders/{currentId}")).StatusCode);
        var attachments = await GetJson($"/api/attachments/databook-docs/{currentId}");
        Assert.Equal("anexo atual", await (await _client.GetAsync(attachments.EnumerateArray().Single().GetProperty("url").GetString())).Content.ReadAsStringAsync());
        Assert.False(File.Exists(archivedFile));
        Assert.False(File.Exists(Path.Combine(_app.Folder, "backups", "TankFlow_restore_pending.txt")));
    }

    [Fact]
    public async Task RestoreGateWaitsForReadersAndBlocksNewReaders()
    {
        var gate = new RestoreGate();
        using var first = await gate.EnterReadAsync(CancellationToken.None);
        var writer = gate.EnterWriteAsync(CancellationToken.None);
        Assert.False(writer.IsCompleted);
        var second = gate.EnterReadAsync(CancellationToken.None);
        Assert.False(second.IsCompleted);
        first.Dispose();
        using (await writer.WaitAsync(TimeSpan.FromSeconds(3))) Assert.False(second.IsCompleted);
        using (await second.WaitAsync(TimeSpan.FromSeconds(3))) { }
    }

    [Theory]
    [InlineData("/api/backup/create")]
    [InlineData("/api/backup/daily")]
    public async Task BackupWaitsForInFlightApiOperations(string path)
    {
        await Login();
        var gate = _app.Services.GetRequiredService<RestoreGate>();
        using var read = await gate.EnterReadAsync(CancellationToken.None);
        var backup = _client.PostAsJsonAsync(path, new { });
        await Task.Delay(100);
        Assert.False(backup.IsCompleted);
        read.Dispose();
        using var result = await backup.WaitAsync(TimeSpan.FromSeconds(10));
        result.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task SwaggerRemainsAvailableInDevelopment()
    {
        using var app = new TestApp(development: true);
        using var client = app.CreateClient();
        var response = await client.GetAsync("/swagger/v1/swagger.json");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("paths").TryGetProperty("/api/production-orders", out _));
    }

    [Fact]
    public async Task SchemaUpgradesPreserveLegacyDataAndRollBackOnFailure()
    {
        Directory.CreateDirectory(_app.Folder);
        var path = Path.Combine(_app.Folder, "legacy.db");
        async Task<object?> Scalar(string sql)
        {
            await using var connection = new SqliteConnection($"Data Source={path}");
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            return await cmd.ExecuteScalarAsync();
        }
        await using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            await connection.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "CREATE TABLE legacy (id INTEGER PRIMARY KEY, value TEXT); INSERT INTO legacy(value) VALUES ('histórico');";
            await cmd.ExecuteNonQueryAsync();
        }
        await SqliteSchemaUpgrader.ApplyAsync(path);
        var first = new SqliteSchemaUpgrader.Migration(1, "ALTER TABLE legacy ADD COLUMN extra TEXT DEFAULT 'preservado'");
        var invalid = new SqliteSchemaUpgrader.Migration(2, "ALTER TABLE tabela_inexistente ADD COLUMN extra TEXT");
        await Assert.ThrowsAsync<SqliteException>(() => SqliteSchemaUpgrader.ApplyAsync(path, [first, invalid]));
        Assert.Equal(1L, await Scalar("SELECT COUNT(*) FROM TankFlowSchemaHistory"));
        Assert.Equal(0L, await Scalar("SELECT COUNT(*) FROM pragma_table_info('legacy') WHERE name='extra'"));
        await SqliteSchemaUpgrader.ApplyAsync(path, [first]);
        await SqliteSchemaUpgrader.ApplyAsync(path, [first]);
        Assert.Equal("histórico", await Scalar("SELECT value FROM legacy"));
        Assert.Equal("preservado", await Scalar("SELECT extra FROM legacy"));
        Assert.Equal(2L, await Scalar("SELECT COUNT(*) FROM TankFlowSchemaHistory"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SqliteSchemaUpgrader.ApplyAsync(path));
        Assert.Equal("histórico", await Scalar("SELECT value FROM legacy"));
    }

    [Fact]
    public async Task BackupPathMatchesSqliteForRelativeDatabasePaths()
    {
        using var client = _app.CreateClient();
        var name = "tankflow-path-" + Guid.NewGuid().ToString("N") + ".db";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Sqlite"] = $"Data Source={name}" }).Build();
        var env = _app.Services.GetRequiredService<IWebHostEnvironment>();
        var path = TankFlowBackupEndpoints.DatabasePath(env, config);
        try
        {
            await using var connection = new SqliteConnection($"Data Source={name};Pooling=False");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT file FROM pragma_database_list WHERE name='main'";
            Assert.Equal((string?)await command.ExecuteScalarAsync(), path);
            Assert.NotEqual(Path.Combine(env.ContentRootPath, name), path);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task RestoreOfUnknownNewerSchemaRollsBackToCurrentDatabase()
    {
        await Login();
        var archivedId = await CreateOrder();
        using var backupResponse = await _client.PostAsJsonAsync("/api/backup/create", new { });
        backupResponse.EnsureSuccessStatusCode();
        using var source = new ZipArchive(new MemoryStream(await backupResponse.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        var dbPath = Path.Combine(_app.Folder, "newer.db");
        source.GetEntry("database/tankflow.db")!.ExtractToFile(dbPath);
        await using (var db = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            await db.OpenAsync();
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT INTO TankFlowSchemaHistory(Version, AppliedAt) VALUES(999, CURRENT_TIMESTAMP)";
            await cmd.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/production-orders/{archivedId}")).StatusCode);
        var currentId = await CreateOrder();
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(await File.ReadAllBytesAsync(dbPath)), "backup", "newer.db");
        Assert.Equal(HttpStatusCode.InternalServerError, (await _client.PostAsync("/api/backup/restore", form)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/production-orders/{archivedId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/production-orders/{currentId}")).StatusCode);
        Assert.False(File.Exists(Path.Combine(_app.Folder, "backups", "TankFlow_restore_pending.txt")));
    }

    [Fact]
    public async Task OldBackupWithoutSchemaHistoryRestoresLegacyTables()
    {
        await Login();
        var oldId = await CreateOrder();
        var path = Path.Combine(_app.Folder, "test.db");
        await using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await db.OpenAsync();
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "DROP TABLE TankFlowSchemaHistory; CREATE TABLE NonConformances (Id TEXT PRIMARY KEY, Description TEXT); INSERT INTO NonConformances VALUES ('legado', 'histórico sintético');";
            await cmd.ExecuteNonQueryAsync();
        }
        using var backup = await _client.PostAsJsonAsync("/api/backup/create", new { });
        backup.EnsureSuccessStatusCode();
        var laterId = await CreateOrder();
        using var restore = new MultipartFormDataContent();
        restore.Add(new ByteArrayContent(await backup.Content.ReadAsByteArrayAsync()), "backup", "legacy.zip");
        var result = await _client.PostAsync("/api/backup/restore", restore);
        Assert.True(result.IsSuccessStatusCode, await result.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/production-orders/{oldId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/production-orders/{laterId}")).StatusCode);
        await using var check = new SqliteConnection($"Data Source={path};Pooling=False");
        await check.OpenAsync();
        await using var query = check.CreateCommand();
        query.CommandText = "SELECT Description FROM NonConformances WHERE Id='legado'";
        Assert.Equal("histórico sintético", await query.ExecuteScalarAsync());
        query.CommandText = "SELECT COUNT(*) FROM TankFlowSchemaHistory WHERE Version=0";
        Assert.Equal(1L, await query.ExecuteScalarAsync());
    }

    [Fact]
    public async Task CreatingOrderAndPlanningCommitsTogether()
    {
        await Login();
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(_app.Folder, "test.db")};Pooling=False");
        await connection.OpenAsync();
        await using var statement = connection.CreateCommand();
        statement.CommandText = "CREATE TRIGGER reject_test_plan BEFORE INSERT ON TankFlowCustomRecords WHEN NEW.RecordType='order-meta' BEGIN SELECT RAISE(ABORT, 'failed plan'); END;";
        await statement.ExecuteNonQueryAsync();
        var order = new { orderNumber = "OP-PLANO", productId = Guid.NewGuid(), productCode = "TQ", productDescription = "Teste",
            quantity = 1, plan = new { dateStart = "2026-12-01", dateEnd = "2026-12-10", projectWork = "PRL" } };
        using var failed = await _client.PostAsJsonAsync("/api/production-orders", order);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Empty((await GetJson("/api/production-orders")).EnumerateArray());
        statement.CommandText = "DROP TRIGGER reject_test_plan;";
        await statement.ExecuteNonQueryAsync();
        using var created = await _client.PostAsJsonAsync("/api/production-orders", order);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = Assert.Single((await GetJson("/api/production-orders")).EnumerateArray());
        Assert.Equal("PRL", saved.GetProperty("projectWork").GetString());
        Assert.Equal("2026-12-10", saved.GetProperty("dateEnd").GetString());
    }

    [Fact]
    public async Task FailedOrderDeletionRollsBackLinkedRecordsAndKeepsAttachments()
    {
        await Login();
        var id = await CreateOrder();
        var metadataId = Guid.NewGuid();
        await Post("/api/custom-records/order-meta", new {id = metadataId, parentId = id, projectWork = "PRL"});
        using var form = new MultipartFormDataContent { { new StringContent("documento sintético"), "file", "doc.txt" } };
        using var upload = await _client.PostAsync($"/api/attachments/databook-docs/{id}/indice", form);
        upload.EnsureSuccessStatusCode();
        var attachment = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(_app.Folder, "test.db")};Pooling=False");
        await connection.OpenAsync();
        await using var statement = connection.CreateCommand();
        statement.CommandText = "CREATE TRIGGER prevent_test_delete BEFORE DELETE ON ProductionOrders BEGIN SELECT RAISE(ABORT, 'fail after child removal'); END;";
        await statement.ExecuteNonQueryAsync();

        using var failed = await _client.DeleteAsync($"/api/production-orders/{id}");
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        var problem = await failed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problem.TryGetProperty("reference", out _));
        Assert.DoesNotContain("fail after child removal", problem.GetRawText());
        Assert.Equal("documento sintético", await _client.GetStringAsync(attachment));
        Assert.Equal("PRL", (await GetJson($"/api/production-orders/{id}")).GetProperty("customMetadata").GetProperty("projectWork").GetString());

        statement.CommandText = "DROP TRIGGER prevent_test_delete;";
        await statement.ExecuteNonQueryAsync();
        using var deleted = await _client.DeleteAsync($"/api/production-orders/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(attachment)).StatusCode);
    }

    [Fact]
    public async Task DataBookCoverageAndZipAgreeOnLinkedAndMissingPhysicalFiles()
    {
        await Login();
        var order = await CreateOrder();
        var material = Guid.NewGuid();
        await Post("/api/custom-records/order-material", new {id = material, parentId = order, materialName = "Chapa teste", heatNumber = "HT-001"});
        using var manual = new MultipartFormDataContent { { new StringContent("índice"), "file", "indice.txt" } };
        using var linked = new MultipartFormDataContent { { new StringContent("certificado"), "file", "certificado.txt" } };
        using var a = await _client.PostAsync($"/api/attachments/databook-docs/{order}/indice", manual);
        using var b = await _client.PostAsync($"/api/attachments/material/{material}/certificado", linked);
        a.EnsureSuccessStatusCode(); b.EnsureSuccessStatusCode();

        var coverage = (await GetJson("/api/databook-documents/coverage")).GetProperty(order.ToString());
        Assert.Contains(coverage.EnumerateArray(), c => c.GetString() == "certificados-materiais");
        Assert.Contains(coverage.EnumerateArray(), c => c.GetString() == "indice");
        var path = $"/api/databook-documents/{order}/zip?categories=indice%2Ccertificados-materiais";
        using (var zip = new ZipArchive(new MemoryStream(await _client.GetByteArrayAsync(path)), ZipArchiveMode.Read))
            Assert.NotNull(zip.GetEntry("01 - CERTIFICADOS DE MATERIAIS/certificado.txt"));
        var linkedFile = Path.GetFileName((await b.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString())!;
        File.Delete(Path.Combine(_app.Folder, "wwwroot", "uploads", linkedFile));
        var remaining = (await GetJson("/api/databook-documents/coverage")).GetProperty(order.ToString());
        Assert.Equal("indice", Assert.Single(remaining.EnumerateArray()).GetString());
        using var after = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Conflict, after.StatusCode);
        var failure = await after.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(failure.GetProperty("attachments").EnumerateArray(), item =>
            item.GetProperty("name").GetString() == "certificado.txt" &&
            item.GetProperty("reason").GetString() == "Anexo não encontrado");
        // A missing certificate outside the requested model must not block the index ZIP.
        using var indexZip = new ZipArchive(new MemoryStream(await _client.GetByteArrayAsync($"/api/databook-documents/{order}/zip?categories=indice")), ZipArchiveMode.Read);
        Assert.NotNull(indexZip.GetEntry("00 - INDICE/indice.txt"));
    }

    [Fact]
    public async Task MissingApiRouteUsesJsonAndSystemStatusRequiresAuthentication()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/system/status")).StatusCode);
        await Login();
        using var missing = await _client.GetAsync("/api/rota-inexistente");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("application/json", missing.Content.Headers.ContentType!.MediaType);
        var status = await GetJson("/api/system/status");
        Assert.True(status.GetProperty("database").GetBoolean());
        Assert.False(status.GetProperty("backupEnabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("lastBackup").ValueKind);
    }

    [Fact]
    public async Task ReadOnlyUserCannotAccessBackupOrChangeOrders()
    {
        using var login = await _client.PostAsJsonAsync("/api/auth/login", new { username = "consulta", password = TestApp.Password });
        login.EnsureSuccessStatusCode();
        var session = await login.Content.ReadFromJsonAsync<JsonElement>();
        _client.DefaultRequestHeaders.Add("X-TankFlow-Session", session.GetProperty("token").GetString());
        var status = await GetJson("/api/system/status");
        Assert.True(status.GetProperty("api").GetBoolean());
        Assert.False(status.TryGetProperty("database", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.GetAsync("/api/backup/list")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.PostAsJsonAsync("/api/production-orders", new { })).StatusCode);
    }

    [Fact]
    public async Task OrderListRetainsLatestMetadataAndOperationCounts()
    {
        await Login();
        var a = await CreateOrder();
        var b = await CreateOrder();
        await Post("/api/custom-records/order-meta", new { id = Guid.NewGuid(), parentId = a, projectWork = "PRT" });
        await Post("/api/custom-records/order-meta", new { id = Guid.NewGuid(), parentId = a, projectWork = "PRL" });
        var entries = (await GetJson("/api/production-orders")).EnumerateArray().ToDictionary(order => order.GetProperty("id").GetGuid());
        Assert.Equal("PRL", entries[a].GetProperty("projectWork").GetString());
        Assert.Equal(6, entries[a].GetProperty("operations").GetInt32());
        Assert.Equal(JsonValueKind.Null, entries[b].GetProperty("projectWork").ValueKind);
    }


    private async Task<(string Id, string Stored)> UploadDataBookAttachment(Guid order, string name, string text = "documento")
    {
        using var form = new MultipartFormDataContent { { new StringContent(text), "file", name } };
        using var response = await _client.PostAsync($"/api/attachments/databook-docs/{order}/indice", form);
        response.EnsureSuccessStatusCode();
        var info = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (info.GetProperty("id").GetString()!, Path.GetFileName(info.GetProperty("url").GetString())!);
    }

    private async Task SetStoredName(string id, string stored)
    {
        await using var db = new SqliteConnection($"Data Source={Path.Combine(_app.Folder, "test.db")};Pooling=False");
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE TankFlowAttachments SET StoredName=$stored WHERE Id=$id";
        cmd.Parameters.AddWithValue("$stored", stored);
        cmd.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task BackupReportsMissingAttachmentsAndPreservesRecoverableData()
    {
        await Login();
        var order = await CreateOrder();
        var present = await UploadDataBookAttachment(order, "presente.txt", "conteudo recuperavel");
        var absent = await UploadDataBookAttachment(order, "ausente.txt");
        File.Delete(Path.Combine(_app.Folder, "wwwroot", "uploads", absent.Stored));

        using var response = await _client.PostAsJsonAsync("/api/backup/create", new { });
        response.EnsureSuccessStatusCode();
        Assert.Equal("1", response.Headers.GetValues("X-TankFlow-Missing-Attachments").Single());
        using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("database/tankflow.db"));
        Assert.NotNull(zip.GetEntry("uploads/" + present.Stored));
        Assert.Null(zip.GetEntry("uploads/" + absent.Stored));
        using var metadata = await JsonDocument.ParseAsync(zip.GetEntry("backup-info.json")!.Open());
        Assert.Equal(1, metadata.RootElement.GetProperty("missingAttachments").GetInt32());
        Assert.Equal(2, (await GetJson($"/api/attachments/databook-docs/{order}")).GetArrayLength());
        Assert.Equal(1, (await GetJson("/api/system/status")).GetProperty("lastBackupMissingAttachments").GetInt32());
    }

    [Fact]
    public async Task SystemStatusHandlesLegacyBackupWithoutAttachmentVerification()
    {
        await Login();
        using var response = await _client.PostAsJsonAsync("/api/backup/create", new { });
        response.EnsureSuccessStatusCode();
        var path = Directory.GetFiles(Path.Combine(_app.Folder, "backups"), "TankFlow_*.zip").Single();
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            zip.GetEntry("backup-info.json")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("backup-info.json").Open());
            await writer.WriteAsync("{\"missingAttachments\":null}");
        }
        Assert.Equal(JsonValueKind.Null, (await GetJson("/api/system/status")).GetProperty("lastBackupMissingAttachments").ValueKind);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task MissingAttachmentsReturnAllNamesAndKeepDatabaseRecords(int missingCount)
    {
        await Login();
        var order = await CreateOrder();
        var uploaded = new List<(string Id, string Stored)>();
        for (var i = 0; i < missingCount; i++)
            uploaded.Add(await UploadDataBookAttachment(order, $"ausente-{i}.txt"));
        foreach (var entry in uploaded) File.Delete(Path.Combine(_app.Folder,"wwwroot","uploads",entry.Stored));
        using var response = await _client.GetAsync($"/api/databook-documents/{order}/zip?categories=indice");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotEqual("application/zip", response.Content.Headers.ContentType?.MediaType);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("OP-TESTE-", result.GetProperty("orderNumber").GetString());
        var issues = result.GetProperty("attachments").EnumerateArray().ToArray();
        Assert.Equal(missingCount, issues.Length);
        for (var i = 0; i < missingCount; i++)
            Assert.Contains(issues, item => item.GetProperty("name").GetString() == $"ausente-{i}.txt" && item.GetProperty("reason").GetString() == "Anexo não encontrado");
        Assert.Equal(missingCount, (await GetJson($"/api/attachments/databook-docs/{order}")).GetArrayLength());
    }

    [Fact]
    public async Task MissingLinkedWelderAndLpAttachmentsAreReported()
    {
        await Login();
        var order = await CreateOrder();
        var welder = Guid.NewGuid();
        var report = Guid.NewGuid();
        await Post("/api/custom-records/order-welder", new { id = welder, parentId = order });
        await Post("/api/custom-records/lp-report", new { id = report, parentId = order });
        using var first = new MultipartFormDataContent { { new StringContent("eps"), "file", "eps.txt" } };
        using var second = new MultipartFormDataContent { { new StringContent("lp"), "file", "lp.txt" } };
        using var uploadA = await _client.PostAsync($"/api/attachments/order-welder/{welder}/EPS", first);
        using var uploadB = await _client.PostAsync($"/api/attachments/lp-report/{report}/arquivo", second);
        uploadA.EnsureSuccessStatusCode(); uploadB.EnsureSuccessStatusCode();
        foreach (var response in new[] { uploadA, uploadB })
        {
            var info = await response.Content.ReadFromJsonAsync<JsonElement>();
            File.Delete(Path.Combine(_app.Folder, "wwwroot", "uploads", Path.GetFileName(info.GetProperty("url").GetString())!));
        }
        using var result = await _client.GetAsync($"/api/databook-documents/{order}/zip");
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        var names = (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("attachments").EnumerateArray()
            .Select(item => item.GetProperty("name").GetString()).ToArray();
        Assert.Equal(2, names.Length);
        Assert.Contains("EPS - eps.txt", names);
        Assert.Contains("lp.txt", names);
    }

    [Fact]
    public async Task InvalidStoredPathIsRejectedWithoutDeletingOrReadingOutsideUploads()
    {
        await Login();
        var order = await CreateOrder();
        var file = await UploadDataBookAttachment(order, "caminho-invalido.txt");
        await SetStoredName(file.Id, "../fora.txt");
        using var response = await _client.GetAsync($"/api/databook-documents/{order}/zip");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var issue = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("attachments").EnumerateArray());
        Assert.Equal("Caminho do anexo inválido", issue.GetProperty("reason").GetString());
        Assert.Equal("caminho-invalido.txt", issue.GetProperty("name").GetString());
        Assert.True(File.Exists(Path.Combine(_app.Folder, "wwwroot", "uploads", file.Stored)));
        Assert.Single((await GetJson($"/api/attachments/databook-docs/{order}")).EnumerateArray());
    }

    [Theory]
    [InlineData("inaccessible", "Anexo inacessível")]
    [InlineData("read", "Falha na leitura do anexo")]
    [InlineData("disappeared", "Anexo não encontrado")]
    public async Task InaccessibleAndUnreadableAttachmentCannotProduceZip(string fault, string reason)
    {
        await Login();
        var order = await CreateOrder();
        var file = await UploadDataBookAttachment(order, "teste-leitura.txt");
        _app.FileAccess.Fault = fault;
        _app.FileAccess.Target = file.Stored;
        using var response = await _client.GetAsync($"/api/databook-documents/{order}/zip");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var issue = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("attachments").EnumerateArray());
        Assert.Equal("teste-leitura.txt", issue.GetProperty("name").GetString());
        Assert.Equal(reason, issue.GetProperty("reason").GetString());
        Assert.True(File.Exists(Path.Combine(_app.Folder,"wwwroot","uploads",file.Stored)));
        Assert.Single((await GetJson($"/api/attachments/databook-docs/{order}")).EnumerateArray());
        if (_app.FileAccess.TemporaryPath is not null) Assert.False(File.Exists(_app.FileAccess.TemporaryPath));
    }

    [Fact]
    public async Task CompressionFailureDoesNotReturnOrLeavePartialZip()
    {
        await Login();
        var order = await CreateOrder();
        var file = await UploadDataBookAttachment(order, "preservado.txt");
        _app.FileAccess.Fault = "write";
        using var response = await _client.GetAsync($"/api/databook-documents/{order}/zip");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.NotEqual("application/zip", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Falha na compactação", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.NotNull(_app.FileAccess.TemporaryPath);
        Assert.False(File.Exists(_app.FileAccess.TemporaryPath));
        Assert.True(File.Exists(Path.Combine(_app.Folder,"wwwroot","uploads",file.Stored)));
        Assert.Single((await GetJson($"/api/attachments/databook-docs/{order}")).EnumerateArray());
    }

    [Theory]
    [InlineData("PRT")]
    [InlineData("PRL")]
    public async Task ManyAttachmentsAndWorkTypeSurviveDataBookGeneration(string work)
    {
        await Login();
        var order = await CreateOrder();
        await Post("/api/custom-records/order-meta", new { id = Guid.NewGuid(), parentId = order, projectWork = work });
        for (var i = 0; i < 50; i++) await UploadDataBookAttachment(order, $"arquivo-{i:D2}.txt", $"conteudo {i}");
        var path = $"/api/databook-documents/{order}/zip?categories=indice";
        using var response = await _client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        for (var i = 0; i < 50; i++)
        {
            var entry = zip.GetEntry($"00 - INDICE/arquivo-{i:D2}.txt");
            Assert.NotNull(entry);
            using var reader = new StreamReader(entry.Open());
            Assert.Equal($"conteudo {i}", await reader.ReadToEndAsync());
        }
        Assert.Equal(work, (await GetJson($"/api/production-orders/{order}")).GetProperty("customMetadata").GetProperty("projectWork").GetString());
        Assert.Equal(50, (await GetJson($"/api/attachments/databook-docs/{order}")).GetArrayLength());
    }

    private sealed class FaultingFileAccess : DataBookFileAccess
    {
        public string? Fault { get; set; }
        public string? Target { get; set; }
        public string? TemporaryPath { get; private set; }
        private int _targetOpens;
        public override Stream OpenAttachment(string path)
        {
            if (Path.GetFileName(path) == Target)
            {
                _targetOpens++;
                if (Fault == "inaccessible") throw new UnauthorizedAccessException();
                if (Fault == "disappeared" && _targetOpens > 1) throw new FileNotFoundException();
                if (Fault == "read" && _targetOpens > 1) return new FaultingStream(base.OpenAttachment(path), failRead:true);
            }
            return base.OpenAttachment(path);
        }
        public override Stream CreateTemporaryZip()
        {
            var stream = base.CreateTemporaryZip();
            TemporaryPath = ((FileStream)stream).Name;
            return Fault == "write" ? new FaultingStream(stream, failWrite:true) : stream;
        }
    }

    private sealed class FaultingStream(Stream inner, bool failRead = false, bool failWrite = false) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => failRead ? throw new IOException("synthetic read error") : inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            failRead ? ValueTask.FromException<int>(new IOException("synthetic read error")) : inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) { if (failWrite) throw new IOException("synthetic zip error"); inner.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { if (failWrite) throw new IOException("synthetic zip error"); inner.Write(buffer); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            failWrite ? ValueTask.FromException(new IOException("synthetic zip error")) : inner.WriteAsync(buffer, cancellationToken);
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override async ValueTask DisposeAsync() { await inner.DisposeAsync(); GC.SuppressFinalize(this); }
    }

    [Fact]
    public async Task CustomRecordCannotOverwriteAnotherTypeOrParent()
    {
        await Login();
        var order = await CreateOrder();
        var record = Guid.NewGuid();
        await Post("/api/custom-records/archive-state", new { id = record, parentId = order, status = "closed" });
        using var conflict = await _client.PostAsJsonAsync("/api/custom-records/completed-hidden", new { id = record, parentId = order });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var otherOrder = await CreateOrder();
        using var crossParent = await _client.PostAsJsonAsync("/api/custom-records/archive-state", new { id = record, parentId = otherOrder, status = "reopened" });
        Assert.Equal(HttpStatusCode.Conflict, crossParent.StatusCode);
        var state = Assert.Single((await GetJson($"/api/custom-records/archive-state?parentId={order}")).EnumerateArray());
        Assert.Equal("closed", state.GetProperty("status").GetString());
        Assert.Empty((await GetJson($"/api/custom-records/completed-hidden?parentId={order}")).EnumerateArray());
        await Post("/api/custom-records/completed-hidden", new { id = Guid.NewGuid(), parentId = order });
        Assert.Single((await GetJson($"/api/custom-records/archive-state?parentId={order}")).EnumerateArray());
    }

    [Fact]
    public async Task MaterialDeletionIsAtomicWithCertificateRecordsAndFiles()
    {
        await Login();
        var order = await CreateOrder();
        var material = Guid.NewGuid();
        await Post("/api/custom-records/order-material", new { id = material, parentId = order, materialName = "Chapa", heatNumber = "HT-1" });
        using var form = new MultipartFormDataContent { { new StringContent("certificado"), "file", "certificado.txt" } };
        using var upload = await _client.PostAsync($"/api/attachments/material/{material}/certificado", form);
        upload.EnsureSuccessStatusCode();
        var url = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString();
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(_app.Folder, "test.db")};Pooling=False");
        await connection.OpenAsync();
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "CREATE TRIGGER block_material BEFORE DELETE ON TankFlowCustomRecords WHEN OLD.RecordType='order-material' BEGIN SELECT RAISE(ABORT, 'synthetic marker'); END";
        await cmd.ExecuteNonQueryAsync();
        using (var fail = await _client.DeleteAsync($"/api/custom-records/order-material/{material}"))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, fail.StatusCode);
            var failure = await fail.Content.ReadFromJsonAsync<JsonElement>();
            var reference = failure.GetProperty("reference").GetString();
            var log = await File.ReadAllTextAsync(Path.Combine(_app.Folder, "tankflow-errors.log"));
            Assert.Contains(reference!, log);
            Assert.DoesNotContain("synthetic marker", log);
            Assert.DoesNotContain(TestApp.Password, log);
        }
        Assert.Equal("certificado", await _client.GetStringAsync(url));
        Assert.Single((await GetJson($"/api/custom-records/order-material?parentId={order}")).EnumerateArray());
        Assert.Single((await GetJson($"/api/attachments/material/{material}")).EnumerateArray());
        cmd.CommandText = "DROP TRIGGER block_material";
        await cmd.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/custom-records/order-material/{material}")).StatusCode);
        Assert.Empty((await GetJson($"/api/custom-records/order-material?parentId={order}")).EnumerateArray());
        Assert.Empty((await GetJson($"/api/attachments/material/{material}")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task EquipmentDeletionRollsBackAttachmentsAndArchiveWhenDatabaseRejectsDelete()
    {
        await Login();
        var asset = Guid.NewGuid();
        var archive = Guid.NewGuid();
        await Post("/api/custom-records/machine-maintenance", new { id=asset, parentId="machine-maintenance", tag="TESTE" });
        await Post("/api/custom-records/equipment-archive", new { id=archive, parentId="machine-maintenance", originalId=asset.ToString(), originalType="machine-maintenance" });
        using var form = new MultipartFormDataContent { { new StringContent("arquivo equipamento"), "file", "manutencao.txt" } };
        using var upload = await _client.PostAsync($"/api/attachments/machine-maintenance/{asset}/maintenance-document", form);
        upload.EnsureSuccessStatusCode();
        var url=(await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString();
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(_app.Folder, "test.db")};Pooling=False");
        await connection.OpenAsync();
        await using var cmd=connection.CreateCommand();
        cmd.CommandText="CREATE TRIGGER block_asset BEFORE DELETE ON TankFlowCustomRecords WHEN OLD.RecordType='machine-maintenance' BEGIN SELECT RAISE(ABORT, 'failure'); END";
        await cmd.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.InternalServerError,(await _client.DeleteAsync($"/api/equipment-archive/{archive}")).StatusCode);
        Assert.Equal("arquivo equipamento",await _client.GetStringAsync(url));
        Assert.Single((await GetJson("/api/custom-records/equipment-archive")).EnumerateArray());
        Assert.Single((await GetJson("/api/custom-records/machine-maintenance")).EnumerateArray());
        cmd.CommandText="DROP TRIGGER block_asset";
        await cmd.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.NoContent,(await _client.DeleteAsync($"/api/equipment-archive/{archive}")).StatusCode);
        Assert.Empty((await GetJson("/api/custom-records/equipment-archive")).EnumerateArray());
        Assert.Empty((await GetJson("/api/custom-records/machine-maintenance")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound,(await _client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task CompleteAndReopenRollBackWhenArchiveStateCannotBeWritten()
    {
        await Login();
        var order=await CreateOrder();
        await Post("/api/custom-records/order-process", new { id=Guid.NewGuid(), parentId=order, status="Concluído", approval="Aprovado" });
        await using var connection=new SqliteConnection($"Data Source={Path.Combine(_app.Folder, "test.db")};Pooling=False");
        await connection.OpenAsync();
        await using var cmd=connection.CreateCommand();
        cmd.CommandText="CREATE TRIGGER block_archive_insert BEFORE INSERT ON TankFlowCustomRecords WHEN NEW.RecordType='archive-state' BEGIN SELECT RAISE(ABORT, 'failure'); END";
        await cmd.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.InternalServerError,(await _client.PostAsJsonAsync($"/api/production-orders/{order}/complete",new {})).StatusCode);
        Assert.Equal("Draft",(await GetJson($"/api/production-orders/{order}")).GetProperty("status").GetString());
        Assert.Empty((await GetJson($"/api/custom-records/archive-state?parentId={order}")).EnumerateArray());
        cmd.CommandText="DROP TRIGGER block_archive_insert";
        await cmd.ExecuteNonQueryAsync();
        await Post($"/api/production-orders/{order}/complete");
        Assert.Equal("completed",Assert.Single((await GetJson($"/api/custom-records/archive-state?parentId={order}")).EnumerateArray()).GetProperty("status").GetString());
        cmd.CommandText="CREATE TRIGGER block_archive_update BEFORE UPDATE ON TankFlowCustomRecords WHEN OLD.RecordType='archive-state' BEGIN SELECT RAISE(ABORT, 'failure'); END";
        await cmd.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.InternalServerError,(await _client.PostAsJsonAsync($"/api/production-orders/{order}/reopen",new {})).StatusCode);
        Assert.Equal("Completed",(await GetJson($"/api/production-orders/{order}")).GetProperty("status").GetString());
        Assert.Equal("completed",Assert.Single((await GetJson($"/api/custom-records/archive-state?parentId={order}")).EnumerateArray()).GetProperty("status").GetString());
        cmd.CommandText="DROP TRIGGER block_archive_update";
        await cmd.ExecuteNonQueryAsync();
        await Post($"/api/production-orders/{order}/reopen");
        Assert.Equal("InProgress",(await GetJson($"/api/production-orders/{order}")).GetProperty("status").GetString());
        Assert.Equal("reopened",Assert.Single((await GetJson($"/api/custom-records/archive-state?parentId={order}")).EnumerateArray()).GetProperty("status").GetString());
        cmd.CommandText="PRAGMA integrity_check";
        Assert.Equal("ok",await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task CategoryArchiveRollsBackIfStateWriteFails()
    {
        await Login();
        var order=await CreateOrder();
        await using var connection=new SqliteConnection($"Data Source={Path.Combine(_app.Folder, "test.db")};Pooling=False");
        await connection.OpenAsync();
        await using var cmd=connection.CreateCommand();
        cmd.CommandText="CREATE TRIGGER block_archive_state BEFORE INSERT ON TankFlowCustomRecords WHEN NEW.RecordType='archive-state' BEGIN SELECT RAISE(ABORT, 'failure'); END";
        await cmd.ExecuteNonQueryAsync();
        using var fail=await _client.PostAsJsonAsync($"/api/production-orders/{order}/archive-entry",new { category="materials", items=new[] { "certificado" } });
        Assert.Equal(HttpStatusCode.InternalServerError,fail.StatusCode);
        Assert.Empty((await GetJson($"/api/custom-records/archive-entry?parentId={order}")).EnumerateArray());
        Assert.Empty((await GetJson($"/api/custom-records/archive-state?parentId={order}")).EnumerateArray());
        cmd.CommandText="DROP TRIGGER block_archive_state";
        await cmd.ExecuteNonQueryAsync();
        using var success=await _client.PostAsJsonAsync($"/api/production-orders/{order}/archive-entry",new { category="materials", items=new[] { "certificado" } });
        Assert.Equal(HttpStatusCode.OK,success.StatusCode);
        Assert.Single((await GetJson($"/api/custom-records/archive-entry?parentId={order}")).EnumerateArray());
        Assert.Equal("archived",Assert.Single((await GetJson($"/api/custom-records/archive-state?parentId={order}")).EnumerateArray()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task AttachmentsRejectDeletedSourcesAndLeaveNoOrphanFiles()
    {
        await Login();
        var order=await CreateOrder();
        var material=Guid.NewGuid();
        await Post("/api/custom-records/order-material",new {id=material,parentId=order,materialName="Chapa",heatNumber="HT"});
        Assert.Equal(HttpStatusCode.NoContent,(await _client.DeleteAsync($"/api/custom-records/order-material/{material}")).StatusCode);
        using (var form=new MultipartFormDataContent { { new StringContent("certificado"),"file","certificado.txt" } })
        using (var response=await _client.PostAsync($"/api/attachments/material/{material}/certificado",form))
            Assert.Equal(HttpStatusCode.NotFound,response.StatusCode);
        Assert.Empty((await GetJson($"/api/attachments/material/{material}")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent,(await _client.DeleteAsync($"/api/production-orders/{order}")).StatusCode);
        using var orphanRecord = await _client.PostAsJsonAsync("/api/custom-records/order-material", new { id=Guid.NewGuid(),parentId=order,materialName="Teste",heatNumber="HT" });
        Assert.Equal(HttpStatusCode.NotFound,orphanRecord.StatusCode);
        using (var form=new MultipartFormDataContent { { new StringContent("anexo"),"file","anexo.txt" } })
        using (var response=await _client.PostAsync($"/api/attachments/databook-docs/{order}/indice",form))
            Assert.Equal(HttpStatusCode.NotFound,response.StatusCode);
        var uploads=Path.Combine(_app.Folder,"wwwroot","uploads");
        Assert.Empty(Directory.Exists(uploads) ? Directory.GetFiles(uploads) : Array.Empty<string>());
    }

    [Fact]
    public async Task ConcurrentOrderDeleteAndAttachmentUploadLeaveNoDanglingRecords()
    {
        await Login();
        for (var i = 0; i < 5; i++)
        {
            var order=await CreateOrder();
            using var form=new MultipartFormDataContent { { new StringContent("anexo concorrente"),"file","anexo.txt" } };
            var upload=_client.PostAsync($"/api/attachments/databook-docs/{order}/indice",form);
            var deletion=_client.DeleteAsync($"/api/production-orders/{order}");
            using var uploadResult=await upload;
            using var deleteResult=await deletion;
            Assert.Equal(HttpStatusCode.NoContent,deleteResult.StatusCode);
            Assert.True(uploadResult.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound,
                $"Unexpected attachment status: {uploadResult.StatusCode}");
            Assert.Empty((await GetJson($"/api/attachments/databook-docs/{order}")).EnumerateArray());
        }
        var uploads=Path.Combine(_app.Folder,"wwwroot","uploads");
        Assert.Empty(Directory.Exists(uploads) ? Directory.GetFiles(uploads) : Array.Empty<string>());
    }

    [Fact]
    public async Task LegacyDatabaseDownloadIncludesUncheckpointedWalFromConfiguredDatabase()
    {
        await Login();
        var path=Path.Combine(_app.Folder,"test.db");
        await using var keep=new SqliteConnection($"Data Source={path};Pooling=False");
        await keep.OpenAsync();
        await using var command=keep.CreateCommand();
        command.CommandText="PRAGMA wal_autocheckpoint=0";
        await command.ExecuteNonQueryAsync();
        var id=await CreateOrder();
        Assert.True(File.Exists(path+"-wal") && new FileInfo(path+"-wal").Length>0);
        using var response=await _client.GetAsync("/api/backup/database");
        response.EnsureSuccessStatusCode();
        Assert.Equal("application/octet-stream",response.Content.Headers.ContentType?.MediaType);
        var exported=Path.Combine(_app.Folder,"export.db");
        await File.WriteAllBytesAsync(exported,await response.Content.ReadAsByteArrayAsync());
        await using var copy=new SqliteConnection($"Data Source={exported};Mode=ReadOnly;Pooling=False");
        await copy.OpenAsync();
        await using var query=copy.CreateCommand();
        query.CommandText="SELECT COUNT(*) FROM ProductionOrders WHERE Id=$id";
        query.Parameters.AddWithValue("$id",id.ToString().ToUpperInvariant());
        Assert.Equal(1L,await query.ExecuteScalarAsync());
        query.CommandText="PRAGMA integrity_check";
        Assert.Equal("ok",await query.ExecuteScalarAsync());
    }

    [Fact]
    public async Task ConcurrentUserCreationsDoNotOverwriteEachOther()
    {
        await Login();
        var path=Path.Combine(_app.Folder,"appsettings.json");
        await File.WriteAllTextAsync(path,JsonSerializer.Serialize(new { Auth = new { Users = new[] { new {Username="teste",Password=TestApp.Password,Role="Admin"} } } }));
        var responses=await Task.WhenAll(Enumerable.Range(0,8).Select(i =>
            _client.PostAsJsonAsync("/api/admin/users",new { username=$"user{i}",password="synthetic-secret",role="Operador" })));
        foreach(var response in responses) { Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync()); response.Dispose(); }
        using var document=JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var users=document.RootElement.GetProperty("Auth").GetProperty("Users").EnumerateArray().ToArray();
        Assert.Equal(9,users.Length);
        for(var i=0;i<8;i++) Assert.Contains(users,u=>u.GetProperty("Username").GetString()==$"user{i}" && u.GetProperty("Password").GetString()!.StartsWith("pbkdf2$"));
        Assert.DoesNotContain("synthetic-secret",await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task UpdatedOrderAndAttachmentPersistAfterRestart()
    {
        await Login();
        var id=await CreateOrder();
        var attachment=await UploadDataBookAttachment(id,"persistente.txt","arquivo persistente");
        await Post("/api/custom-records/order-meta",new { id=Guid.NewGuid(),parentId=id,projectWork="PRL" });
        var folder=_app.Folder;
        _client.Dispose(); _app.KeepFiles=true; _app.Dispose();
        using var restarted=new TestApp(folder);
        using var client=restarted.CreateClient();
        using var login=await client.PostAsJsonAsync("/api/auth/login",new { username="teste",password=TestApp.Password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("X-TankFlow-Session",(await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        var order=await client.GetFromJsonAsync<JsonElement>($"/api/production-orders/{id}");
        Assert.Equal("PRL",order.GetProperty("customMetadata").GetProperty("projectWork").GetString());
        Assert.Equal("arquivo persistente",await client.GetStringAsync("/api/attachments/file/"+attachment.Stored));
        await using var db=new SqliteConnection($"Data Source={Path.Combine(folder,"test.db")};Pooling=False");
        await db.OpenAsync(); await using var cmd=db.CreateCommand(); cmd.CommandText="PRAGMA integrity_check";
        Assert.Equal("ok",await cmd.ExecuteScalarAsync());
    }

    public void Dispose() { _client.Dispose(); _app.Dispose(); }

    private sealed class TestApp : WebApplicationFactory<Program>
    {
        public const string Password = "senha-sintetica-para-testes";
        private readonly string _folder;
        private readonly bool _development;
        private readonly string? _poloQrPublicBaseUrl;
        public string Folder => _folder;
        public bool KeepFiles { get; set; }
        public FaultingFileAccess FileAccess { get; } = new();
        public TestApp(string? folder = null, bool development = false, string? poloQrPublicBaseUrl = null)
        {
            _folder = folder ?? Path.Combine(Path.GetTempPath(), "tankflow-test-" + Guid.NewGuid().ToString("N"));
            _development = development;
            _poloQrPublicBaseUrl = poloQrPublicBaseUrl;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(Path.Combine(_folder, "wwwroot"));
            var salt = RandomNumberGenerator.GetBytes(16);
            var hash = Rfc2898DeriveBytes.Pbkdf2(Password, salt, 210000, HashAlgorithmName.SHA256, 32);
            var encodedPassword = $"pbkdf2$210000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
            builder.UseContentRoot(_folder).UseWebRoot(Path.Combine(_folder, "wwwroot")).UseEnvironment(_development ? "Development" : "Production");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite", ["Database:Sqlite"] = $"Data Source={Path.Combine(_folder, "test.db")}",
                ["PoloQr:PublicBaseUrl"] = _poloQrPublicBaseUrl,
                ["Backup:DailyEnabled"] = "false", ["Auth:Users:0:Username"] = "teste", ["Auth:Users:0:Password"] = encodedPassword,
                ["Auth:Users:0:Role"] = "Admin",
                ["Auth:Users:1:Username"] = "consulta", ["Auth:Users:1:Password"] = encodedPassword,
                ["Auth:Users:1:Role"] = "Somente leitura",
                ["Auth:Users:2:Username"] = "operacao", ["Auth:Users:2:Password"] = encodedPassword, ["Auth:Users:2:Role"] = "Operador",
                ["Auth:Users:3:Username"] = "qualidade", ["Auth:Users:3:Password"] = encodedPassword, ["Auth:Users:3:Role"] = "Qualidade",
                ["Auth:Users:4:Username"] = "semperfil", ["Auth:Users:4:Password"] = encodedPassword
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DataBookFileAccess>();
                services.AddSingleton<DataBookFileAccess>(FileAccess);
                services.RemoveAll<DbContextOptions<TankFlowDbContext>>();
                services.RemoveAll<TankFlowDbContext>();
                services.AddDbContext<TankFlowDbContext>(options => options.UseSqlite($"Data Source={Path.Combine(_folder, "test.db")}"));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!KeepFiles && Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }
    }
}
