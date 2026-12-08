using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TankFlow.Infrastructure.Persistence;

namespace TankFlow.API.Endpoints;

internal static class PendingEndpoints
{
    internal sealed record Change(int Revision, string Status, string? Owner, DateOnly? Due, string? Note, string? Evidence);
    private sealed record Entry(string Key, string Reference, int Revision, string Status, string Owner, DateOnly? Due,
        string Note, string Evidence, string Actor, DateTime At, DateTime Identified, int Reopenings);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Kinds = ["order", "doc", "machine-maintenance", "calibration-equipment", "equipment-calibration"];

    public static void MapPendingEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/pending");
        group.MapGet("/tracking", async (TankFlowDbContext db, CancellationToken ct) =>
        {
            var rows = await db.Database.SqlQuery<string>($"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE RecordType='pending-tracking'").ToListAsync(ct);
            return rows.Select(r => JsonSerializer.Deserialize<Entry>(r, Json));
        });
        group.MapGet("/{kind}/{id}/history", async (string kind, string id, int? before, TankFlowDbContext db, CancellationToken ct) =>
        {
            var key = kind + ":" + id;
            var rows = await db.Database.SqlQuery<string>($"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE RecordType='pending-event' AND ParentId={key} AND CAST(json_extract(Payload,'$.revision') AS INTEGER)<{before ?? int.MaxValue} ORDER BY CAST(json_extract(Payload,'$.revision') AS INTEGER) DESC LIMIT 50").ToListAsync(ct);
            return rows.Select(r => JsonSerializer.Deserialize<Entry>(r, Json));
        });
        group.MapPost("/{kind}/{id}", Save);
    }

    private static async Task<IResult> Save(string kind, string id, Change change, TankFlowDbContext db, HttpContext context, CancellationToken ct)
    {
        if (!Kinds.Contains(kind) || id.Length is 0 or >100 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return Results.BadRequest(new { message = "Identificação inválida." });
        if (change.Revision < 0 || change.Status is not ("open" or "working" or "resolved") ||
            change.Owner?.Length > 100 || change.Note?.Length > 1500 || change.Evidence?.Length > 500 ||
            (change.Status == "resolved" && string.IsNullOrWhiteSpace(change.Note)))
            return Results.BadRequest(new { message = "Confira os campos. Para resolver, descreva a solução." });

        var key = kind + ":" + id;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var previousJson = await db.Database.SqlQuery<string>($"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE RecordType='pending-tracking' AND ParentId={key}").SingleOrDefaultAsync(ct);
        var previous = previousJson == null ? null : JsonSerializer.Deserialize<Entry>(previousJson, Json);
        if ((previous?.Revision ?? 0) != change.Revision)
            return Results.Conflict(new { message = "A pendência mudou. Atualize a Central antes de salvar." });

        string? reference = previous?.Reference;
        if (reference == null)
        {
            if (kind is "order" or "doc")
            {
                if (!Guid.TryParseExact(id, "D", out var guid) || guid.ToString() != id) return Results.BadRequest();
                reference = await db.ProductionOrders.Where(o => o.Id == guid).Select(o => o.OrderNumber).SingleOrDefaultAsync(ct);
            }
            else
            {
                var asset = await db.Database.SqlQuery<string>($"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE RecordType={kind} AND Id={id}").SingleOrDefaultAsync(ct);
                if (asset != null)
                {
                    using var doc = JsonDocument.Parse(asset);
                    reference = doc.RootElement.TryGetProperty("tag", out var tag) && tag.ValueKind == JsonValueKind.String ? tag.GetString() ?? id : id;
                }
            }
            if (reference == null) return Results.NotFound(new { message = "Registro de origem não encontrado." });
        }

        var now = DateTime.UtcNow;
        var entry = new Entry(key, reference, change.Revision + 1, change.Status, change.Owner?.Trim() ?? "", change.Due,
            change.Note?.Trim() ?? "", change.Evidence?.Trim() ?? "", (string)context.Items["TankFlowSessionUsername"]!,
            now, previous?.Identified ?? now, (previous?.Reopenings ?? 0) + (previous?.Status == "resolved" && change.Status != "resolved" ? 1 : 0));
        var payload = JsonSerializer.Serialize(entry, Json);
        var stamp = now.ToString("O");
        if (previous == null)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES({Guid.NewGuid().ToString()},'pending-tracking',{key},{payload},{stamp})", ct);
        else
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE TankFlowCustomRecords SET Payload={payload},UpdatedAt={stamp} WHERE RecordType='pending-tracking' AND ParentId={key}", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES({Guid.NewGuid().ToString()},'pending-event',{key},{payload},{stamp})", ct);
        await tx.CommitAsync(ct);
        return Results.Ok(entry);
    }
}
