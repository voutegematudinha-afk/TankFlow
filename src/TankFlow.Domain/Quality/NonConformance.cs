using TankFlow.Domain.Events;
using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Quality;

public class NonConformance : AggregateRoot
{
    public string NcrNumber { get; private set; } = string.Empty;
    public Guid ProductionOrderId { get; private set; }
    public Guid? InspectionId { get; private set; }
    public Guid? OperationId { get; private set; }
    public NcrSeverity Severity { get; private set; }
    public NcrStatus Status { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public string? RootCause { get; private set; }
    public string? FiveWhys { get; private set; }
    public DispositionType Disposition { get; private set; }
    public string? DispositionNotes { get; private set; }
    public string? DetectedBy { get; private set; }
    public DateTime DetectedAt { get; private set; }

    private readonly List<CorrectiveAction> _actions = new();
    public IReadOnlyCollection<CorrectiveAction> Actions => _actions.AsReadOnly();

    private NonConformance() { }

    public static NonConformance Create(
        string ncrNumber,
        Guid productionOrderId,
        NcrSeverity severity,
        string description,
        string detectedBy,
        Guid? inspectionId = null,
        Guid? operationId = null)
    {
        var ncr = new NonConformance
        {
            NcrNumber = ncrNumber,
            ProductionOrderId = productionOrderId,
            InspectionId = inspectionId,
            OperationId = operationId,
            Severity = severity,
            Status = NcrStatus.Open,
            Description = description,
            DetectedBy = detectedBy,
            DetectedAt = DateTime.UtcNow
        };

        ncr.AddDomainEvent(new NonConformanceCreatedEvent(
            ncr.Id, ncr.NcrNumber, ncr.ProductionOrderId, severity.ToString(), description));

        return ncr;
    }

    public void StartInvestigation(string user)
    {
        if (Status != NcrStatus.Open)
            throw new InvalidOperationException("NCR must be Open to start investigation");

        Status = NcrStatus.UnderInvestigation;
        SetModified(user);
    }

    public void RecordRootCause(string rootCause, string? fiveWhys, string user)
    {
        if (Status != NcrStatus.UnderInvestigation && Status != NcrStatus.Open)
            throw new InvalidOperationException("Invalid status for recording root cause");

        RootCause = rootCause;
        FiveWhys = fiveWhys;
        Status = NcrStatus.UnderInvestigation;
        SetModified(user);
    }

    public void SetDisposition(DispositionType disposition, string notes, string user)
    {
        if (Status == NcrStatus.Closed || Status == NcrStatus.Cancelled)
            throw new InvalidOperationException("Cannot disposition a closed NCR");

        Disposition = disposition;
        DispositionNotes = notes;
        Status = NcrStatus.Dispositioned;
        SetModified(user);

        AddDomainEvent(new NonConformanceDispositionedEvent(
            Id, disposition.ToString(), ProductionOrderId));
    }

    public void AddCorrectiveAction(string description, string responsible, DateTime dueDate, string user)
    {
        if (Status == NcrStatus.Closed || Status == NcrStatus.Cancelled) throw new InvalidOperationException("Cannot add action to closed/cancelled NCR");
        if (string.IsNullOrWhiteSpace(description) || string.IsNullOrWhiteSpace(responsible)) throw new InvalidOperationException("Description and responsible person are required");
        if (dueDate.Date < DateTime.UtcNow.Date) throw new InvalidOperationException("Due date cannot be in the past");
        var action = CorrectiveAction.Create(Id, description.Trim(), responsible.Trim(), dueDate);
        _actions.Add(action);
        SetModified(user);

        AddDomainEvent(new CapACreatedEvent(action.Id, Id, "Corrective"));
    }

    public void Close(string user)
    {
        if (Status != NcrStatus.Dispositioned)
            throw new InvalidOperationException("NCR must be dispositioned before closing");

        if (_actions.Any(a => a.Status != CapAStatus.Closed && a.Status != CapAStatus.Cancelled))
            throw new InvalidOperationException("All CAPA actions must be closed before closing the NCR");

        Status = NcrStatus.Closed;
        SetModified(user);
    }
}

public class CorrectiveAction : Entity
{
    public Guid NonConformanceId { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public string Responsible { get; private set; } = string.Empty;
    public DateTime DueDate { get; private set; }
    public CapAStatus Status { get; private set; }
    public string? VerificationNotes { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    private CorrectiveAction() { }

    public static CorrectiveAction Create(Guid ncrId, string description, string responsible, DateTime dueDate)
    {
        return new CorrectiveAction
        {
            NonConformanceId = ncrId,
            Description = description,
            Responsible = responsible,
            DueDate = dueDate,
            Status = CapAStatus.Open
        };
    }

    public void Start()
    {
        if (Status != CapAStatus.Open) throw new InvalidOperationException("Only open actions can be started");
        Status = CapAStatus.InProgress;
    }

    public void Complete(string verificationNotes)
    {
        if (Status != CapAStatus.InProgress && Status != CapAStatus.Open) throw new InvalidOperationException("Action must be open or in progress");
        if (string.IsNullOrWhiteSpace(verificationNotes)) throw new InvalidOperationException("Execution notes are required");
        Status = CapAStatus.PendingVerification;
        VerificationNotes = verificationNotes.Trim();
        CompletedAt = DateTime.UtcNow;
    }

    public void VerifyAndClose()
    {
        if (Status != CapAStatus.PendingVerification) throw new InvalidOperationException("Action must be pending verification");
        Status = CapAStatus.Closed;
    }

    public void Cancel()
    {
        if (Status == CapAStatus.Closed) throw new InvalidOperationException("Closed action cannot be cancelled");
        Status = CapAStatus.Cancelled;
    }
}
