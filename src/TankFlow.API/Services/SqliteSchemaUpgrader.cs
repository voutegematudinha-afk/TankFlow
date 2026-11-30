using Microsoft.Data.Sqlite;

namespace TankFlow.API.Services;

/// <summary>
/// Mantém histórico de atualizações explícitas para bancos SQLite existentes.
/// A versão zero é apenas o início do histórico, não uma afirmação sobre colunas legadas.
/// </summary>
internal static class SqliteSchemaUpgrader
{
    internal sealed record Migration(int Version, string Sql);
    private static readonly Migration[] Migrations = [];

    public static Task ApplyAsync(string databasePath) => ApplyAsync(databasePath, Migrations);

    internal static async Task ApplyAsync(string databasePath, IReadOnlyList<Migration> migrations)
    {
        if (migrations.Any(m => m.Version <= 0) || migrations.Select(m => m.Version).Distinct().Count() != migrations.Count)
            throw new InvalidOperationException("Versões de atualização do banco inválidas.");
        var ordered = migrations.OrderBy(m => m.Version).ToArray();
        var settings = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWrite, Pooling = false };
        await using var connection = new SqliteConnection(settings.ToString());
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        async Task Execute(string sql)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        await Execute("CREATE TABLE IF NOT EXISTS TankFlowSchemaHistory (Version INTEGER PRIMARY KEY, AppliedAt TEXT NOT NULL)");
        await Execute("INSERT OR IGNORE INTO TankFlowSchemaHistory(Version, AppliedAt) VALUES (0, CURRENT_TIMESTAMP)");
        var applied = new HashSet<int>();
        await using (var query = connection.CreateCommand())
        {
            query.Transaction = (SqliteTransaction)transaction;
            query.CommandText = "SELECT Version FROM TankFlowSchemaHistory";
            await using var reader = await query.ExecuteReaderAsync();
            while (await reader.ReadAsync()) applied.Add(reader.GetInt32(0));
        }
        if (applied.Any(version => version != 0 && ordered.All(m => m.Version != version)))
            throw new InvalidOperationException("O banco possui uma versão de esquema desconhecida por esta versão do TankFlow.");
        var missingEarlierVersion = false;
        foreach (var migration in ordered)
        {
            if (!applied.Contains(migration.Version)) missingEarlierVersion = true;
            else if (missingEarlierVersion) throw new InvalidOperationException("O histórico de esquema está fora de ordem.");
        }
        foreach (var migration in ordered.Where(m => !applied.Contains(m.Version)))
        {
            await Execute(migration.Sql);
            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = "INSERT INTO TankFlowSchemaHistory(Version, AppliedAt) VALUES ($version, CURRENT_TIMESTAMP)";
            insert.Parameters.AddWithValue("$version", migration.Version);
            await insert.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
    }
}
