using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Materials;

public enum MaterialType
{
    Plate = 0,
    Pipe = 1,
    Flange = 2,
    Fitting = 3,
    Consumable = 4, // Eletrodos, arames
    Other = 5
}

public enum CertificateType
{
    Type31 = 0,  // EN 10204 3.1
    Type32 = 1,  // EN 10204 3.2
    Mtr = 2,     // Mill Test Report
    Other = 3
}

public class Material : AggregateRoot
{
    public string Code { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public MaterialType Type { get; private set; }
    public string Specification { get; private set; } = string.Empty; // ASTM A240, ASME SA-516...
    public string Grade { get; private set; } = string.Empty;
    public string Unit { get; private set; } = "kg";
    public decimal? Density { get; private set; }

    private Material() { }

    public static Material Create(string code, string description, MaterialType type,
        string specification, string grade, string unit = "kg", decimal? density = null)
    {
        return new Material
        {
            Code = code,
            Description = description,
            Type = type,
            Specification = specification,
            Grade = grade,
            Unit = unit,
            Density = density
        };
    }
}

/// <summary>
/// Lote de material com Heat Number (rastreabilidade crítica)
/// </summary>
public class MaterialLot : AggregateRoot
{
    public Guid MaterialId { get; private set; }
    public string LotNumber { get; private set; } = string.Empty;
    public string HeatNumber { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public decimal RemainingQuantity { get; private set; }
    public string? SupplierName { get; private set; }
    public DateTime ReceivedAt { get; private set; }
    public Guid? CertificateId { get; private set; }
    public string Location { get; private set; } = "ALMOX";

    private MaterialLot() { }

    public static MaterialLot Create(Guid materialId, string lotNumber, string heatNumber,
        decimal quantity, string? supplierName = null, string location = "ALMOX")
    {
        if (string.IsNullOrWhiteSpace(heatNumber))
            throw new ArgumentException("Heat Number is mandatory for pressure vessel materials");

        return new MaterialLot
        {
            MaterialId = materialId,
            LotNumber = lotNumber,
            HeatNumber = heatNumber,
            Quantity = quantity,
            RemainingQuantity = quantity,
            SupplierName = supplierName,
            ReceivedAt = DateTime.UtcNow,
            Location = location
        };
    }

    public void AttachCertificate(Guid certificateId) => CertificateId = certificateId;

    public void Issue(decimal qty)
    {
        if (qty > RemainingQuantity)
            throw new InvalidOperationException($"Insufficient quantity. Available: {RemainingQuantity}");
        RemainingQuantity -= qty;
    }

    public void Return(decimal qty) => RemainingQuantity += qty;
}

public class MaterialCertificate : AggregateRoot
{
    public string CertificateNumber { get; private set; } = string.Empty;
    public CertificateType Type { get; private set; }
    public string HeatNumber { get; private set; } = string.Empty;
    public string MaterialSpec { get; private set; } = string.Empty;
    public string Issuer { get; private set; } = string.Empty;
    public DateTime IssueDate { get; private set; }
    public string? FilePath { get; private set; }
    public string? ChemicalComposition { get; private set; }
    public string? MechanicalProperties { get; private set; }

    private MaterialCertificate() { }

    public static MaterialCertificate Create(string certificateNumber, CertificateType type,
        string heatNumber, string materialSpec, string issuer, DateTime issueDate,
        string? chemical = null, string? mechanical = null, string? filePath = null)
    {
        return new MaterialCertificate
        {
            CertificateNumber = certificateNumber,
            Type = type,
            HeatNumber = heatNumber,
            MaterialSpec = materialSpec,
            Issuer = issuer,
            IssueDate = issueDate,
            ChemicalComposition = chemical,
            MechanicalProperties = mechanical,
            FilePath = filePath
        };
    }
}
