using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TankFlow.API.Endpoints;

namespace TankFlow.API.Services;

public sealed class DailyBackupService : BackgroundService
{
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _config;
    private readonly ILogger<DailyBackupService> _logger;
    private readonly RestoreGate _restoreGate;

    public DailyBackupService(
        IWebHostEnvironment env,
        IConfiguration config,
        ILogger<DailyBackupService> logger,
        RestoreGate restoreGate)
    {
        _env = env;
        _config = config;
        _logger = logger;
        _restoreGate = restoreGate;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CreateDailyIfNeededAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha no backup automático diário do TankFlow.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static bool IsValidDailyBackup(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length < 32)
                return false;

            using var fileStream = File.OpenRead(path);
            using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read);

            var entry = archive.GetEntry("database/tankflow.db");

            if (entry is null || entry.Length < 16)
                return false;

            using var stream = entry.Open();

            var signature = new byte[16];
            var read = stream.Read(signature, 0, signature.Length);

            return read == 16 &&
                   Encoding.ASCII.GetString(signature) == "SQLite format 3\0";
        }
        catch
        {
            return false;
        }
    }

    private async Task CreateDailyIfNeededAsync(CancellationToken token)
    {
        using var lease = await _restoreGate.EnterWriteAsync(token);
        if (_restoreGate.Unavailable) return;
        if (!_config.GetValue("Backup:DailyEnabled", true))
            return;

        if (!string.Equals(
                _config["Database:Provider"] ?? "Sqlite",
                "Sqlite",
                StringComparison.OrdinalIgnoreCase))
            return;

        var dbPath = TankFlowBackupEndpoints.DatabasePath(_env, _config);

        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
            return;

        var folder = TankFlowBackupEndpoints.BackupFolder(_env, _config);
        Directory.CreateDirectory(folder);

        var name = $"TankFlow_daily_{DateTime.Now:yyyyMMdd}.zip";
        var destination = Path.Combine(folder, name);

        // Verifica se o backup do dia já existe e é válido.
        if (File.Exists(destination))
        {
            if (IsValidDailyBackup(destination))
                return;

            try
            {
                File.Delete(destination);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Backup diário inválido não pôde ser removido; será tentada a recriação.");
            }
        }

        var uploads = Path.Combine(
            _env.WebRootPath ??
            Path.Combine(_env.ContentRootPath, "wwwroot"),
            "uploads");

        token.ThrowIfCancellationRequested();

        Exception? lastError = null;

        // Tenta criar o backup até três vezes.
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            token.ThrowIfCancellationRequested();

            try
            {
                await TankFlowBackupEndpoints.CreateBackupArchiveAsync(
                    dbPath,
                    uploads,
                    destination);

                lastError = null;
                break;
            }
            catch (Exception ex) when (attempt < 3)
            {
                lastError = ex;

                _logger.LogWarning(
                    ex,
                    "Backup diário falhou na tentativa {Attempt}/3; aguardando nova tentativa.",
                    attempt);

                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), token);
            }
        }

        if (lastError is not null)
            throw lastError;

        if (!IsValidDailyBackup(destination))
        {
            throw new IOException(
                "Backup diário criado, mas inválido: ZIP sem banco SQLite íntegro.");
        }

        // Registra a criação do backup na auditoria.
        try
        {
            await TankFlowBackupEndpoints.RecordAuditAsync(
                dbPath,
                "system",
                "daily_backup_created",
                "Backup automático diário criado: " + name,
                "Sistema");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Backup diário foi criado, mas o registro de auditoria falhou.");
        }

        // Mantém somente a quantidade de backups definida na configuração.
        var retention = Math.Clamp(
            _config.GetValue("Backup:Retention", 30),
            1,
            1000);

        var oldBackups = Directory
            .GetFiles(folder, "TankFlow_daily_*.zip")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Skip(retention);

        foreach (var old in oldBackups)
        {
            try
            {
                File.Delete(old);
            }
            catch
            {
                // Ignora falhas ao excluir backups antigos.
            }
        }

        _logger.LogInformation(
            "Backup diário do TankFlow criado: {FileName}",
            name);
    }
}
