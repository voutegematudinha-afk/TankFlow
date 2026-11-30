using MediatR;
using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Domain.Quality;

namespace TankFlow.Application.Quality.Commands;

public record DisposeNcrCommand(Guid NcrId, DispositionType Disposition, string Notes, string User) : IRequest;
public record AddCapaCommand(Guid NcrId, string Description, string Responsible, DateTime DueDate) : IRequest<Guid>;
public record CloseNcrCommand(Guid NcrId, string User) : IRequest;

public class DisposeNcrHandler : IRequestHandler<DisposeNcrCommand>
{
    private readonly IApplicationDbContext _context;
    public DisposeNcrHandler(IApplicationDbContext context) => _context = context;

    public async Task Handle(DisposeNcrCommand request, CancellationToken ct)
    {
        var ncr = await _context.NonConformances.FirstOrDefaultAsync(x => x.Id == request.NcrId, ct)
            ?? throw new InvalidOperationException("NCR not found");

        ncr.SetDisposition(request.Disposition, request.Notes, request.User);
        await _context.SaveChangesAsync(ct);
    }
}

public class AddCapaHandler : IRequestHandler<AddCapaCommand, Guid>
{
    private readonly IApplicationDbContext _context;
    public AddCapaHandler(IApplicationDbContext context) => _context = context;

    public async Task<Guid> Handle(AddCapaCommand request, CancellationToken ct)
    {
        var ncr = await _context.NonConformances.FirstOrDefaultAsync(x => x.Id == request.NcrId, ct)
            ?? throw new InvalidOperationException("NCR not found");

        ncr.AddCorrectiveAction(request.Description, request.Responsible, request.DueDate, "SYSTEM");
        await _context.SaveChangesAsync(ct);

        return ncr.Actions.Last().Id;
    }
}

public class CloseNcrHandler : IRequestHandler<CloseNcrCommand>
{
    private readonly IApplicationDbContext _context;
    public CloseNcrHandler(IApplicationDbContext context) => _context = context;

    public async Task Handle(CloseNcrCommand request, CancellationToken ct)
    {
        var ncr = await _context.NonConformances.FirstOrDefaultAsync(x => x.Id == request.NcrId, ct)
            ?? throw new InvalidOperationException("NCR not found");

        ncr.Close(request.User);
        await _context.SaveChangesAsync(ct);
    }
}
