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
            Assert.Equal("TankFlow desktop fixture", await client.GetStringAsync("/"));
            using var login = await client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password });
            login.EnsureSuccessStatusCode();
            var loginBody = await login.Content.ReadFromJsonAsync<JsonElement>();
            client.DefaultRequestHeaders.Add("X-TankFlow-Session", loginBody.GetProperty("token").GetString());
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("anexo de exemplo"), "file", "amostra.txt");
            using var upload = await client.PostAsync($"/api/attachments/databook-docs/{Guid.NewGuid()}/indice", form);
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
            await app.StopAsync();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }
}
