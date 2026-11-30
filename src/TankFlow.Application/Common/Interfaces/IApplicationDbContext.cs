using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TankFlow.Domain.Materials;
using TankFlow.Domain.Production;
using TankFlow.Domain.Quality;
using TankFlow.Domain.Welding;

namespace TankFlow.Application.Common.Interfaces;

public interface IApplicationDbContext
{
    DbSet<ProductionOrder> ProductionOrders { get; }
    DbSet<Inspection> Inspections { get; }
    DbSet<WorkCenter> WorkCenters { get; }
    DbSet<Wps> WpsList { get; }
    DbSet<Pqr> Pqrs { get; }
    DbSet<WelderQualification> WelderQualifications { get; }
    DbSet<Material> Materials { get; }
    DbSet<MaterialLot> MaterialLots { get; }
    DbSet<MaterialCertificate> MaterialCertificates { get; }
    DbSet<Domain.Quality.DataBook> DataBooks { get; }

    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
