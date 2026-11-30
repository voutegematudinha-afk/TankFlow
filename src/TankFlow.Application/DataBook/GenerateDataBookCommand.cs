using MediatR;
using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Events;
using TankFlow.Domain.Quality;
using TankFlow.Shared.Kernel;

namespace TankFlow.Application.DataBook;

public record GenerateDataBookCommand(Guid ProductionOrderId, string GeneratedBy) : IRequest<Guid>;

public class GenerateDataBookHandler : IRequestHandler<GenerateDataBookCommand, Guid>
{
    private readonly IApplicationDbContext _context;

    public GenerateDataBookHandler(IApplicationDbContext context) => _context = context;

    public async Task<Guid> Handle(GenerateDataBookCommand request, CancellationToken ct)
    {
        var order = await _context.ProductionOrders
            .FirstOrDefaultAsync(x => x.Id == request.ProductionOrderId, ct)
            ?? throw new InvalidOperationException("Production Order not found");

        if (order.Status != Domain.Production.ProductionOrderStatus.Completed)
            throw new InvalidOperationException("Data Book só pode ser gerado para OP concluída");

        var dataBook = Domain.Quality.DataBook.Create(
            order.Id,
            order.OrderNumber,
            order.ProductCode,
            order.CustomerName ?? "N/A",
            request.GeneratedBy);

        // Coleta materiais (Heat Numbers)
        foreach (var issue in order.MaterialIssues)
        {
            dataBook.AddMaterialCertificate($"Heat: {issue.HeatNumber} | Qty: {issue.Quantity} | LotId: {issue.MaterialLotId}");
        }

        // Coleta inspeções
        var inspections = await _context.Inspections
            .Where(i => i.ProductionOrderId == order.Id)
            .ToListAsync(ct);

        foreach (var insp in inspections)
        {
            var line = $"{insp.InspectionNumber} | {insp.InspectionType} | Result: {insp.Result} | Inspector: {insp.InspectorId}";
            if (insp.InspectionType.Contains("Hydrostatic", StringComparison.OrdinalIgnoreCase))
                dataBook.AddHydrostatic(line);
            else
                dataBook.AddInspection(line);
        }

        // Coleta NCRs
        var ncrs = await _context.NonConformances
            .Where(n => n.ProductionOrderId == order.Id)
            .ToListAsync(ct);

        foreach (var ncr in ncrs)
        {
            dataBook.AddNcr($"{ncr.NcrNumber} | {ncr.Severity} | {ncr.Status} | {ncr.Description}");
        }

        // Simula geração de arquivo
        var fileName = $"DataBook_{order.OrderNumber}_{DateTime.UtcNow:yyyyMMddHHmmss}.pdf";
        dataBook.Finalize($"/databooks/{fileName}");

        _context.DataBooks.Add(dataBook);
        await _context.SaveChangesAsync(ct);

        return dataBook.Id;
    }
}
