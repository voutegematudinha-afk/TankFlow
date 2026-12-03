using TankFlow.Domain.Events;
using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Production;

public class ProductionOrder : AggregateRoot
{
    public string OrderNumber { get; private set; } = string.Empty;
    public Guid ProductId { get; private set; }
    public string ProductCode { get; private set; } = string.Empty;
    public string ProductDescription { get; private set; } = string.Empty;
    public int Quantity { get; private set; }
    public ProductionOrderStatus Status { get; private set; }
    public DateTime? PlannedStartDate { get; private set; }
    public DateTime? PlannedEndDate { get; private set; }
    public DateTime? ActualStartDate { get; private set; }
    public DateTime? ActualEndDate { get; private set; }
    public Guid? SalesOrderId { get; private set; }
    public string? CustomerName { get; private set; }
    public HoldReason HoldReason { get; private set; } = HoldReason.None;
    public string? HoldNotes { get; private set; }

    private readonly List<ProductionOrderOperation> _operations = new();
    public IReadOnlyCollection<ProductionOrderOperation> Operations => _operations.AsReadOnly();

    private readonly List<MaterialIssue> _materialIssues = new();
    public IReadOnlyCollection<MaterialIssue> MaterialIssues => _materialIssues.AsReadOnly();

    private ProductionOrder() { } // EF

    public static ProductionOrder Create(
        string orderNumber,
        Guid productId,
        string productCode,
        string productDescription,
        int quantity,
        Guid? salesOrderId = null,
        string? customerName = null)
    {
        if (string.IsNullOrWhiteSpace(orderNumber))
            throw new ArgumentException("Order number is required");
        if (quantity <= 0)
            throw new ArgumentException("Quantity must be greater than zero");

        var order = new ProductionOrder
        {
            OrderNumber = orderNumber,
            ProductId = productId,
            ProductCode = productCode,
            ProductDescription = productDescription,
            Quantity = quantity,
            Status = ProductionOrderStatus.Draft,
            SalesOrderId = salesOrderId,
            CustomerName = customerName
        };

        order.AddDomainEvent(new ProductionOrderCreatedEvent(
            order.Id, order.OrderNumber, order.ProductId, order.Quantity));

        return order;
    }

    public void UpdateDescription(string? customer, string? description, string user)
    {
        if (customer is not null) CustomerName = customer.Trim();
        if (description is not null) ProductDescription = description.Trim();
        SetModified(user);
    }

    public void AddOperation(string sequence, string workCenterCode, string description, 
        decimal standardHours, bool requiresInspection = false, string? inspectionType = null)
    {
        if (Status != ProductionOrderStatus.Draft && Status != ProductionOrderStatus.Planned)
            throw new InvalidOperationException("Cannot add operations to a released order");

        var operation = ProductionOrderOperation.Create(
            Id, sequence, workCenterCode, description, standardHours, requiresInspection, inspectionType);

        _operations.Add(operation);
    }

    public void Plan(DateTime plannedStart, DateTime plannedEnd)
    {
        if (Status != ProductionOrderStatus.Draft)
            throw new InvalidOperationException("Only draft orders can be planned");

        PlannedStartDate = plannedStart;
        PlannedEndDate = plannedEnd;
        Status = ProductionOrderStatus.Planned;
    }

    public void Release(string user)
    {
        if (Status != ProductionOrderStatus.Planned && Status != ProductionOrderStatus.Draft)
            throw new InvalidOperationException("Only planned or draft orders can be released");

        if (!_operations.Any())
            throw new InvalidOperationException("Cannot release order without operations");

        Status = ProductionOrderStatus.Released;
        SetModified(user);

        // Marca a primeira operação como Ready
        var firstOp = _operations.OrderBy(o => o.Sequence).First();
        firstOp.MarkAsReady();

        AddDomainEvent(new ProductionOrderReleasedEvent(Id, OrderNumber));
    }

    public void StartOperation(Guid operationId, string operatorId, string user)
    {
        EnsureNotOnHold();
        var operation = GetOperation(operationId);

        if (Status == ProductionOrderStatus.Released)
        {
            Status = ProductionOrderStatus.InProgress;
            ActualStartDate = DateTime.UtcNow;
        }

        operation.Start(operatorId);
        SetModified(user);

        AddDomainEvent(new OperationStartedEvent(Id, operationId, operation.WorkCenterCode, operatorId));
    }

    public void CompleteOperation(Guid operationId, decimal actualHours, string user)
    {
        EnsureNotOnHold();
        var operation = GetOperation(operationId);
        operation.Complete(actualHours);

        SetModified(user);

        AddDomainEvent(new OperationCompletedEvent(
            Id, operationId, operation.WorkCenterCode, actualHours, operation.RequiresInspection));

        // Se requer inspeção, fica em WaitingInspection
        // O SGQ vai reagir a este evento
        if (!operation.RequiresInspection)
        {
            AdvanceToNextOperation(operation);
        }
    }

