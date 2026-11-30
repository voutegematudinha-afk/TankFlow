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

    [Fact]
    public async Task BackupWaitsForInFlightApiOperations()
    {
        await Login();
        var gate = _app.Services.GetRequiredService<RestoreGate>();
        using var read = await gate.EnterReadAsync(CancellationToken.None);
        var backup = _client.PostAsJsonAsync("/api/backup/create", new { });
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
        using var after = new ZipArchive(new MemoryStream(await _client.GetByteArrayAsync(path)), ZipArchiveMode.Read);
        Assert.Null(after.GetEntry("01 - CERTIFICADOS DE MATERIAIS/certificado.txt"));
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

    public void Dispose() { _client.Dispose(); _app.Dispose(); }

    private sealed class TestApp : WebApplicationFactory<Program>
    {
        public const string Password = "senha-sintetica-para-testes";
        private readonly string _folder;
        private readonly bool _development;
        public string Folder => _folder;
        public bool KeepFiles { get; set; }
        public TestApp(string? folder = null, bool development = false)
        {
            _folder = folder ?? Path.Combine(Path.GetTempPath(), "tankflow-test-" + Guid.NewGuid().ToString("N"));
            _development = development;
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
                ["Backup:DailyEnabled"] = "false", ["Auth:Users:0:Username"] = "teste", ["Auth:Users:0:Password"] = encodedPassword,
                ["Auth:Users:0:Role"] = "Admin",
                ["Auth:Users:1:Username"] = "consulta", ["Auth:Users:1:Password"] = encodedPassword,
                ["Auth:Users:1:Role"] = "Somente leitura"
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
            if (!KeepFiles && Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }
    }
}
