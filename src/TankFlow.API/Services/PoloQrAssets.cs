using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TankFlow.Infrastructure.Persistence;

namespace TankFlow.API.Services;

internal static class PoloQrAssets
{
    internal sealed record Item(Guid Id, string StoredId, string Tag, string Description, string? LastDate, string? ValidityDate);
    internal static string? Title(string? type) => type switch
    {
        "machine-maintenance" => "Manutenção de máquinas",
        "calibration-equipment" => "Calibração de solda",
        "equipment-calibration" => "Calibração de equipamentos",
        _ => null
    };

    internal static async Task<List<Item>> ReadAsync(TankFlowDbContext db, string type, string query,
        IReadOnlyList<Guid>? ids, int limit, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                WITH assets AS (
                    SELECT Id, CASE WHEN json_valid(Payload) THEN Payload ELSE '{}' END AS data
                    FROM TankFlowCustomRecords WHERE RecordType = $type
                ), archived AS (
                    SELECT CASE WHEN json_valid(Payload) THEN Payload ELSE '{}' END AS data, ParentId
                    FROM TankFlowCustomRecords WHERE RecordType = 'equipment-archive'
                )
                SELECT a.Id, trim(a.data ->> 'tag'), a.data ->> 'categoryName',
                    coalesce(a.data ->> 'calibrationDate', a.data ->> 'maintenanceDate'), a.data ->> 'validityDate'
                FROM assets a
                WHERE json_type(a.data,'$.tag') = 'text' AND trim(a.data ->> 'tag') <> ''
                  AND length(a.Id) = 36 AND ($ids IS NULL OR a.Id COLLATE NOCASE IN (SELECT value FROM json_each($ids)))
                  AND ($query = '' OR instr(lower(a.data ->> 'tag'), lower($query)) > 0
                       OR instr(lower(a.data ->> 'categoryName'), lower($query)) > 0)
                  AND NOT EXISTS (
                      SELECT 1 FROM archived x WHERE x.data ->> 'originalType' = $type
                      AND coalesce(nullif(x.data ->> 'originalId',''), x.ParentId) = a.Id COLLATE NOCASE
                  )
                ORDER BY trim(a.data ->> 'tag') COLLATE NOCASE, a.Id
                LIMIT $limit
                """;
            Bind(cmd, "$type", type);
            Bind(cmd, "$query", query);
            Bind(cmd, "$ids", ids is null ? DBNull.Value : JsonSerializer.Serialize(ids));
            Bind(cmd, "$limit", limit);
            var rows = new List<Item>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (Guid.TryParseExact(reader.GetString(0), "D", out var id) && id != Guid.Empty)
                    rows.Add(new Item(id, reader.GetString(0), reader.GetString(1), String(2) ?? "", String(3), String(4)));
            }
            return rows;

            string? String(int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private static void Bind(DbCommand cmd, string name, object value)
    {
        var parameter = cmd.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        cmd.Parameters.Add(parameter);
    }
}
