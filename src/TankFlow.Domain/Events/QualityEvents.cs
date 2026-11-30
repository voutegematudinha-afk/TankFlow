using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Events;

public sealed record InspectionFailedEvent(
    Guid InspectionId,
    Guid ProductionOrderId,
    Guid? OperationId,
    string InspectionType,
    string FailureDescription) : DomainEventBase;

public sealed record InspectionPassedEvent(
    Guid InspectionId,
    Guid ProductionOrderId,
    Guid? OperationId,
    string InspectionType) : DomainEventBase;

public sealed record DataBookGeneratedEvent(
    Guid ProductionOrderId,
    string DataBookPath) : DomainEventBase;
