using MediatR;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Production;

namespace TankFlow.Application.Production.Commands;

public record CreateProductionOrderCommand(
    string OrderNumber,
    Guid ProductId,
    string ProductCode,
    string ProductDescription,
    int Quantity,
    string? CustomerName = null) : IRequest<Guid>;

public class CreateProductionOrderHandler : IRequestHandler<CreateProductionOrderCommand, Guid>
{
    private readonly IApplicationDbContext _context;

    public CreateProductionOrderHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<Guid> Handle(CreateProductionOrderCommand request, CancellationToken cancellationToken)
    {
        var order = ProductionOrder.Create(
            request.OrderNumber,
            request.ProductId,
            request.ProductCode,
            request.ProductDescription,
            request.Quantity,
            customerName: request.CustomerName);

        // Roteiro típico de um tanque
        order.AddOperation("10", "CALANDRA", "Calandrar costado", 4.5m);
        order.AddOperation("20", "SOLDA-LONG", "Solda longitudinal", 8.0m, requiresInspection: true, inspectionType: "Visual + LP");
        order.AddOperation("30", "SOLDA-CIRC", "Solda circunferencial", 12.0m, requiresInspection: true, inspectionType: "Visual + US");
        order.AddOperation("40", "MONTAGEM", "Montagem de bocais e flanges", 6.0m);
        order.AddOperation("50", "TESTE-HIDRO", "Teste hidrostático", 3.0m, requiresInspection: true, inspectionType: "Hydrostatic");
        order.AddOperation("60", "PINTURA", "Pintura e acabamento", 5.0m);

        _context.ProductionOrders.Add(order);
        await _context.SaveChangesAsync(cancellationToken);

        return order.Id;
    }
}
