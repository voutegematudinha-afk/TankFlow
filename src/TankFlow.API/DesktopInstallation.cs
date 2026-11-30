using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace TankFlow.API;

public static class DesktopInstallation
{
    public const string Administrator = "admin";
    public const int MinimumPasswordLength = 12;

    public static bool NeedsAdministrator(string dataDirectory) =>
        !File.Exists(Path.Combine(dataDirectory, "appsettings.json"));

    public static void CreateAdministrator(string dataDirectory, string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinimumPasswordLength)
            throw new ArgumentException($"Use uma senha com pelo menos {MinimumPasswordLength} caracteres.", nameof(password));

        Directory.CreateDirectory(dataDirectory);
        var salt = RandomNumberGenerator.GetBytes(16);
        const int iterations = 210000;
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        var settings = new
        {
            Auth = new
            {
                Users = new[]
                {
                    new { Username = Administrator, Role = "Admin", Password =
                        $"pbkdf2${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}" }
                }
            }
        };
        var configuration = Path.Combine(dataDirectory, "appsettings.json");
        var temporary = configuration + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew))
            {
                JsonSerializer.Serialize(file, settings, new JsonSerializerOptions { WriteIndented = true });
                file.Flush(true);
            }
            File.Move(temporary, configuration);
        }
        finally { File.Delete(temporary); }
    }

    public static async Task BackupBeforeUpdateAsync(WebApplicationBuilder builder, string version)
    {
        var marker = Path.Combine(builder.Environment.ContentRootPath, "installed-version.txt");
        if (File.Exists(marker) && (await File.ReadAllTextAsync(marker)).Trim() == version) return;
        await Endpoints.TankFlowBackupEndpoints.RecoverInterruptedRestoreAsync(builder.Environment, builder.Configuration);
        var database = Endpoints.TankFlowBackupEndpoints.DatabasePath(builder.Environment, builder.Configuration);
        if (!File.Exists(database)) return;

        var folder = Endpoints.TankFlowBackupEndpoints.BackupFolder(builder.Environment, builder.Configuration);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"TankFlow_pre_update_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid():N}.zip");
        await Endpoints.TankFlowBackupEndpoints.CreateBackupArchiveAsync(database,
            Services.TankFlowStorage.UploadsPath(builder.Environment, builder.Configuration), path);
        if (!Services.DailyBackupService.HasReadableDatabase(path))
            throw new IOException("Não foi possível validar o backup antes da atualização.");
    }

    public static async Task RecordInstalledVersionAsync(string dataDirectory, string version)
    {
        var marker = Path.Combine(dataDirectory, "installed-version.txt");
        if (File.Exists(marker) && (await File.ReadAllTextAsync(marker)).Trim() == version) return;
        var temporary = marker + ".tmp";
        await File.WriteAllTextAsync(temporary, version);
        File.Move(temporary, marker, overwrite: true);
    }

    public static WebApplicationBuilder CreateBuilder(string dataDirectory, string webRoot, int port)
    {
        var root = Path.GetFullPath(dataDirectory);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = typeof(TankFlowHost).Assembly.GetName().Name,
            ContentRootPath = root,
            WebRootPath = Path.GetFullPath(webRoot),
            EnvironmentName = Environments.Production
        });
        // The desktop host owns a local database and a loopback-only listener.
        var settings = new Dictionary<string, string?>()
        {
            ["Database:Provider"] = "Sqlite",
            ["Database:Sqlite"] = new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "tankflow.db") }.ToString(),
            ["Storage:UploadsPath"] = Path.Combine(root, "uploads"),
            ["Backup:Folder"] = Path.Combine(root, "backups"),
            ["AllowedHosts"] = "127.0.0.1"
        };
        // A user or machine web-server configuration must not expose the local desktop database.
        builder.Configuration.AddInMemoryCollection(settings);
        builder.WebHost.PreferHostingUrls(false).ConfigureKestrel(options =>
        {
            options.Configure(new ConfigurationBuilder().Build());
            options.Listen(IPAddress.Loopback, port);
        });
        return builder;
    }
}
