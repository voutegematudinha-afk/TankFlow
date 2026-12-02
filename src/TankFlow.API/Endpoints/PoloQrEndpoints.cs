using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common.Interfaces;
using TankFlow.API.Services;
using TankFlow.Infrastructure.Persistence;

namespace TankFlow.API.Endpoints;

internal static class PoloQrEndpoints
{
    private const int BatchLimit = 20;
    private sealed record OrderLabel(Guid Id, string OrderNumber, string ProductDescription);

    internal static void MapPoloQrEndpoints(this WebApplication app)
    {
        var qr = app.MapGroup("/api/polo-qr");
        qr.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        qr.MapGet("/orders", async (string? q, IApplicationDbContext db, IConfiguration config, CancellationToken ct) =>
        {
            q = q?.Trim() ?? "";
            if (q.Length > 100) return Results.BadRequest(new { message = "A busca aceita até 100 caracteres." });

            var orders = db.ProductionOrders.AsNoTracking();
            if (q.Length != 0)
            {
                var pattern = "%" + q.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_").Replace("[", "![") + "%";
                orders = orders.Where(o => EF.Functions.Like(o.OrderNumber, pattern, "!") ||
                                           EF.Functions.Like(o.ProductDescription, pattern, "!"));
            }

            var rows = await orders.OrderBy(o => o.OrderNumber).ThenBy(o => o.Id).Take(BatchLimit + 1)
                .Select(o => new { o.Id, o.OrderNumber, o.ProductDescription, Status = o.Status.ToString() }).ToListAsync(ct);
            return Results.Ok(new { orders = rows.Take(BatchLimit), more = rows.Count > BatchLimit,
                configured = PoloQrLabels.BaseUri(config) is not null });
        });

        qr.MapGet("/assets/{type}", async (string type, string? q, TankFlowDbContext db, IConfiguration config, CancellationToken ct) =>
        {
            if (PoloQrAssets.Title(type) is null) return Results.NotFound();
            if (!db.Database.IsSqlite()) return AssetProviderUnavailable();
            q = q?.Trim() ?? "";
            if (q.Length > 100) return Results.BadRequest(new { message = "A busca aceita até 100 caracteres." });
            var rows = await PoloQrAssets.ReadAsync(db, type, q, null, BatchLimit + 1, ct);
            return Results.Ok(new { assets = rows.Take(BatchLimit), more = rows.Count > BatchLimit,
                configured = PoloQrLabels.BaseUri(config) is not null });
        });

        qr.MapGet("/assets/{type}/{id:guid}", async (string type, Guid id, TankFlowDbContext db, CancellationToken ct) =>
        {
            var title = PoloQrAssets.Title(type);
            if (title is null || id == Guid.Empty) return Results.NotFound();
            if (!db.Database.IsSqlite()) return AssetProviderUnavailable();
            var rows = await PoloQrAssets.ReadAsync(db, type, "", [id], 2, ct);
            return rows.Count == 1 ? Results.Ok(new { asset = rows[0], title }) : Results.NotFound();
        });

        qr.MapGet("/labels", async (string? ids, string? format, string? type, TankFlowDbContext db, IConfiguration config,
            HttpContext context, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            type ??= "op";
            var title = type == "op" ? "Ordem de Produção" : PoloQrAssets.Title(type);
            if (title is null) return Results.NotFound();
            if (type != "op" && !db.Database.IsSqlite()) return AssetProviderUnavailable();

            // A missing record invalidates the whole batch.
            if (string.IsNullOrEmpty(ids) || ids.Length > BatchLimit * 37 || format is not (null or "preview" or "pdf"))
                return InvalidSelection();
            var parts = ids.Split(',');
            if (parts.Length > BatchLimit) return InvalidSelection();
            var selection = new List<Guid>(parts.Length);
            foreach (var part in parts)
            {
                if (!Guid.TryParseExact(part, "D", out var id) || id == Guid.Empty) return InvalidSelection();
                if (!selection.Contains(id)) selection.Add(id);
            }

            var root = PoloQrLabels.BaseUri(config);
            if (root is null && format != "preview")
                return Results.Json(new { message = "Configure um endereço HTTPS do servidor POLO para emitir etiquetas." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);

            Dictionary<Guid, OrderLabel> rows;
            if (type == "op")
            {
                rows = await db.ProductionOrders.AsNoTracking().Where(o => selection.Contains(o.Id))
                    .Select(o => new OrderLabel(o.Id, o.OrderNumber, o.ProductDescription)).ToDictionaryAsync(o => o.Id, ct);
            }
            else
            {
                var assets = await PoloQrAssets.ReadAsync(db, type, "", selection, BatchLimit, ct);
                if (assets.Select(a => a.Id).Distinct().Count() != assets.Count) return InvalidSelection();
                rows = assets.ToDictionary(a => a.Id, a => new OrderLabel(a.Id, a.Tag, a.Description));
            }
            if (rows.Count != selection.Count)
                return Results.NotFound(new { message = "Um ou mais registros não foram encontrados ou não estão disponíveis." });

            // A layout preview has no code or destination until this installation can emit a usable label.
            if (root is null)
                return Results.Ok(selection.Select(id => new
                {
                    rows[id].OrderNumber, Description = rows[id].ProductDescription,
                    Title = title, Url = (string?)null, Image = (byte[]?)null
                }).ToArray());

            var labels = selection.Select(id => new PoloQrLabels.Label(rows[id].OrderNumber, rows[id].ProductDescription,
                new Uri(root, $"qr/{type}/{id:D}").AbsoluteUri, title)).ToArray();

            IResult response = format == "pdf"
                ? Results.File(PoloQrLabels.Pdf(labels, ct), "application/pdf", "POLO-QR-etiquetas.pdf")
                : Results.Ok(labels.Select(l => new { l.OrderNumber, l.Description, l.Url, l.Title, Image = PoloQrLabels.Png(l.Url) }).ToArray());

            loggerFactory.CreateLogger("TankFlow.PoloQr").LogInformation(
                "POLO QR: {Output} com {Count} etiqueta(s); perfil {Role}",
                format == "pdf" ? "exportação PDF" : "prévia", labels.Length, context.Items["TankFlowSessionRole"]);
            return response;
        });
    }

    private static IResult AssetProviderUnavailable() =>
        Results.Json(new { message = "Etiquetas de equipamento estão disponíveis em instalações SQLite." },
            statusCode: StatusCodes.Status501NotImplemented);

    private static IResult InvalidSelection() =>
        Results.BadRequest(new { message = $"Selecione de 1 a {BatchLimit} registros com identificadores válidos." });
}
