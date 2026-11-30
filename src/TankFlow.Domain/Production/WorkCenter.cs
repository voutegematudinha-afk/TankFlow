using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Production;

public class WorkCenter : AggregateRoot
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Department { get; private set; } = string.Empty; // Solda, Calandra, NDT, Montagem, Pintura...
    public decimal CapacityHoursPerDay { get; private set; }
    public int NumberOfResources { get; private set; }
    public bool IsActive { get; private set; } = true;

    private WorkCenter() { }

    public static WorkCenter Create(string code, string name, string department,
        decimal capacityHoursPerDay, int numberOfResources = 1)
    {
        return new WorkCenter
        {
            Code = code,
            Name = name,
            Department = department,
            CapacityHoursPerDay = capacityHoursPerDay,
            NumberOfResources = numberOfResources
        };
    }

    public void UpdateCapacity(decimal hoursPerDay, int resources)
    {
        CapacityHoursPerDay = hoursPerDay;
        NumberOfResources = resources;
    }

    public void Deactivate() => IsActive = false;
    public void Activate() => IsActive = true;
}
