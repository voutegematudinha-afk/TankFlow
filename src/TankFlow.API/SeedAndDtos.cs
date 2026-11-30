using Microsoft.EntityFrameworkCore;
using TankFlow.Domain.Materials;
using TankFlow.Domain.Production;
using TankFlow.Domain.Welding;
using TankFlow.Infrastructure.Persistence;


public record WpsCreateDto(string WpsNumber, string Title, string Process, string BaseMaterialGroup,
    string FillerMaterial, string ThicknessRange, string Position);

public record WelderCreateDto(string WelderId, string WelderName, string Process, string Position,
    string MaterialGroup, string ThicknessRange, DateTime QualificationDate, DateTime ExpiryDate, string? CertificateNumber);

public record MaterialLotCreateDto(Guid MaterialId, string LotNumber, string HeatNumber, decimal Quantity, string? SupplierName);

public static class DatabaseSeed
{
    public static async Task SeedAsync(TankFlowDbContext db)
    {
        if (await db.WorkCenters.AnyAsync()) return;

        db.WorkCenters.AddRange(
            WorkCenter.Create("CALANDRA", "Calandra de Chapas", "Conformação", 16, 2),
            WorkCenter.Create("SOLDA-LONG", "Cabine Solda Longitudinal", "Solda", 24, 3),
            WorkCenter.Create("SOLDA-CIRC", "Cabine Solda Circunferencial", "Solda", 24, 3),
            WorkCenter.Create("MONTAGEM", "Área de Montagem", "Montagem", 16, 4),
            WorkCenter.Create("NDT", "Ensaios Não Destrutivos", "Qualidade", 8, 2),
            WorkCenter.Create("TESTE-HIDRO", "Área de Teste Hidrostático", "Testes", 8, 1),
            WorkCenter.Create("PINTURA", "Cabine de Pintura", "Acabamento", 16, 2)
        );

        var plate = Material.Create("CH-A516-70", "Chapa ASTM A516 Gr.70", MaterialType.Plate, "ASTM A516", "70", "kg", 7.85m);
        var inox = Material.Create("CH-304", "Chapa Inox 304", MaterialType.Plate, "ASTM A240", "304", "kg", 8.0m);
        db.Materials.AddRange(plate, inox);
        await db.SaveChangesAsync();

        db.MaterialLots.AddRange(
            MaterialLot.Create(plate.Id, "LOTE-2026-001", "HEAT-A516-88421", 12500, "Usina Exemplo"),
            MaterialLot.Create(inox.Id, "LOTE-2026-002", "HEAT-304-11209", 8200, "Aperam")
        );

        var wps = Wps.Create("WPS-001", "Solda longitudinal chapas A516", "SMAW", "P1", "E7018", "6-50mm", "1G");
        db.WpsList.Add(wps);

        db.WelderQualifications.AddRange(
            WelderQualification.Create("SOLD-001", "João Silva", "SMAW", "1G/2G/3G", "P1", "3-50mm",
                DateTime.UtcNow.AddMonths(-6), DateTime.UtcNow.AddMonths(6), "CERT-2025-001"),
            WelderQualification.Create("SOLD-002", "Carlos Souza", "GMAW", "1G/2G", "P1/P8", "3-40mm",
                DateTime.UtcNow.AddMonths(-3), DateTime.UtcNow.AddMonths(9), "CERT-2025-002")
        );

        await db.SaveChangesAsync();
    }
}
