using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Quality;

/// <summary>
/// Dossiê de qualidade (Data Book) gerado automaticamente ao final da OP
/// </summary>
public class DataBook : AggregateRoot
{
    public Guid ProductionOrderId { get; private set; }
    public string OrderNumber { get; private set; } = string.Empty;
    public string ProductCode { get; private set; } = string.Empty;
    public string CustomerName { get; private set; } = string.Empty;
    public DateTime GeneratedAt { get; private set; }
    public string GeneratedBy { get; private set; } = string.Empty;
    public string Status { get; private set; } = "Draft"; // Draft, Final, Issued
    public string? FilePath { get; private set; }

    // Conteúdo resumido (para consulta rápida)
    public List<string> MaterialCertificates { get; private set; } = new();
    public List<string> WpsUsed { get; private set; } = new();
    public List<string> Welders { get; private set; } = new();
    public List<string> NdtReports { get; private set; } = new();
    public List<string> InspectionReports { get; private set; } = new();
    public List<string> HydrostaticTest { get; private set; } = new();
    // Preserva a leitura dos dados históricos e a compatibilidade da API.
    public List<string> NonConformances { get; private set; } = new();

    private DataBook() { }

    public static DataBook Create(Guid productionOrderId, string orderNumber,
        string productCode, string customerName, string generatedBy)
    {
        return new DataBook
        {
            ProductionOrderId = productionOrderId,
            OrderNumber = orderNumber,
            ProductCode = productCode,
            CustomerName = customerName,
            GeneratedAt = DateTime.UtcNow,
            GeneratedBy = generatedBy,
            Status = "Draft"
        };
    }

    public void AddMaterialCertificate(string info) => MaterialCertificates.Add(info);
    public void AddWps(string info) => WpsUsed.Add(info);
    public void AddWelder(string info) => Welders.Add(info);
    public void AddNdtReport(string info) => NdtReports.Add(info);
    public void AddInspection(string info) => InspectionReports.Add(info);
    public void AddHydrostatic(string info) => HydrostaticTest.Add(info);

    public void Finalize(string filePath)
    {
        FilePath = filePath;
        Status = "Final";
    }

    public void Issue() => Status = "Issued";
}
