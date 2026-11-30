using MediatR;
using TankFlow.Shared.Kernel;

namespace TankFlow.Application.Common;

/// <summary>
/// Wrapper para publicar Domain Events via MediatR
/// </summary>
public class DomainEventNotification<TEvent> : INotification where TEvent : IDomainEvent
{
    public TEvent DomainEvent { get; }

    public DomainEventNotification(TEvent domainEvent)
    {
        DomainEvent = domainEvent;
    }
}
