using MediatR;
using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Quality;

namespace TankFlow.Application.Quality.Commands;

public record PerformInspectionCommand(
    Guid ProductionOrderId,
    Guid? OperationId,
    string InspectionType,
    bool Passed,
    string InspectorId,
    string? FailureDescription = null,
    string? Notes = null) : IRequest<Guid>;

public class PerformInspectionHandler : IRequestHandler<PerformInspectionCommand, Guid>
{
    private readonly IApplicationDbContext _context;

    public PerformInspectionHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<Guid> Handle(PerformInspectionCommand request, CancellationToken cancellationToken)
    {
        var inspectionNumber = $"INSP-{DateTime.UtcNow:yyyyMMddHHmmss}";
        var inspection = Inspection.Create(
            inspectionNumber,
            request.ProductionOrderId,
            request.OperationId,
            request.InspectionType);

        if (request.Passed)
        {
            inspection.Pass(request.InspectorId, request.Notes);
        }
        else
        {
            inspection.Fail(request.InspectorId, request.FailureDescription ?? "Não conformidade detectada", request.Notes);
        }

        _context.Inspections.Add(inspection);
        await _context.SaveChangesAsync(cancellationToken);

        // Os Domain Events serão disparados no SaveChanges e os handlers
        // vão automaticamente criar NCR e colocar OP em HOLD (se falhou)
        // ou liberar a operação (se passou).

        return inspection.Id;
    }
}
