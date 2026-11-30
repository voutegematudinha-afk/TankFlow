using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PdfSharp.Pdf.IO;
using TankFlow.Infrastructure.Persistence;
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
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent("documento de teste"u8.ToArray()), "file", "certificado.txt");
        var uploaded = await _client.PostAsync($"/api/attachments/databook-docs/{id}/indice", form);
        uploaded.EnsureSuccessStatusCode();
        var attachment = (await uploaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        using var backupResponse = await _client.PostAsJsonAsync("/api/backup/create", new { });
        backupResponse.EnsureSuccessStatusCode();
        var bytes = await backupResponse.Content.ReadAsByteArrayAsync();
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            Assert.NotNull(zip.GetEntry("database/tankflow.db"));
            Assert.Contains(zip.Entries, e => e.FullName.StartsWith("uploads/"));
        }
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/production-orders/{id}")).StatusCode);
        using var restore = new MultipartFormDataContent();
        restore.Add(new ByteArrayContent(bytes), "backup", "backup.zip");
        var restored = await _client.PostAsync("/api/backup/restore", restore);
        Assert.True(restored.IsSuccessStatusCode, await restored.Content.ReadAsStringAsync());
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
    }

    public void Dispose() { _client.Dispose(); _app.Dispose(); }

    private sealed class TestApp : WebApplicationFactory<Program>
    {
        public const string Password = "senha-sintetica-para-testes";
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "tankflow-test-" + Guid.NewGuid().ToString("N"));

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(Path.Combine(_folder, "wwwroot"));
            var salt = RandomNumberGenerator.GetBytes(16);
            var hash = Rfc2898DeriveBytes.Pbkdf2(Password, salt, 210000, HashAlgorithmName.SHA256, 32);
            var encodedPassword = $"pbkdf2$210000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
            builder.UseContentRoot(_folder).UseWebRoot(Path.Combine(_folder, "wwwroot")).UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite", ["Database:Sqlite"] = $"Data Source={Path.Combine(_folder, "test.db")}",
                ["Backup:DailyEnabled"] = "false", ["Auth:Users:0:Username"] = "teste", ["Auth:Users:0:Password"] = encodedPassword,
                ["Auth:Users:0:Role"] = "Admin"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<TankFlowDbContext>>();
                services.RemoveAll<TankFlowDbContext>();
                services.AddDbContext<TankFlowDbContext>(options => options.UseSqlite($"Data Source={Path.Combine(_folder, "test.db")}"));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }
    }
}
