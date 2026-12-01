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
    private DateTimeOffset? _lastFailedAt;
    private readonly object _statusLock = new();
    internal DateTimeOffset? LastFailedAt { get { lock (_statusLock) return _lastFailedAt; } }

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
                var backup = await CreateDailyIfNeededAsync(stoppingToken);
                if (backup is not null)
                {
                    await MirrorAsync(backup, stoppingToken);
                    if (TankFlowBackupEndpoints.MissingAttachmentsInBackup(backup) is > 0)
                        throw new IOException("Backup criado com anexos cadastrados ausentes.");
                }
                lock (_statusLock) _lastFailedAt = null;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                lock (_statusLock) _lastFailedAt = DateTimeOffset.UtcNow;
                _logger.LogError("Falha no backup automático diário do TankFlow ({ErrorType}).", ex.GetType().Name);
                TankFlowHost.WriteCriticalError(_env.ContentRootPath, "backup-automatico", null, ex);
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal static bool HasReadableDatabase(string path)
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

    private async Task<string?> CreateDailyIfNeededAsync(CancellationToken token)
    {
        if (TimeOnly.TryParseExact(_config["Backup:DailyAt"], "HH:mm", out var scheduled)
            && TimeOnly.FromDateTime(DateTime.Now) < scheduled)
            return null;

        using var lease = await _restoreGate.EnterWriteAsync(token);
        if (_restoreGate.Unavailable) return null;
        if (!_config.GetValue("Backup:DailyEnabled", true))
            return null;

        if (!string.Equals(
                _config["Database:Provider"] ?? "Sqlite",
                "Sqlite",
                StringComparison.OrdinalIgnoreCase))
            return null;

        var dbPath = TankFlowBackupEndpoints.DatabasePath(_env, _config);

        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
            return null;

        var folder = TankFlowBackupEndpoints.BackupFolder(_env, _config);
        Directory.CreateDirectory(folder);

        var name = $"TankFlow_daily_{DateTime.Now:yyyyMMdd}.zip";
        var destination = Path.Combine(folder, name);

        // Verifica se o backup do dia já existe e é válido.
        if (File.Exists(destination))
        {
            if (HasReadableDatabase(destination))
            {
                if (TankFlowBackupEndpoints.MissingAttachmentsInBackup(destination) is not > 0) return destination;
                // Keep the previous copy until a replacement has been written successfully.
            }
            else try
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

        var uploads = TankFlowStorage.UploadsPath(_env, _config);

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

        if (!HasReadableDatabase(destination))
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

        _logger.LogInformation("Backup diário do TankFlow criado: {FileName}", name);
        return destination;
    }

    private async Task MirrorAsync(string source, CancellationToken token)
    {
        var configured = _config["Backup:MirrorFolder"];
        if (string.IsNullOrWhiteSpace(configured)) return;
        if (!Path.IsPathFullyQualified(configured))
            throw new IOException("A pasta da cópia externa do backup precisa de um caminho absoluto.");
        var mirror = Path.GetFullPath(configured);
        var target = Path.Combine(mirror, Path.GetFileName(source));
        if (string.Equals(Path.GetFullPath(source), target, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return;

        Directory.CreateDirectory(mirror);
        if (File.Exists(target) && new FileInfo(target).Length == new FileInfo(source).Length
            && File.GetLastWriteTimeUtc(target) == File.GetLastWriteTimeUtc(source) && HasReadableDatabase(target)) return;
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            await using (var input = File.OpenRead(source))
            await using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write))
                await input.CopyToAsync(output, token);
            File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(source));
            File.Move(temporary, target, overwrite:true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
