using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TankFlow.Infrastructure.Persistence;

namespace TankFlow.API.Endpoints;

internal static class ManagementMetrics
{
    private sealed class Totals
    {
        public decimal? Actual;
        public bool InvalidHours;
        public int Dated, Finished, Expected;
    }

    internal static void MapManagementMetrics(this WebApplication app)
    {
        app.MapGet("/api/dashboard/effort", async (DateOnly? asOf, TankFlowDbContext db, CancellationToken ct) =>
        {
            var day = asOf ?? DateOnly.FromDateTime(DateTime.Today);
            var routes = await db.ProductionOrders.AsNoTracking().Select(o => new {
                o.Id, Steps = o.Operations.Count, Hours = o.Operations.Sum(x => (double)x.StandardHours)
            }).ToListAsync(ct);
            var totals = new Dictionary<string, Totals>(StringComparer.OrdinalIgnoreCase);
            await db.Database.OpenConnectionAsync(ct);
            using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "SELECT RecordType,ParentId,Payload FROM TankFlowCustomRecords WHERE RecordType IN ('order-labor','order-process')";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var id = reader.GetString(1);
                if (!totals.TryGetValue(id, out var t)) totals[id] = t = new();
                using var payload = JsonDocument.Parse(reader.GetString(2));
                var e = payload.RootElement;
                if (reader.GetString(0) == "order-labor")
                {
                    if (decimal.TryParse(Field(e,"hours"),NumberStyles.Float,CultureInfo.InvariantCulture,out var h) && h > 0)
                        t.Actual = (t.Actual ?? 0) + h;
                    else t.InvalidHours = true;
                }
                else if (DateOnly.TryParseExact(Field(e,"plannedEnd"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var due))
                {
                    t.Dated++;
                    if (due <= day) t.Expected++;
                    if (Field(e,"status") == "Concluído") t.Finished++;
                }
            }
            return routes.Select(o =>
            {
                var t = totals.GetValueOrDefault(o.Id.ToString()) ?? new();
                return new { o.Id, planned = o.Steps == 0 ? (double?)null : o.Hours, actual = t.InvalidHours ? null : t.Actual, t.Dated, t.Expected, t.Finished };
            });
        });
    }

    private static string? Field(JsonElement e,string field)
    {
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
                if (p.Name.Equals(field,StringComparison.OrdinalIgnoreCase)) return p.Value.ToString();
        return null;
    }
}
