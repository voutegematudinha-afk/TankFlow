using MediatR;
using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Events;


namespace TankFlow.Application.Quality.EventHandlers;

/// <summary>
/// Quando uma inspeção FALHA:
/// Coloca a Ordem de Produção em HOLD quando a inspeção falha
/// Integração forte SGQ → PCP
/// </summary>
public class InspectionFailedHandler : INotificationHandler<DomainEventNotification<InspectionFailedEvent>>
{
    private readonly IApplicationDbContext _context;

    public InspectionFailedHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task Handle(DomainEventNotification<InspectionFailedEvent> notification, CancellationToken cancellationToken)
    {
        var evt = notification.DomainEvent;

        var productionOrder = await _context.ProductionOrders
            .FirstOrDefaultAsync(p => p.Id == evt.ProductionOrderId, cancellationToken);

        if (productionOrder == null) return;

        // PCP: coloca OP em HOLD
        if (evt.OperationId.HasValue)
        {
            productionOrder.FailInspection(evt.OperationId.Value, evt.FailureDescription, "SYSTEM-SGQ");
        }
        else
        {
            productionOrder.PutOnHold(
                Domain.Production.HoldReason.QualityIssue,
                $"Inspection failed: {evt.FailureDescription}",
                "SYSTEM-SGQ");
        }

        // NCR automatica desativada. A falha de inspeção continua colocando a OP em HOLD.
        await _context.SaveChangesAsync(cancellationToken);
    }
}
