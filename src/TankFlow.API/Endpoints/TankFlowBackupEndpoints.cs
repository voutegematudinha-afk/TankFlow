using System.IO.Compression;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TankFlow.API.Services;

namespace TankFlow.API.Endpoints;


public static class TankFlowBackupEndpoints
{
    public static string BackupFolder(IWebHostEnvironment env, IConfiguration config)
    {
        var folder = config["Backup:Folder"] ?? "backups";
        return Path.IsPathRooted(folder) ? folder : Path.Combine(env.ContentRootPath, folder);
    }
    public static string DatabasePath(IWebHostEnvironment env, IConfiguration config)
    {
        var cs = config["Database:Sqlite"] ?? "Data Source=tankflow.db";
        var source = new SqliteConnectionStringBuilder(cs).DataSource;
        if (string.IsNullOrWhiteSpace(source) || source == ":memory:") return "";
        // O SQLite resolve caminhos relativos a partir do diretório de trabalho do processo.
        return Path.GetFullPath(source);
    }
    public static Task RecoverInterruptedRestoreAsync(IWebHostEnvironment env, IConfiguration config)
    {
        var uploads = TankFlowStorage.UploadsPath(env, config);
        return RestoreService.RecoverAsync(BackupFolder(env, config), DatabasePath(env, config), uploads);
    }
    private static bool IsAdmin(HttpContext context, ConcurrentDictionary<string, (string Username, string Role, DateTime ExpiresAt)> sessions, out string username)
    {
        username = "";
        var token = context.Request.Headers["X-TankFlow-Session"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(token) || !sessions.TryGetValue(token, out var session) || session.ExpiresAt <= DateTime.UtcNow) return false;
        username = session.Username;
        return string.Equals(session.Role, "Admin", StringComparison.OrdinalIgnoreCase) || string.Equals(session.Role, "Administrador", StringComparison.OrdinalIgnoreCase);
    }
    private static readonly SemaphoreSlim BackupGate = new(1, 1);
    private static async Task AddFileToZipAsync(ZipArchive zip, string file, string entryName, CancellationToken token = default)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var outputStream = entry.Open();
        await input.CopyToAsync(outputStream, 81920, token);
    }
    public static async Task CreateDatabaseSnapshotAsync(string dbPath, string destinationPath)
    {
        var sourceBuilder = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Shared };
        var destinationBuilder = new SqliteConnectionStringBuilder { DataSource = destinationPath, Mode = SqliteOpenMode.ReadWriteCreate };
        await using var source = new SqliteConnection(sourceBuilder.ToString());
        await using var destination = new SqliteConnection(destinationBuilder.ToString());
        await source.OpenAsync();
        await destination.OpenAsync();
        source.BackupDatabase(destination);
        await using var check = destination.CreateCommand();
        check.CommandText = "PRAGMA quick_check";
        if (!string.Equals((string?)await check.ExecuteScalarAsync(), "ok", StringComparison.OrdinalIgnoreCase))
            throw new IOException("O snapshot do banco não passou na verificação de integridade.");
    }

    public static async Task<int?> CreateBackupArchiveAsync(string dbPath, string uploads, string output)
    {
        await BackupGate.WaitAsync();
        var tempDb = Path.Combine(Path.GetTempPath(), $"tankflow-db-{Guid.NewGuid():N}.db");
        var partialOutput = output + ".partial";
        try
        {
            // SQLite Online Backup API snapshots a live database without raw file copying.
            await CreateDatabaseSnapshotAsync(dbPath, tempDb);
            if (File.Exists(partialOutput)) File.Delete(partialOutput);
            int? missingAttachments = null;
            using (var zipStream = new FileStream(partialOutput, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                var included = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                await AddFileToZipAsync(zip, tempDb, "database/tankflow.db");
                if (Directory.Exists(uploads))
                {
                    foreach (var file in Directory.GetFiles(uploads, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(uploads, file).Replace('\\', '/');
                        await AddFileToZipAsync(zip, file, "uploads/" + rel);
                        included.Add(rel);
                    }
                }
                // Compare the files actually archived with references in the SQLite snapshot.
                await using (var snapshot = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = tempDb, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
                {
                    await snapshot.OpenAsync();
                    await using var query = snapshot.CreateCommand();
                    query.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='TankFlowAttachments'";
                    if (Convert.ToInt32(await query.ExecuteScalarAsync()) != 0)
                    {
                        query.CommandText = "SELECT DISTINCT StoredName FROM TankFlowAttachments";
                        missingAttachments = 0;
                        await using var reader = await query.ExecuteReaderAsync();
                        while (await reader.ReadAsync())
                        {
                            var name = reader.IsDBNull(0) ? "" : reader.GetString(0);
                            if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
                                name != Path.GetFileName(name) || !included.Contains(name)) missingAttachments++;
                        }
                    }
                }
                var meta = zip.CreateEntry("backup-info.json");
                await using var metaStream = meta.Open();
                await JsonSerializer.SerializeAsync(metaStream, new { app = "TankFlow", createdAt = DateTime.UtcNow, includesUploads = Directory.Exists(uploads), missingAttachments });
            }
            File.Move(partialOutput, output, overwrite: true);
            return missingAttachments;
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
            try { if (File.Exists(partialOutput)) File.Delete(partialOutput); } catch { }
            BackupGate.Release();
        }
    }
    internal static int? MissingAttachmentsInBackup(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry("backup-info.json");
            if (entry is null) return null;
            using var document = JsonDocument.Parse(entry.Open());
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("missingAttachments", out var count) &&
                   count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var value) ? value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return null; }
    }
    public static async Task RecordAuditAsync(string dbPath, string username, string action, string detail, string role = "Admin")
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES($id,'audit-log','system',$payload,$at)";
        cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(new { id = Guid.NewGuid().ToString(), parentId = "system", action, detail, user = username, role, at = DateTime.UtcNow.ToString("O") }));
        cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync();
    }
    internal sealed record BackupSettings(string? DailyAt, string? MirrorFolder);

    public static void MapTankFlowBackupEndpoints(this WebApplication app, ConcurrentDictionary<string, (string Username, string Role, DateTime ExpiresAt)> sessions)
    {
        app.MapGet("/api/system/status", async (HttpContext ctx, TankFlow.Infrastructure.Persistence.TankFlowDbContext db,
            IWebHostEnvironment env, IConfiguration config, DailyBackupService daily) =>
        {
            var version = typeof(TankFlowHost).Assembly.GetName().Version?.ToString(3);
            ctx.Response.Headers.CacheControl = "no-store";
            if (!IsAdmin(ctx, sessions, out _)) return Results.Ok(new { version, api = true });
            var folder = BackupFolder(env, config);
            FileInfo? latest = Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "TankFlow_*.zip")
                    .Select(path => new FileInfo(path)).OrderByDescending(file => file.LastWriteTimeUtc)
                    .FirstOrDefault(file => DailyBackupService.HasReadableDatabase(file.FullName))
                : null;
            var marker = Path.Combine(env.ContentRootPath, "installed-version.txt");
            return Results.Ok(new
            {
                version, api = true, updatedAt = File.Exists(marker) ? File.GetLastWriteTimeUtc(marker) : (DateTime?)null,
                database = await db.Database.CanConnectAsync(ctx.RequestAborted),
                backupEnabled = config.GetValue("Backup:DailyEnabled", true) && db.Database.IsSqlite(),
                backupTime = config["Backup:DailyAt"], lastBackup = latest?.LastWriteTimeUtc,
                lastBackupMissingAttachments = latest is null ? null : MissingAttachmentsInBackup(latest.FullName),
                lastBackupFailure = daily.LastFailedAt
            });
        });
        app.MapGet("/api/admin/backup-settings", (HttpContext ctx, IConfiguration config) =>
        {
            if (!IsAdmin(ctx, sessions, out _)) return Results.StatusCode(403);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { dailyAt = config["Backup:DailyAt"] ?? "", mirrorFolder = config["Backup:MirrorFolder"] ?? "" });
        });
        app.MapPut("/api/admin/backup-settings", async (HttpContext ctx, BackupSettings settings, IConfiguration config, IWebHostEnvironment env) =>
        {
            if (!IsAdmin(ctx, sessions, out _)) return Results.StatusCode(403);
            var time = settings.DailyAt?.Trim() ?? "";
            var folder = settings.MirrorFolder?.Trim() ?? "";
            if (time.Length > 0 && !TimeOnly.TryParseExact(time, "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out _))
                return Results.BadRequest(new { message = "Informe o horário no formato HH:mm." });
            if (folder.Length > 1000 || (folder.Length > 0 && (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))))
                return Results.BadRequest(new { message = "Informe o caminho completo de uma pasta existente no computador do servidor." });
            var path = Path.Combine(env.ContentRootPath, "appsettings.json");
            if (!File.Exists(path))
                return Results.Conflict(new { message = "Arquivo de configuração não encontrado. Peça suporte ao administrador do servidor." });
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var root = JsonNode.Parse(await File.ReadAllTextAsync(path, ctx.RequestAborted)) as JsonObject
                    ?? throw new JsonException("Configuração inválida.");
                var backup = root["Backup"] as JsonObject ?? new JsonObject();
                backup["DailyAt"] = time;
                backup["MirrorFolder"] = folder;
                root["Backup"] = backup;
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await JsonSerializer.SerializeAsync(stream, root, new JsonSerializerOptions { WriteIndented = true }, ctx.RequestAborted);
                    stream.Flush(true);
                }
                File.Move(temporary, path, true);
                if (config is IConfigurationRoot configRoot) configRoot.Reload();
                return Results.Ok(new { dailyAt = config["Backup:DailyAt"] ?? "", mirrorFolder = config["Backup:MirrorFolder"] ?? "" });
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        });

        app.MapGet("/api/backup/download/{name}", (string name, HttpContext ctx, IWebHostEnvironment env, IConfiguration config) =>
        {
            if (!IsAdmin(ctx, sessions, out _)) return (IResult)Results.Json(new { message = "Acesso restrito ao Admin." }, statusCode: 403);
            if (name.Contains("..") || name.Contains("/") || name.Contains("\\") || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return (IResult)Results.BadRequest("Nome de arquivo inválido.");
            var path = Path.Combine(BackupFolder(env, config), name);
            if (!File.Exists(path) || !(name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))) return (IResult)Results.NotFound();
            return (IResult)Results.File(path, "application/octet-stream", name);
        });
        app.MapGet("/api/backup/list", (HttpContext ctx, IWebHostEnvironment env, IConfiguration config) =>
        {
            if (!IsAdmin(ctx, sessions, out _)) return (IResult)Results.Json(new { message = "Acesso restrito ao Admin." }, statusCode: 403);
            var dir = BackupFolder(env, config);
            if (!Directory.Exists(dir)) return (IResult)Results.Ok(Array.Empty<object>());
            var items = Directory.GetFiles(dir).Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc).Select(f => new { name = Path.GetFileName(f), size = new FileInfo(f).Length, createdAt = File.GetLastWriteTimeUtc(f) }).ToList();
            return (IResult)Results.Ok(items);
        });
        app.MapPost("/api/backup/create", async (HttpContext ctx, IWebHostEnvironment env, IConfiguration config) =>
        {
            if (!IsAdmin(ctx, sessions, out var backupUser)) return (IResult)Results.Json(new { message = "Acesso restrito ao Admin." }, statusCode: 403);
            if (!string.Equals(config["Database:Provider"] ?? "Sqlite", "Sqlite", StringComparison.OrdinalIgnoreCase)) return (IResult)Results.BadRequest("Backup nesta versão suporta SQLite.");
            var db = DatabasePath(env, config); if (string.IsNullOrEmpty(db) || !File.Exists(db)) return (IResult)Results.NotFound("Banco de dados não encontrado.");
            var dir = BackupFolder(env, config); Directory.CreateDirectory(dir);
            var name = $"TankFlow_backup_{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid():N}.zip"; var path = Path.Combine(dir, name);
            var uploads = TankFlowStorage.UploadsPath(env, config);
            var missing = await CreateBackupArchiveAsync(db, uploads, path);
            ctx.Response.Headers["X-TankFlow-Missing-Attachments"] = missing?.ToString() ?? "unknown";
            try { await RecordAuditAsync(db, backupUser, "backup_created", (missing == 0 ? "Backup completo criado: " : "Backup criado com anexos ausentes ou não verificados: ") + name); }
            catch { /* Backup válido não deve ser reportado como falha por indisponibilidade de auditoria. */ }
            var retention = Math.Clamp(config.GetValue("Backup:Retention", 30), 1, 1000);
            foreach (var old in Directory.GetFiles(dir, "TankFlow_backup_*.zip").OrderByDescending(File.GetLastWriteTimeUtc).Skip(retention)) { try { File.Delete(old); } catch { } }
            return (IResult)Results.File(path, "application/zip", name);
        }).DisableAntiforgery();
        app.MapPost("/api/backup/restore", async (HttpContext ctx, IFormFile backup, IWebHostEnvironment env, IConfiguration config, RestoreGate restoreGate) =>
        {
            if (!IsAdmin(ctx, sessions, out var user)) return (IResult)Results.Json(new { message = "Acesso restrito ao Admin." }, statusCode: 403);
            if (backup is null || backup.Length == 0 || backup.Length > 500 * 1024 * 1024) return (IResult)Results.BadRequest("Arquivo vazio ou acima de 500 MB.");
            if (!string.Equals(config["Database:Provider"] ?? "Sqlite", "Sqlite", StringComparison.OrdinalIgnoreCase)) return (IResult)Results.BadRequest("Restauração nesta versão suporta SQLite.");
            var dbPath = DatabasePath(env, config); if (string.IsNullOrWhiteSpace(dbPath)) return (IResult)Results.BadRequest("Caminho do banco inválido.");
            var dir = BackupFolder(env, config); Directory.CreateDirectory(dir);
            var uploadsPath = TankFlowStorage.UploadsPath(env, config);
            var temp = Path.Combine(Path.GetTempPath(), "tankflow-restore-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
            ZipArchive? archive = null;
            try
            {
                var input = Path.Combine(temp, Path.GetFileName(backup.FileName));
                await using (var fs = File.Create(input)) await backup.CopyToAsync(fs);
                string dbFile = input;
                var uploadEntries = new List<ZipArchiveEntry>();
                if (Path.GetExtension(input).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    archive = new ZipArchive(File.OpenRead(input), ZipArchiveMode.Read);
                    var entry = archive.GetEntry("database/tankflow.db") ?? archive.GetEntry("tankflow.db") ?? archive.GetEntry("database.db");
                    if (entry is null) { archive.Dispose(); return (IResult)Results.BadRequest("ZIP não contém arquivo de banco reconhecido."); }
                    uploadEntries = archive.Entries.Where(e => e.FullName.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(e.Name)).ToList();
                    long expandedSize = entry.Length;
                    if (expandedSize > 1024L * 1024L * 1024L) return (IResult)Results.BadRequest("ZIP excede 1 GB descompactado.");
                    foreach (var e in uploadEntries)
                    {
                        var relative = e.FullName.Substring("uploads/".Length).Replace('\\', '/');
                        if (Path.IsPathRooted(relative) || relative.Split('/').Any(x => x == "..") || e.Length > 1024L * 1024L * 1024L - expandedSize) { archive.Dispose(); return (IResult)Results.BadRequest("ZIP contém caminho inválido ou excede 1 GB descompactado."); }
                        expandedSize += e.Length;
                    }
                    dbFile = Path.Combine(temp, "restore.db"); entry.ExtractToFile(dbFile, true);
                }
                var sig = new byte[16];
                await using (var check = File.OpenRead(dbFile)) { if (check.Length < 16) { archive?.Dispose(); return (IResult)Results.BadRequest("Arquivo de banco inválido."); } await check.ReadExactlyAsync(sig); }
                if (Encoding.ASCII.GetString(sig) != "SQLite format 3\0") { archive?.Dispose(); return (IResult)Results.BadRequest("O arquivo enviado não é um banco SQLite."); }
                await using (var validationDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbFile, Mode = SqliteOpenMode.ReadOnly }.ToString()))
                {
                    await validationDb.OpenAsync(); await using var integrity = validationDb.CreateCommand(); integrity.CommandText = "PRAGMA integrity_check";
                    var integrityResult = (string?)await integrity.ExecuteScalarAsync();
                    if (!string.Equals(integrityResult, "ok", StringComparison.OrdinalIgnoreCase)) { archive?.Dispose(); return (IResult)Results.BadRequest("Backup rejeitado: banco com falha de integridade."); }
                    await using var schema = validationDb.CreateCommand(); schema.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('ProductionOrders','TankFlowCustomRecords')";
                    var tableCount = Convert.ToInt32(await schema.ExecuteScalarAsync());
                    if (tableCount != 2) { archive?.Dispose(); return (IResult)Results.BadRequest("Backup rejeitado: estrutura não reconhecida do TankFlow."); }
                }
                var pre = await RestoreService.RestoreAsync(dbFile, uploadEntries, dbPath, uploadsPath, dir, restoreGate);
                archive?.Dispose();
                try { await RecordAuditAsync(dbPath, user, "backup_restored", "Restauração concluída a partir de " + Path.GetFileName(backup.FileName) + "; backup pré-restauração: " + Path.GetFileName(pre)); }
                catch { /* A restauração já concluída não deve ser relatada como falha de auditoria. */ }
                return (IResult)Results.Ok(new { message = "Banco restaurado. Backup anterior criado automaticamente.", restoredBy = user, preRestoreBackup = Path.GetFileName(pre) });
            }
            catch (Exception ex)
            {
                app.Logger.LogError("Falha ao restaurar backup ({ErrorType}). Referência {TraceId}", ex.GetType().Name, ctx.TraceIdentifier);
                TankFlowHost.WriteCriticalError(env.ContentRootPath, "backup-restauracao", ctx.TraceIdentifier, ex);
                return (IResult)Results.Problem(title: "Falha ao restaurar o backup.",
                    extensions: new Dictionary<string, object?> { ["reference"] = ctx.TraceIdentifier });
            }
            finally { try { archive?.Dispose(); } catch { } try { Directory.Delete(temp, true); } catch { } }
        }).DisableAntiforgery();
    }
}
