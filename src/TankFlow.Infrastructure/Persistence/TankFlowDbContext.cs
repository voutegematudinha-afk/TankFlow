using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Materials;
using TankFlow.Domain.Production;
using TankFlow.Domain.Quality;
using TankFlow.Domain.Welding;
using TankFlow.Shared.Kernel;

namespace TankFlow.Infrastructure.Persistence;

public class TankFlowDbContext : DbContext, IApplicationDbContext
{
    private readonly IDomainEventDispatcher? _dispatcher;

    public TankFlowDbContext(DbContextOptions<TankFlowDbContext> options) : base(options) { }

    public TankFlowDbContext(DbContextOptions<TankFlowDbContext> options, IDomainEventDispatcher dispatcher)
        : base(options)
    {
        _dispatcher = dispatcher;
    }

    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<NonConformance> NonConformances => Set<NonConformance>();
    public DbSet<WorkCenter> WorkCenters => Set<WorkCenter>();
    public DbSet<Wps> WpsList => Set<Wps>();
    public DbSet<Pqr> Pqrs => Set<Pqr>();
    public DbSet<WelderQualification> WelderQualifications => Set<WelderQualification>();
    public DbSet<Material> Materials => Set<Material>();
    public DbSet<MaterialLot> MaterialLots => Set<MaterialLot>();
    public DbSet<MaterialCertificate> MaterialCertificates => Set<MaterialCertificate>();
    public DbSet<Domain.Quality.DataBook> DataBooks => Set<Domain.Quality.DataBook>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ProductionOrder
        modelBuilder.Entity<ProductionOrder>(b =>
        {
            b.ToTable("ProductionOrders");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNumber).HasMaxLength(50).IsRequired();
            b.HasIndex(x => x.OrderNumber).IsUnique();
            b.Property(x => x.ProductCode).HasMaxLength(50);
            b.Property(x => x.ProductDescription).HasMaxLength(200);
            b.Property(x => x.CustomerName).HasMaxLength(200);
            b.Property(x => x.HoldNotes).HasMaxLength(1000);
            b.Navigation(x => x.Operations).AutoInclude();
            b.Navigation(x => x.MaterialIssues).AutoInclude();

            b.OwnsMany(x => x.Operations, op =>
            {
                op.ToTable("ProductionOrderOperations");
                op.WithOwner().HasForeignKey("ProductionOrderId");
                op.HasKey("Id");
                op.Property(o => o.Sequence).HasMaxLength(10);
                op.Property(o => o.WorkCenterCode).HasMaxLength(30);
                op.Property(o => o.Description).HasMaxLength(200);
                op.Property(o => o.InspectionType).HasMaxLength(50);
                op.Property(o => o.OperatorId).HasMaxLength(50);
            });

            b.OwnsMany(x => x.MaterialIssues, mi =>
            {
                mi.ToTable("MaterialIssues");
                mi.WithOwner().HasForeignKey("ProductionOrderId");
                mi.HasKey("Id");
                mi.Property(m => m.HeatNumber).HasMaxLength(50).IsRequired();
            });
        });

        // Inspection
        modelBuilder.Entity<Inspection>(b =>
        {
            b.ToTable("Inspections");
            b.HasKey(x => x.Id);
            b.Property(x => x.InspectionNumber).HasMaxLength(50).IsRequired();
            b.Property(x => x.InspectionType).HasMaxLength(50);
            b.Property(x => x.InspectorId).HasMaxLength(50);
            b.Property(x => x.Notes).HasMaxLength(2000);
            b.Property(x => x.FailureDescription).HasMaxLength(2000);
        });

        // NonConformance
        modelBuilder.Entity<NonConformance>(b =>
        {
            b.ToTable("NonConformances");
            b.HasKey(x => x.Id);
            b.Property(x => x.NcrNumber).HasMaxLength(50).IsRequired();
            b.HasIndex(x => x.NcrNumber).IsUnique();
            b.Property(x => x.Description).HasMaxLength(2000);
            b.Property(x => x.RootCause).HasMaxLength(2000);
            b.Property(x => x.FiveWhys).HasMaxLength(4000);
            b.Property(x => x.DispositionNotes).HasMaxLength(2000);
            b.Property(x => x.DetectedBy).HasMaxLength(100);
            b.Navigation(x => x.Actions).AutoInclude();

            b.OwnsMany(x => x.Actions, a =>
            {
                a.ToTable("CorrectiveActions");
                a.WithOwner().HasForeignKey("NonConformanceId");
                a.HasKey("Id");
                a.Property(x => x.Description).HasMaxLength(1000);
                a.Property(x => x.Responsible).HasMaxLength(100);
                a.Property(x => x.VerificationNotes).HasMaxLength(2000);
            });
        });

        // WorkCenter
        modelBuilder.Entity<WorkCenter>(b =>
        {
            b.ToTable("WorkCenters");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(30).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Name).HasMaxLength(100);
            b.Property(x => x.Department).HasMaxLength(50);
        });

        // Welding
        modelBuilder.Entity<Wps>(b =>
        {
            b.ToTable("Wps");
            b.HasKey(x => x.Id);
            b.Property(x => x.WpsNumber).HasMaxLength(50).IsRequired();
            b.HasIndex(x => x.WpsNumber).IsUnique();
            b.Property(x => x.Title).HasMaxLength(200);
            b.Property(x => x.Process).HasMaxLength(20);
            b.Property(x => x.BaseMaterialGroup).HasMaxLength(20);
            b.Property(x => x.FillerMaterial).HasMaxLength(50);
            b.Property(x => x.ThicknessRange).HasMaxLength(50);
            b.Property(x => x.Position).HasMaxLength(20);
        });

        modelBuilder.Entity<Pqr>(b =>
        {
            b.ToTable("Pqrs");
            b.HasKey(x => x.Id);
            b.Property(x => x.PqrNumber).HasMaxLength(50).IsRequired();
            b.HasIndex(x => x.PqrNumber).IsUnique();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.TestedBy).HasMaxLength(100);
            b.Property(x => x.Notes).HasMaxLength(2000);
        });

        modelBuilder.Entity<WelderQualification>(b =>
        {
            b.ToTable("WelderQualifications");
            b.HasKey(x => x.Id);
            b.Property(x => x.WelderId).HasMaxLength(30).IsRequired();
            b.Property(x => x.WelderName).HasMaxLength(100);
            b.Property(x => x.Process).HasMaxLength(20);
            b.Property(x => x.Position).HasMaxLength(20);
            b.Property(x => x.MaterialGroup).HasMaxLength(20);
            b.Property(x => x.ThicknessRange).HasMaxLength(50);
            b.Property(x => x.CertificateNumber).HasMaxLength(50);
        });

        // Materials
        modelBuilder.Entity<Material>(b =>
        {
            b.ToTable("Materials");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(50).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Specification).HasMaxLength(100);
            b.Property(x => x.Grade).HasMaxLength(50);
            b.Property(x => x.Unit).HasMaxLength(10);
        });

        modelBuilder.Entity<MaterialLot>(b =>
        {
            b.ToTable("MaterialLots");
            b.HasKey(x => x.Id);
            b.Property(x => x.LotNumber).HasMaxLength(50).IsRequired();
            b.Property(x => x.HeatNumber).HasMaxLength(50).IsRequired();
            b.HasIndex(x => x.HeatNumber);
            b.Property(x => x.SupplierName).HasMaxLength(150);
            b.Property(x => x.Location).HasMaxLength(50);
        });

        modelBuilder.Entity<MaterialCertificate>(b =>
        {
            b.ToTable("MaterialCertificates");
            b.HasKey(x => x.Id);
            b.Property(x => x.CertificateNumber).HasMaxLength(50).IsRequired();
            b.Property(x => x.HeatNumber).HasMaxLength(50).IsRequired();
            b.Property(x => x.MaterialSpec).HasMaxLength(100);
            b.Property(x => x.Issuer).HasMaxLength(150);
            b.Property(x => x.FilePath).HasMaxLength(500);
            b.Property(x => x.ChemicalComposition).HasMaxLength(2000);
            b.Property(x => x.MechanicalProperties).HasMaxLength(2000);
        });

        // DataBook
        modelBuilder.Entity<Domain.Quality.DataBook>(b =>
        {
            b.ToTable("DataBooks");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNumber).HasMaxLength(50);
            b.Property(x => x.ProductCode).HasMaxLength(50);
            b.Property(x => x.CustomerName).HasMaxLength(200);
            b.Property(x => x.GeneratedBy).HasMaxLength(100);
            b.Property(x => x.Status).HasMaxLength(20);
            b.Property(x => x.FilePath).HasMaxLength(500);
            b.Property(x => x.MaterialCertificates).HasConversion(
                v => string.Join("||", v),
                v => v.Split("||", StringSplitOptions.RemoveEmptyEntries).ToList());
            b.Property(x => x.WpsUsed).HasConversion(
                v => string.Join("||", v),
                v => v.Split("||", StringSplitOptions.RemoveEmptyEntries).ToList());
            b.Property(x => x.Welders).HasConversion(
                v => string.Join("||", v),
                v => v.Split("||", StringSplitOptions.RemoveEmptyEntries).ToList());
            b.Property(x => x.NdtReports).HasConversion(
                v => string.Join("||", v),
                v => v.Split("||", StringSplitOptions.RemoveEmptyEntries).ToList());
            b.Property(x => x.InspectionReports).HasConversion(
                v => string.Join("||", v),
                v => v.Split("||", StringSplitOptions.RemoveEmptyEntries).ToList());
            b.Property(x => x.HydrostaticTest).HasConversion(
                v => string.Join("||", v),
                v => v.Split("||", StringSplitOptions.RemoveEmptyEntries).ToList());
            b.Property(x => x.NonConformances).HasConversion(
                v => string.Join("||", v),
                v => v.Split("||", StringSplitOptions.RemoveEmptyEntries).ToList());
        });
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var aggregates = ChangeTracker
            .Entries<AggregateRoot>()
            .Where(e => e.Entity.DomainEvents.Any())
            .Select(e => e.Entity)
            .ToList();

        var result = await base.SaveChangesAsync(cancellationToken);

        if (_dispatcher != null && aggregates.Count > 0)
        {
            foreach (var aggregate in aggregates)
            {
                var events = aggregate.DomainEvents.ToList();
                aggregate.ClearDomainEvents();
                await _dispatcher.DispatchEventsAsync(events, cancellationToken);
            }
        }

        return result;
    }
}
