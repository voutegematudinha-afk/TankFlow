namespace TankFlow.Domain.Production;

public enum ProductionOrderStatus
{
    Draft = 0,
    Planned = 1,
    Released = 2,
    InProgress = 3,
    OnHold = 4,          // Produção bloqueada por pendência de qualidade
    Completed = 5,
    Cancelled = 6
}

public enum OperationStatus
{
    Pending = 0,
    Ready = 1,
    InProgress = 2,
    WaitingInspection = 3,
    InspectionFailed = 4,
    Completed = 5,
    Skipped = 6
}

public enum HoldReason
{
    None = 0,
    QualityIssue = 1,
    MaterialShortage = 2,
    EquipmentBreakdown = 3,
    EngineeringChange = 4,
    CustomerRequest = 5
}
