using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using TankFlow.API;
using Xunit;

namespace TankFlow.IntegrationTests;

public sealed class DesktopInstallationTests
{
    [Fact]
    public async Task OptionalDailyMirrorCopiesTheValidatedLocalBackup()
    {
        var root = Directory.CreateTempSubdirectory("tankflow-mirror-test-").FullName;
        try
        {
            var data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
            var web = Directory.CreateDirectory(Path.Combine(root, "wwwroot")).FullName;
            var mirror = Path.Combine(root, "copia");
            var builder = DesktopInstallation.CreateBuilder(data, web, 0);
            builder.Configuration["Backup:MirrorFolder"] = mirror;
            await using var app = await TankFlowHost.BuildAsync(builder);
            await app.StartAsync();
            var name = $"TankFlow_daily_{DateTime.Now:yyyyMMdd}.zip";
            var copy = Path.Combine(mirror, name);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(copy)) await Task.Delay(30, timeout.Token);
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(data, "backups", name)), await File.ReadAllBytesAsync(copy));
            using var archive = ZipFile.OpenRead(copy);
            Assert.NotNull(archive.GetEntry("database/tankflow.db"));
            await app.StopAsync();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExistingInstallationBacksUpOnceBeforeNewVersionIsRecorded()
    {
        var root = Directory.CreateTempSubdirectory("tankflow-update-test-").FullName;
        try
        {
            var data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
            var web = Directory.CreateDirectory(Path.Combine(root, "wwwroot")).FullName;
            var builder = DesktopInstallation.CreateBuilder(data, web, 0);
            await DesktopInstallation.BackupBeforeUpdateAsync(builder, "0.4.0");
            Assert.False(Directory.Exists(Path.Combine(data, "backups")));
            await using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(data,"tankflow.db")};Pooling=False"))
            {
                await db.OpenAsync();
                await using var statement = db.CreateCommand();
                statement.CommandText = "CREATE TABLE demo (Id TEXT); INSERT INTO demo VALUES ('registro preservado');";
                await statement.ExecuteNonQueryAsync();
            }
            var uploads = Directory.CreateDirectory(Path.Combine(data, "uploads")).FullName;
            await File.WriteAllTextAsync(Path.Combine(uploads, "demo.txt"), "anexo preservado");
            await DesktopInstallation.BackupBeforeUpdateAsync(builder, "0.4.0");
            var folder = Path.Combine(data, "backups");
            var file = Assert.Single(Directory.GetFiles(folder, "TankFlow_pre_update_*.zip"));
            using (var zip = ZipFile.OpenRead(file))
            {
                Assert.NotNull(zip.GetEntry("database/tankflow.db"));
                Assert.NotNull(zip.GetEntry("uploads/demo.txt"));
            }
            Assert.False(File.Exists(Path.Combine(data,"installed-version.txt")));
            await DesktopInstallation.RecordInstalledVersionAsync(data, "0.4.0");
            await DesktopInstallation.BackupBeforeUpdateAsync(builder, "0.4.0");
            Assert.Single(Directory.GetFiles(folder, "*.zip"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task DesktopUsesLoopbackAndKeepsAccountDatabaseAndAttachmentsOutsideInstallation()
    {
        var root = Directory.CreateTempSubdirectory("tankflow-desktop-test-").FullName;
        var data = Path.Combine(root, "profile");
        var web = Directory.CreateDirectory(Path.Combine(root, "app", "wwwroot")).FullName;
        const string password = "senha-sintetica-de-teste";
        try
        {
            await File.WriteAllTextAsync(Path.Combine(web, "index.html"), "TankFlow desktop fixture");
            Assert.True(DesktopInstallation.NeedsAdministrator(data));
            Assert.Throws<ArgumentException>(() => DesktopInstallation.CreateAdministrator(data, "curta"));
            DesktopInstallation.CreateAdministrator(data, password);
            Assert.False(DesktopInstallation.NeedsAdministrator(data));
            Assert.Throws<IOException>(() => DesktopInstallation.CreateAdministrator(data, "uma-nova-senha"));
            Assert.DoesNotContain(password, await File.ReadAllTextAsync(Path.Combine(data, "appsettings.json")));

            var builder = DesktopInstallation.CreateBuilder(data, web, 0);
            builder.Configuration["Backup:DailyEnabled"] = "false";
            await using var app = await TankFlowHost.BuildAsync(builder);
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
            var address = new Uri(Assert.Single(addresses));
            Assert.Equal("127.0.0.1", address.Host);
            using var client = new HttpClient { BaseAddress = address };
            using var nativeDownload = new HttpClient { BaseAddress = address };
            Assert.Equal("TankFlow desktop fixture", await client.GetStringAsync("/"));
            using var login = await nativeDownload.PostAsJsonAsync("/api/auth/login", new { username = "admin", password });
            login.EnsureSuccessStatusCode();
            var loginBody = await login.Content.ReadFromJsonAsync<JsonElement>();
            client.DefaultRequestHeaders.Add("X-TankFlow-Session", loginBody.GetProperty("token").GetString());
            using var orderResponse = await client.PostAsJsonAsync("/api/production-orders", new
            {
                orderNumber = "OP-DOWNLOAD",
                productId = Guid.NewGuid(),
                productCode = "TQ",
                productDescription = "Teste ZIP",
                quantity = 1
            });
            orderResponse.EnsureSuccessStatusCode();
            var order = await orderResponse.Content.ReadFromJsonAsync<JsonElement>();
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("anexo de exemplo"), "file", "amostra.txt");
            using var upload = await client.PostAsync($"/api/attachments/databook-docs/{order.GetProperty("id").GetGuid()}/indice", form);
            upload.EnsureSuccessStatusCode();
            var uploaded = await upload.Content.ReadFromJsonAsync<JsonElement>();
            var downloadPath = uploaded.GetProperty("url").GetString()!;
            var uploadedFile = Path.GetFileName(downloadPath);
            Assert.True(File.Exists(Path.Combine(data, "tankflow.db")));
            Assert.True(File.Exists(Path.Combine(data, "uploads", uploadedFile)));
            Assert.False(Directory.Exists(Path.Combine(web, "uploads")));
            Assert.Equal("anexo de exemplo", await client.GetStringAsync(downloadPath));
            using var direct = await client.GetAsync("/uploads/" + uploadedFile);
            Assert.Equal(HttpStatusCode.NotFound, direct.StatusCode);

            using var backup = await client.PostAsync("/api/backup/create", null);
            backup.EnsureSuccessStatusCode();
            using var zip = new ZipArchive(await backup.Content.ReadAsStreamAsync());
            Assert.NotNull(zip.GetEntry("uploads/" + uploadedFile));
            Assert.NotNull(zip.GetEntry("database/tankflow.db"));
            Assert.Null(zip.GetEntry("appsettings.json"));
            Assert.Single(Directory.GetFiles(Path.Combine(data, "backups"), "*.zip"));

            var zipRoute = $"/api/databook-documents/{order.GetProperty("id").GetGuid()}/zip?categories=indice";
            using var anonymous = new HttpClient { BaseAddress = address };
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(zipRoute)).StatusCode);
            using (var directZip = new ZipArchive(await nativeDownload.GetStreamAsync(zipRoute)))
            {
                Assert.NotNull(directZip.GetEntry("00 - INDICE/"));
                Assert.NotNull(directZip.GetEntry("LEIA-ME_GERACAO.txt"));
            }
            using var crossSite = new HttpRequestMessage(HttpMethod.Get, zipRoute);
            crossSite.Headers.Add("Sec-Fetch-Site", "same-site");
            Assert.Equal(HttpStatusCode.Unauthorized, (await nativeDownload.SendAsync(crossSite)).StatusCode);
            using var cookieOnly = new HttpRequestMessage(HttpMethod.Get, "/api/production-orders");
            cookieOnly.Headers.TryAddWithoutValidation("Cookie", login.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(cookieOnly)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await nativeDownload.GetAsync(zipRoute)).StatusCode);
            await app.StopAsync();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }
}
