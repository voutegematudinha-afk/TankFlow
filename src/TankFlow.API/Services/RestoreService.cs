using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TankFlow.API.Endpoints;

namespace TankFlow.API.Services;

/// <summary>Prepara a restauração e guarda uma referência durável ao backup anterior.</summary>
public static class RestoreService
{
    private const string JournalName = "TankFlow_restore_pending.txt";

    private sealed record Journal(string Snapshot, string DatabasePath, string UploadsPath);

    public static Task<string> RestoreAsync(string dbFile, IReadOnlyCollection<ZipArchiveEntry> entries,
        string dbPath, string uploadsPath, string backupFolder, RestoreGate gate) =>
        RestoreAsync(dbFile, entries, dbPath, uploadsPath, backupFolder, gate, null);

    // O checkpoint permite verificar a recuperação quando uma falha ocorre depois do banco ser trocado.
    internal static async Task<string> RestoreAsync(string dbFile, IReadOnlyCollection<ZipArchiveEntry> entries,
        string dbPath, string uploadsPath, string backupFolder, RestoreGate gate, Func<string, Task>? checkpoint)
    {
        var token = Guid.NewGuid().ToString("N");
        var stage = uploadsPath + ".stage-" + token;
        var old = uploadsPath + ".old-" + token;
        var pre = Path.Combine(backupFolder, $"TankFlow_pre_restore_{DateTime.UtcNow:yyyyMMddHHmmss}_{token}.zip");
        var journal = Path.Combine(backupFolder, JournalName);
        var marked = false;
        try
        {
            // Prepara todos os anexos antes de alterar banco ou diretório ativo.
            Directory.CreateDirectory(stage);
            if (Directory.Exists(uploadsPath)) CopyDirectory(uploadsPath, stage);
            await ExtractUploadsAsync(entries, stage);
            await TankFlowBackupEndpoints.CreateBackupArchiveAsync(dbPath, uploadsPath, pre);
            WriteJournal(journal, new Journal(Path.GetFileName(pre), Path.GetFullPath(dbPath), Path.GetFullPath(uploadsPath)));
            marked = true;

            await RestoreDatabaseAsync(dbFile, dbPath);
            await SqliteSchemaUpgrader.ApplyAsync(dbPath);
            if (checkpoint is not null) await checkpoint("database");
            if (Directory.Exists(uploadsPath)) Directory.Move(uploadsPath, old);
            Directory.Move(stage, uploadsPath);
            if (checkpoint is not null) await checkpoint("uploads");
            File.Delete(journal);
            marked = false;
            TryDeleteDirectory(old);
            return pre;
        }
        catch
        {
            if (marked)
            {
                try
                {
                    await RestoreSnapshotAsync(pre, dbPath, uploadsPath);
                    File.Delete(journal);
                    marked = false;
                }
                catch
                {
                    // Não aceitar mais requisições até a recuperação no reinício.
                    gate.MarkUnavailable();
                }
            }
            throw;
        }
        finally
        {
            TryDeleteDirectory(stage);
            if (!marked) TryDeleteDirectory(old);
        }
    }

    public static async Task RecoverAsync(string backupFolder, string dbPath, string uploadsPath)
    {
        var journal = Path.Combine(backupFolder, JournalName);
        if (!File.Exists(journal)) return;
        var record = JsonSerializer.Deserialize<Journal>(await File.ReadAllTextAsync(journal))
            ?? throw new InvalidDataException("Referência de recuperação de backup inválida.");
        var name = record.Snapshot;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) ||
            !string.Equals(record.DatabasePath, Path.GetFullPath(dbPath), comparison) ||
            !string.Equals(record.UploadsPath, Path.GetFullPath(uploadsPath), comparison) ||
            !name.StartsWith("TankFlow_pre_restore_", StringComparison.Ordinal) || !name.EndsWith(".zip", StringComparison.Ordinal))
            throw new InvalidDataException("Referência de recuperação de backup inválida.");
        await RestoreSnapshotAsync(Path.Combine(backupFolder, name), dbPath, uploadsPath);
        File.Delete(journal);
        var token = Path.GetFileNameWithoutExtension(name).Split('_').Last();
        if (Guid.TryParseExact(token, "N", out _))
        {
            TryDeleteDirectory(uploadsPath + ".old-" + token);
            TryDeleteDirectory(uploadsPath + ".stage-" + token);
        }
    }

    private static void WriteJournal(string journal, Journal value)
    {
        // Flush durável antes de começar a modificar o banco ou os anexos.
        var temporary = journal + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
                file.Write(bytes);
                file.Flush(true);
            }
            File.Move(temporary, journal, false);
        }
        finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
    }

    private static async Task RestoreSnapshotAsync(string archivePath, string dbPath, string uploadsPath)
    {
        var token = Guid.NewGuid().ToString("N");
        var tempDb = Path.Combine(Path.GetTempPath(), "tankflow-recovery-" + token + ".db");
        var stage = uploadsPath + ".recovery-" + token;
        var old = uploadsPath + ".interrupted-" + token;
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var db = archive.GetEntry("database/tankflow.db") ?? throw new InvalidDataException("Backup anterior não contém banco.");
            db.ExtractToFile(tempDb);
            Directory.CreateDirectory(stage);
            var entries = archive.Entries.Where(e => e.FullName.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(e.Name)).ToArray();
            await ExtractUploadsAsync(entries, stage);
            await RestoreDatabaseAsync(tempDb, dbPath);
            if (Directory.Exists(uploadsPath)) Directory.Move(uploadsPath, old);
            Directory.Move(stage, uploadsPath);
            TryDeleteDirectory(old);
        }
        finally
        {
            TryDeleteDirectory(stage);
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    private static async Task RestoreDatabaseAsync(string sourcePath, string targetPath)
    {
        SqliteConnection.ClearAllPools();
        var sourceBuilder = new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        var targetBuilder = new SqliteConnectionStringBuilder { DataSource = targetPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false };
        await using var source = new SqliteConnection(sourceBuilder.ToString());
        await using var target = new SqliteConnection(targetBuilder.ToString());
        await source.OpenAsync();
        await target.OpenAsync();
        source.BackupDatabase(target);
    }

    private static async Task ExtractUploadsAsync(IEnumerable<ZipArchiveEntry> entries, string targetRoot)
    {
        var root = Path.GetFullPath(targetRoot) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var entry in entries)
        {
            var relative = entry.FullName["uploads/".Length..].Replace('\\', '/');
            if (Path.IsPathRooted(relative) || relative.Split('/').Any(part => part is ".." or "."))
                throw new InvalidDataException("Caminho de anexo inválido.");
            var destination = Path.GetFullPath(Path.Combine(targetRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(root, comparison)) throw new InvalidDataException("Caminho de anexo fora da pasta.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using var input = entry.Open();
            await using var output = File.Create(destination);
            await input.CopyToAsync(output);
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)), true);
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }
}
