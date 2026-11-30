namespace TankFlow.Domain.Quality;

public enum InspectionResult
{
    Pending = 0,
    Passed = 1,
    Failed = 2,
    Conditional = 3
}

public enum NcrSeverity
{
    Minor = 0,
    Major = 1,
    Critical = 2
}

public enum NcrStatus
{
    Open = 0,
    UnderInvestigation = 1,
    Dispositioned = 2,
    Closed = 3,
    Cancelled = 4
}

public enum DispositionType
{
    None = 0,
    Scrap = 1,
    Rework = 2,
    UseAsIs = 3,
    ReturnToSupplier = 4,
    Repair = 5
}

public enum CapAStatus
{
    Open = 0,
    InProgress = 1,
    PendingVerification = 2,
    Closed = 3,
    Cancelled = 4
}
