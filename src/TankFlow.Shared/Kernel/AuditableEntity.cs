namespace TankFlow.Shared.Kernel;

public abstract class AuditableEntity : Entity
{
    public DateTime CreatedAt { get; protected set; } = DateTime.UtcNow;
    public string? CreatedBy { get; protected set; }
    public DateTime? LastModifiedAt { get; protected set; }
    public string? LastModifiedBy { get; protected set; }
    public bool IsDeleted { get; protected set; }

    public void SetCreated(string user)
    {
        CreatedBy = user;
        CreatedAt = DateTime.UtcNow;
    }

    public void SetModified(string user)
    {
        LastModifiedBy = user;
        LastModifiedAt = DateTime.UtcNow;
    }

    public void SoftDelete(string user)
    {
        IsDeleted = true;
        SetModified(user);
    }
}
