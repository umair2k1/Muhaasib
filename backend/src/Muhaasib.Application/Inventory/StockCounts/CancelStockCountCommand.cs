using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.StockCounts;

public record CancelStockCountCommand(Guid SessionId, string Reason)
    : IRequest<StockCountSessionDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:adjustments";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.counts.cancel:{SessionId}";
    public bool IdempotencyRequired => true;
}

public class CancelStockCountValidator : AbstractValidator<CancelStockCountCommand>
{
    public CancelStockCountValidator()
    {
        RuleFor(x => x.SessionId)
            .NotEmpty().WithMessage("Session ID is required.");
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Cancellation reason is required.")
            .MaximumLength(500).WithMessage("Cancellation reason cannot exceed 500 characters.")
            .Must(r => r is null || !r.Contains('\0')).WithMessage("Cancellation reason cannot contain NUL characters.");
    }
}

public class CancelStockCountHandler : IRequestHandler<CancelStockCountCommand, StockCountSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;

    public CancelStockCountHandler(
        IAppDbContext db,
        IAccessScope scope,
        IAuditWriter audit,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
        _clock = clock;
    }

    public async Task<StockCountSessionDto> Handle(CancelStockCountCommand request, CancellationToken ct)
    {
        var session = await _db.Set<StockCountSession>()
            .Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("stock_count_not_found", "Stock count session not found.");

        session.Cancel(_scope.UserId, _clock.UtcNow, request.Reason);

        await _audit.WriteAsync(
            session.BranchId,
            "inventory.stock_count_cancelled",
            "StockCountSession",
            session.Id.ToString(),
            new { session.CountNumber, request.Reason },
            ct);

        await _db.SaveChangesAsync(ct);

        return await StockCountLoader.BuildSessionDtoAsync(_db, _scope.TenantId, session, ct);
    }
}
