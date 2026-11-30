using MediatR;
using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Events;

namespace TankFlow.Application.Quality.EventHandlers;

/// <summary>
/// Quando a inspeção é APROVADA → libera a operação no PCP
/// </summary>
public class InspectionPassedHandler : INotificationHandler<DomainEventNotification<InspectionPassedEvent>>
{
    private readonly IApplicationDbContext _context;

    public InspectionPassedHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task Handle(DomainEventNotification<InspectionPassedEvent> notification, CancellationToken cancellationToken)
    {
        var evt = notification.DomainEvent;
        if (evt.OperationId is null) return;

        var productionOrder = await _context.ProductionOrders
            .FirstOrDefaultAsync(p => p.Id == evt.ProductionOrderId, cancellationToken);

        if (productionOrder == null) return;

        productionOrder.ApproveInspection(evt.OperationId.Value, "SYSTEM-SGQ");
        await _context.SaveChangesAsync(cancellationToken);
    }
}
