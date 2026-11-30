using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Production;

public class ProductionOrderOperation : Entity
{
    public Guid ProductionOrderId { get; private set; }
    public string Sequence { get; private set; } = string.Empty;
    public string WorkCenterCode { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public decimal StandardHours { get; private set; }
    public decimal? ActualHours { get; private set; }
    public OperationStatus Status { get; private set; }
    public bool RequiresInspection { get; private set; }
    public string? InspectionType { get; private set; }
    public string? OperatorId { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    private ProductionOrderOperation() { }

    public static ProductionOrderOperation Create(
        Guid productionOrderId,
        string sequence,
        string workCenterCode,
        string description,
        decimal standardHours,
        bool requiresInspection,
        string? inspectionType)
    {
        return new ProductionOrderOperation
        {
            ProductionOrderId = productionOrderId,
            Sequence = sequence,
            WorkCenterCode = workCenterCode,
            Description = description,
            StandardHours = standardHours,
            RequiresInspection = requiresInspection,
            InspectionType = inspectionType,
            Status = OperationStatus.Pending
        };
    }

    public void MarkAsReady() => Status = OperationStatus.Ready;

    public void Start(string operatorId)
    {
        if (Status != OperationStatus.Ready && Status != OperationStatus.Pending)
            throw new InvalidOperationException($"Cannot start operation in status {Status}");

        Status = OperationStatus.InProgress;
        OperatorId = operatorId;
        StartedAt = DateTime.UtcNow;
    }

    public void Complete(decimal actualHours)
    {
        if (Status != OperationStatus.InProgress)
            throw new InvalidOperationException("Operation must be in progress to complete");

        ActualHours = actualHours;
        CompletedAt = DateTime.UtcNow;

        if (RequiresInspection)
            Status = OperationStatus.WaitingInspection;
        else
            Status = OperationStatus.Completed;
    }

    public void MarkInspectionPassed()
    {
        if (Status != OperationStatus.WaitingInspection)
            throw new InvalidOperationException("Operation is not waiting inspection");

        Status = OperationStatus.Completed;
    }

    public void MarkInspectionFailed()
    {
        if (Status != OperationStatus.WaitingInspection)
            throw new InvalidOperationException("Operation is not waiting inspection");

        Status = OperationStatus.InspectionFailed;
    }

    /// <summary>
    /// Após disposição Rework da NCR, operação volta para Ready para retrabalho.
    /// </summary>
    public void ResetForRework()
    {
        if (Status != OperationStatus.InspectionFailed)
            throw new InvalidOperationException("Only failed inspection operations can be reset for rework");

        Status = OperationStatus.Ready;
        OperatorId = null;
        StartedAt = null;
        CompletedAt = null;
        ActualHours = null;
    }
}
