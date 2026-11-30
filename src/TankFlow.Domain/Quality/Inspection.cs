using TankFlow.Domain.Events;
using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Quality;

public class Inspection : AggregateRoot
{
    public string InspectionNumber { get; private set; } = string.Empty;
    public Guid ProductionOrderId { get; private set; }
    public Guid? OperationId { get; private set; }
    public string InspectionType { get; private set; } = string.Empty; // Visual, Dimensional, LP, US, RX, Hydrostatic, Pneumatic
    public InspectionResult Result { get; private set; }
    public string? InspectorId { get; private set; }
    public DateTime? InspectedAt { get; private set; }
    public string? Notes { get; private set; }
    public string? FailureDescription { get; private set; }

    private Inspection() { }

    public static Inspection Create(
        string inspectionNumber,
        Guid productionOrderId,
        Guid? operationId,
        string inspectionType)
    {
        return new Inspection
        {
            InspectionNumber = inspectionNumber,
            ProductionOrderId = productionOrderId,
            OperationId = operationId,
            InspectionType = inspectionType,
            Result = InspectionResult.Pending
        };
    }

    public void Pass(string inspectorId, string? notes = null)
    {
        if (Result != InspectionResult.Pending)
            throw new InvalidOperationException("Inspection already completed");

        Result = InspectionResult.Passed;
        InspectorId = inspectorId;
        InspectedAt = DateTime.UtcNow;
        Notes = notes;

        AddDomainEvent(new InspectionPassedEvent(
            Id, ProductionOrderId, OperationId, InspectionType));
    }

    public void Fail(string inspectorId, string failureDescription, string? notes = null)
    {
        if (Result != InspectionResult.Pending)
            throw new InvalidOperationException("Inspection already completed");

        if (string.IsNullOrWhiteSpace(failureDescription))
            throw new ArgumentException("Failure description is required");

        Result = InspectionResult.Failed;
        InspectorId = inspectorId;
        InspectedAt = DateTime.UtcNow;
        FailureDescription = failureDescription;
        Notes = notes;

        // Evento crítico: PCP vai reagir e colocar a OP em Hold
        AddDomainEvent(new InspectionFailedEvent(
            Id, ProductionOrderId, OperationId, InspectionType, failureDescription));
    }
}
