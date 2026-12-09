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
    string? Notes = null) : IRequest<Guid>
{
    [System.Text.Json.Serialization.JsonIgnore] public string? RecordedBy { get; init; }
}

public class PerformInspectionHandler : IRequestHandler<PerformInspectionCommand, Guid>
{
    private readonly IApplicationDbContext _context;

    public PerformInspectionHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<Guid> Handle(PerformInspectionCommand request, CancellationToken cancellationToken)
    {
        // Mantém data legível e adiciona entropia para inspeções no mesmo segundo.
        var inspectionNumber = $"INSP-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}";
        var inspection = Inspection.Create(
            inspectionNumber,
            request.ProductionOrderId,
            request.OperationId,
            request.InspectionType);

        if(request.RecordedBy!=null) inspection.SetCreated(request.RecordedBy);

        if (request.Passed)
        {
            inspection.Pass(request.InspectorId, request.Notes);
        }
        else
        {
            inspection.Fail(request.InspectorId, request.FailureDescription ?? "Não conformidade detectada", request.Notes);
        }

        // O registro e os eventos que alteram a OP compartilham a mesma transação.
        await using var transaction = await _context.BeginTransactionAsync(cancellationToken);
        _context.Inspections.Add(inspection);
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return inspection.Id;
    }
}
