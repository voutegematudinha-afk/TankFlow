using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Events;

public sealed record ProductionOrderCreatedEvent(
    Guid ProductionOrderId,
    string OrderNumber,
    Guid ProductId,
    int Quantity) : DomainEventBase;

public sealed record ProductionOrderReleasedEvent(
    Guid ProductionOrderId,
    string OrderNumber) : DomainEventBase;

public sealed record OperationStartedEvent(
    Guid ProductionOrderId,
    Guid OperationId,
    string WorkCenterCode,
    string OperatorId) : DomainEventBase;

public sealed record OperationCompletedEvent(
    Guid ProductionOrderId,
    Guid OperationId,
    string WorkCenterCode,
    decimal ActualHours,
    bool RequiresInspection) : DomainEventBase;

public sealed record ProductionOrderCompletedEvent(
    Guid ProductionOrderId,
    string OrderNumber) : DomainEventBase;

public sealed record MaterialIssuedEvent(
    Guid ProductionOrderId,
    Guid MaterialLotId,
    string HeatNumber,
    decimal Quantity) : DomainEventBase;
