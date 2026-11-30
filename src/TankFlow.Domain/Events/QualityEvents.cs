using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Events;

public sealed record InspectionFailedEvent(
    Guid InspectionId,
    Guid ProductionOrderId,
    Guid? OperationId,
    string InspectionType,
    string FailureDescription) : DomainEventBase;

public sealed record NonConformanceCreatedEvent(
    Guid NonConformanceId,
    string NcrNumber,
    Guid ProductionOrderId,
    string Severity,
    string Description) : DomainEventBase;

public sealed record NonConformanceDispositionedEvent(
    Guid NonConformanceId,
    string Disposition, // Scrap, Rework, UseAsIs, ReturnToSupplier
    Guid ProductionOrderId) : DomainEventBase;

public sealed record CapACreatedEvent(
    Guid CapAId,
    Guid NonConformanceId,
    string ActionType) : DomainEventBase;

public sealed record InspectionPassedEvent(
    Guid InspectionId,
    Guid ProductionOrderId,
    Guid? OperationId,
    string InspectionType) : DomainEventBase;

public sealed record DataBookGeneratedEvent(
    Guid ProductionOrderId,
    string DataBookPath) : DomainEventBase;
