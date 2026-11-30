using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Production;

public class MaterialIssue : Entity
{
    public Guid ProductionOrderId { get; private set; }
    public Guid MaterialLotId { get; private set; }
    public string HeatNumber { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public DateTime IssuedAt { get; private set; }

    private MaterialIssue() { }

    public static MaterialIssue Create(Guid productionOrderId, Guid materialLotId, string heatNumber, decimal quantity)
    {
        if (string.IsNullOrWhiteSpace(heatNumber))
            throw new ArgumentException("Heat number is mandatory for traceability");

        return new MaterialIssue
        {
            ProductionOrderId = productionOrderId,
            MaterialLotId = materialLotId,
            HeatNumber = heatNumber,
            Quantity = quantity,
            IssuedAt = DateTime.UtcNow
        };
    }
}
