using MediatR;
using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Events;

namespace TankFlow.Application.Production.EventHandlers;

/// <summary>
/// Quando NCR recebe disposição (Rework / UseAsIs / Repair) → libera HOLD da OP
/// </summary>
public class NonConformanceDispositionedHandler : INotificationHandler<DomainEventNotification<NonConformanceDispositionedEvent>>
{
    private readonly IApplicationDbContext _context;

    public NonConformanceDispositionedHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task Handle(DomainEventNotification<NonConformanceDispositionedEvent> notification, CancellationToken cancellationToken)
    {
        var evt = notification.DomainEvent;

        var productionOrder = await _context.ProductionOrders
            .FirstOrDefaultAsync(p => p.Id == evt.ProductionOrderId, cancellationToken);

        if (productionOrder == null) return;

        if (evt.Disposition is "Rework" or "UseAsIs" or "Repair")
        {
            productionOrder.ReleaseFromHold("SYSTEM-SGQ",
                $"Liberado após disposição da NCR: {evt.Disposition}");
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
