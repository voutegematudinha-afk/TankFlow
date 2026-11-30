using TankFlow.Shared.Kernel;

namespace TankFlow.Domain.Welding;

public enum WpsStatus { Draft = 0, Active = 1, Obsolete = 2 }
public enum WelderQualificationStatus { Active = 0, Expired = 1, Suspended = 2, Cancelled = 3 }

/// <summary>
/// Welding Procedure Specification (WPS)
/// </summary>
public class Wps : AggregateRoot
{
    public string WpsNumber { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string Process { get; private set; } = string.Empty; // SMAW, GMAW, GTAW, FCAW, SAW
    public string BaseMaterialGroup { get; private set; } = string.Empty; // P-No
    public string FillerMaterial { get; private set; } = string.Empty;
    public string ThicknessRange { get; private set; } = string.Empty;
    public string Position { get; private set; } = string.Empty; // 1G, 2G, 3G, 5G, 6G...
    public WpsStatus Status { get; private set; }
    public Guid? PqrId { get; private set; }
    public DateTime? ApprovedAt { get; private set; }
    public string? ApprovedBy { get; private set; }

    private Wps() { }

    public static Wps Create(string wpsNumber, string title, string process, string baseMaterialGroup,
        string fillerMaterial, string thicknessRange, string position)
    {
        return new Wps
        {
            WpsNumber = wpsNumber,
            Title = title,
            Process = process,
            BaseMaterialGroup = baseMaterialGroup,
            FillerMaterial = fillerMaterial,
            ThicknessRange = thicknessRange,
            Position = position,
            Status = WpsStatus.Draft
        };
    }

    public void Activate(Guid pqrId, string approvedBy)
    {
        PqrId = pqrId;
        Status = WpsStatus.Active;
        ApprovedAt = DateTime.UtcNow;
        ApprovedBy = approvedBy;
    }

    public void Obsolete() => Status = WpsStatus.Obsolete;
}

/// <summary>
/// Procedure Qualification Record (PQR)
/// </summary>
public class Pqr : AggregateRoot
{
    public string PqrNumber { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public DateTime TestDate { get; private set; }
    public string TestedBy { get; private set; } = string.Empty;
    public bool MechanicalTestsPassed { get; private set; }
    public bool NdtPassed { get; private set; }
    public string? Notes { get; private set; }

    private Pqr() { }

    public static Pqr Create(string pqrNumber, string description, DateTime testDate, string testedBy,
        bool mechanicalPassed, bool ndtPassed, string? notes = null)
    {
        return new Pqr
        {
            PqrNumber = pqrNumber,
            Description = description,
            TestDate = testDate,
            TestedBy = testedBy,
            MechanicalTestsPassed = mechanicalPassed,
            NdtPassed = ndtPassed,
            Notes = notes
        };
    }
}

/// <summary>
/// Qualificação de Soldador
/// </summary>
public class WelderQualification : AggregateRoot
{
    public string WelderId { get; private set; } = string.Empty;
    public string WelderName { get; private set; } = string.Empty;
    public string Process { get; private set; } = string.Empty;
    public string Position { get; private set; } = string.Empty;
    public string MaterialGroup { get; private set; } = string.Empty;
    public string ThicknessRange { get; private set; } = string.Empty;
    public DateTime QualificationDate { get; private set; }
    public DateTime ExpiryDate { get; private set; }
    public WelderQualificationStatus Status { get; private set; }
    public string? CertificateNumber { get; private set; }

    private WelderQualification() { }

    public static WelderQualification Create(
        string welderId, string welderName, string process, string position,
        string materialGroup, string thicknessRange, DateTime qualificationDate,
        DateTime expiryDate, string? certificateNumber = null)
    {
        return new WelderQualification
        {
            WelderId = welderId,
            WelderName = welderName,
            Process = process,
            Position = position,
            MaterialGroup = materialGroup,
            ThicknessRange = thicknessRange,
            QualificationDate = qualificationDate,
            ExpiryDate = expiryDate,
            Status = expiryDate > DateTime.UtcNow ? WelderQualificationStatus.Active : WelderQualificationStatus.Expired,
            CertificateNumber = certificateNumber
        };
    }

    public void Renew(DateTime newExpiryDate, string? newCertificate = null)
    {
        ExpiryDate = newExpiryDate;
        Status = WelderQualificationStatus.Active;
        if (newCertificate != null) CertificateNumber = newCertificate;
    }

    public void Suspend() => Status = WelderQualificationStatus.Suspended;
    public void CheckExpiry()
    {
        if (Status == WelderQualificationStatus.Active && ExpiryDate < DateTime.UtcNow)
            Status = WelderQualificationStatus.Expired;
    }
}

/// <summary>
/// Junta soldada rastreada (para Data Book)
/// </summary>
public class WeldJoint : Entity
{
    public Guid ProductionOrderId { get; private set; }
    public string JointNumber { get; private set; } = string.Empty;
    public string JointType { get; private set; } = string.Empty; // Longitudinal, Circumferential, Nozzle...
    public Guid? WpsId { get; private set; }
    public string? WelderId { get; private set; }
    public DateTime? WeldedAt { get; private set; }
    public string? NdtResult { get; private set; }
    public string? Notes { get; private set; }

    private WeldJoint() { }

    public static WeldJoint Create(Guid productionOrderId, string jointNumber, string jointType)
    {
        return new WeldJoint
        {
            ProductionOrderId = productionOrderId,
            JointNumber = jointNumber,
            JointType = jointType
        };
    }

    public void RecordWeld(Guid wpsId, string welderId, DateTime weldedAt)
    {
        WpsId = wpsId;
        WelderId = welderId;
        WeldedAt = weldedAt;
    }

    public void RecordNdt(string result, string? notes = null)
    {
        NdtResult = result;
        Notes = notes;
    }
}