    /// <summary>
    /// Chamado pelo SGQ quando a inspeção é aprovada.
    /// Integração PCP ← SGQ
    /// </summary>
    public void ApproveInspection(Guid operationId, string user)
    {
        var operation = GetOperation(operationId);
        if (operation.Status != OperationStatus.WaitingInspection)
            throw new InvalidOperationException("Operation is not waiting for inspection");

        operation.MarkInspectionPassed();
        AdvanceToNextOperation(operation);
        SetModified(user);
    }

    /// <summary>
    /// Chamado pelo SGQ quando a inspeção falha → coloca OP em Hold.
    /// Integração PCP ← SGQ
    /// </summary>
    public void FailInspection(Guid operationId, string reason, string user)
    {
        var operation = GetOperation(operationId);
        operation.MarkInspectionFailed();

        PutOnHold(HoldReason.QualityIssue, $"Inspection failed: {reason}", user);
    }

    public void PutOnHold(HoldReason reason, string notes, string user)
    {
        if (Status == ProductionOrderStatus.Completed || Status == ProductionOrderStatus.Cancelled)
            throw new InvalidOperationException("Cannot hold a completed or cancelled order");

        Status = ProductionOrderStatus.OnHold;
        HoldReason = reason;
        HoldNotes = notes;
        SetModified(user);
    }

    /// <summary>
    /// Libera a OP para retomar a produção após a resolução da pendência.
    /// Integração PCP ← SGQ
    /// </summary>
    public void ReleaseFromHold(string user, string notes = "")
    {
        if (Status != ProductionOrderStatus.OnHold)
            throw new InvalidOperationException("Order is not on hold");

        Status = ProductionOrderStatus.InProgress;
        HoldReason = HoldReason.None;
        HoldNotes = notes;

        // Retrabalho: operações com inspeção falha voltam para Ready
        foreach (var op in _operations.Where(o => o.Status == OperationStatus.InspectionFailed))
        {
            op.ResetForRework();
        }

        SetModified(user);
    }

    public void IssueMaterial(Guid materialLotId, string heatNumber, decimal quantity, string user)
    {
        EnsureNotOnHold();
        var issue = MaterialIssue.Create(Id, materialLotId, heatNumber, quantity);
        _materialIssues.Add(issue);
        SetModified(user);

        AddDomainEvent(new MaterialIssuedEvent(Id, materialLotId, heatNumber, quantity));
    }


    public void ReopenForEditing(string user)
    {
        if (Status != ProductionOrderStatus.Completed)
            throw new InvalidOperationException("Only completed orders can be reopened");
        Status = ProductionOrderStatus.InProgress;
        ActualEndDate = null;
        SetModified(user);
    }

    public void CompleteByCustomProcesses(string user)
    {
        EnsureNotOnHold();
        if (Status == ProductionOrderStatus.Completed || Status == ProductionOrderStatus.Cancelled)
            throw new InvalidOperationException("Order is already completed or cancelled");
        Status = ProductionOrderStatus.Completed;
        ActualEndDate = DateTime.UtcNow;
        SetModified(user);
        AddDomainEvent(new ProductionOrderCompletedEvent(Id, OrderNumber));
    }


    public void Complete(string user)
    {
        if (_operations.Any(o => o.Status != OperationStatus.Completed && o.Status != OperationStatus.Skipped))
            throw new InvalidOperationException("All operations must be completed before closing the order");

        Status = ProductionOrderStatus.Completed;
        ActualEndDate = DateTime.UtcNow;
        SetModified(user);

        AddDomainEvent(new ProductionOrderCompletedEvent(Id, OrderNumber));
    }

    private void AdvanceToNextOperation(ProductionOrderOperation current)
    {
        var next = _operations
            .Where(o => string.Compare(o.Sequence, current.Sequence, StringComparison.Ordinal) > 0)
            .OrderBy(o => o.Sequence)
            .FirstOrDefault();

        if (next != null)
        {
            next.MarkAsReady();
        }
        else
        {
            // Todas as operações concluídas
            // Status permanece InProgress até Complete() ser chamado explicitamente
        }
    }

    private ProductionOrderOperation GetOperation(Guid operationId)
    {
        var op = _operations.FirstOrDefault(o => o.Id == operationId);
        if (op == null)
            throw new InvalidOperationException($"Operation {operationId} not found");
        return op;
    }

    private void EnsureNotOnHold()
    {
        if (Status == ProductionOrderStatus.OnHold)
            throw new InvalidOperationException($"Order is on hold. Reason: {HoldReason}. {HoldNotes}");
    }
}
