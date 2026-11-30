using MediatR;
using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Production;

namespace TankFlow.Application.Production.Commands;

public record StartOperationCommand(Guid ProductionOrderId, Guid OperationId, string OperatorId) : IRequest;
public record CompleteOperationCommand(Guid ProductionOrderId, Guid OperationId, decimal ActualHours) : IRequest;
public record IssueMaterialCommand(Guid ProductionOrderId, Guid MaterialLotId, string HeatNumber, decimal Quantity) : IRequest;
public record CompleteProductionOrderCommand(Guid ProductionOrderId) : IRequest;

public class StartOperationHandler : IRequestHandler<StartOperationCommand>
{
    private readonly IApplicationDbContext _context;
    public StartOperationHandler(IApplicationDbContext context) => _context = context;

    public async Task Handle(StartOperationCommand request, CancellationToken ct)
    {
        var order = await _context.ProductionOrders.FirstOrDefaultAsync(x => x.Id == request.ProductionOrderId, ct)
            ?? throw new InvalidOperationException("Production Order not found");

        order.StartOperation(request.OperationId, request.OperatorId, request.OperatorId);
        await _context.SaveChangesAsync(ct);
    }
}

public class CompleteOperationHandler : IRequestHandler<CompleteOperationCommand>
{
    private readonly IApplicationDbContext _context;
    public CompleteOperationHandler(IApplicationDbContext context) => _context = context;

    public async Task Handle(CompleteOperationCommand request, CancellationToken ct)
    {
        var order = await _context.ProductionOrders.FirstOrDefaultAsync(x => x.Id == request.ProductionOrderId, ct)
            ?? throw new InvalidOperationException("Production Order not found");

        order.CompleteOperation(request.OperationId, request.ActualHours, "SYSTEM");
        await _context.SaveChangesAsync(ct);
    }
}

public class IssueMaterialHandler : IRequestHandler<IssueMaterialCommand>
{
    private readonly IApplicationDbContext _context;
    public IssueMaterialHandler(IApplicationDbContext context) => _context = context;

    public async Task Handle(IssueMaterialCommand request, CancellationToken ct)
    {
        var order = await _context.ProductionOrders.FirstOrDefaultAsync(x => x.Id == request.ProductionOrderId, ct)
            ?? throw new InvalidOperationException("Production Order not found");

        order.IssueMaterial(request.MaterialLotId, request.HeatNumber, request.Quantity, "SYSTEM");
        await _context.SaveChangesAsync(ct);
    }
}

public class CompleteProductionOrderHandler : IRequestHandler<CompleteProductionOrderCommand>
{
    private readonly IApplicationDbContext _context;
    public CompleteProductionOrderHandler(IApplicationDbContext context) => _context = context;

    public async Task Handle(CompleteProductionOrderCommand request, CancellationToken ct)
    {
        var order = await _context.ProductionOrders.FirstOrDefaultAsync(x => x.Id == request.ProductionOrderId, ct)
            ?? throw new InvalidOperationException("Production Order not found");

        order.Complete("SYSTEM");
        await _context.SaveChangesAsync(ct);
    }
}
