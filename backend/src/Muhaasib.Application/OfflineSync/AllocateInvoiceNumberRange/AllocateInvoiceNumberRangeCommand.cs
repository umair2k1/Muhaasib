using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.OfflineSync.AllocateInvoiceNumberRange;

public record AllocateInvoiceNumberRangeCommand(
    Guid? BranchId = null,
    int? BlockSize = null,
    string? FinancialYearLabel = null,
    bool ForceNewBlock = false)
    : IRequest<InvoiceNumberRangeDto>, IRequiresPermission, IOnlineOnlyOperation, IReadCommittedWriteRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "sync.invoice_range.allocate";
    public bool IdempotencyRequired => false;
}

public class AllocateInvoiceNumberRangeValidator : AbstractValidator<AllocateInvoiceNumberRangeCommand>
{
    public AllocateInvoiceNumberRangeValidator()
    {
        RuleFor(x => x.BlockSize)
            .InclusiveBetween(1, InvoiceNumberRange.MaxBlockSize)
            .When(x => x.BlockSize.HasValue);
        RuleFor(x => x.FinancialYearLabel)
            .Matches(@"^\d{2}-\d{2}$")
            .When(x => !string.IsNullOrWhiteSpace(x.FinancialYearLabel))
            .WithMessage("Financial year label must match 'YY-YY' (e.g. '26-27').")
            .Must(fy =>
            {
                var parts = fy!.Split('-');
                return parts.Length == 2
                    && int.TryParse(parts[0], out var yy1)
                    && int.TryParse(parts[1], out var yy2)
                    && yy2 == yy1 + 1;
            })
            .When(x => !string.IsNullOrWhiteSpace(x.FinancialYearLabel) && x.FinancialYearLabel.Length == 5 && x.FinancialYearLabel[2] == '-')
            .WithMessage("Financial year label must span consecutive years (e.g. '26-27').");
    }
}

public class AllocateInvoiceNumberRangeHandler
    : IRequestHandler<AllocateInvoiceNumberRangeCommand, InvoiceNumberRangeDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInvoiceSequenceAllocator _sequenceAllocator;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public AllocateInvoiceNumberRangeHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInvoiceSequenceAllocator sequenceAllocator,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _sequenceAllocator = sequenceAllocator;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<InvoiceNumberRangeDto> Handle(AllocateInvoiceNumberRangeCommand request, CancellationToken ct)
    {
        var branchId = request.BranchId ?? _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "Select a shop before allocating an offline invoice number range.");

        await CashHelper.EnsureBranchAccessibleAsync(_db, _scope, branchId, ct);

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext)
            ?? throw new DomainValidationException("device_id_required", "An enrolled device ID is required to allocate an offline invoice number range.");

        var branch = await _db.Set<Branch>()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.Id == branchId, ct)
            ?? throw new DomainValidationException("branch_not_found", "Branch not found.");

        if (!branch.IsActive)
            throw new DomainValidationException("branch_inactive", "Cannot allocate invoice ranges for an inactive branch.");

        var fyLabel = string.IsNullOrWhiteSpace(request.FinancialYearLabel)
            ? InvoiceNumberFormatter.FinancialYearLabel(_clock.BusinessDate)
            : request.FinancialYearLabel.Trim();
        var seriesKey = $"FY{fyLabel}";

        if (!request.ForceNewBlock)
        {
            var existing = await _db.Set<InvoiceNumberRange>()
                .AsNoTracking()
                .Where(r => r.TenantId == _scope.TenantId
                    && r.BranchId == branchId
                    && r.DeviceId == deviceId
                    && r.SeriesKey == seriesKey
                    && r.Status == InvoiceNumberRangeStatus.Active
                    && r.NextSeq <= r.RangeEnd)
                .OrderBy(r => r.RangeStart)
                .FirstOrDefaultAsync(ct);

            if (existing is not null)
            {
                return MapDto(existing);
            }
        }

        var blockSize = request.BlockSize ?? InvoiceNumberRange.DefaultBlockSize;
        var block = await _sequenceAllocator.AllocateBlockAsync(_scope.TenantId, branchId, seriesKey, blockSize, ct);
        var now = _clock.UtcNow;

        var range = InvoiceNumberRange.Allocate(
            _scope.TenantId,
            branchId,
            deviceId,
            seriesKey,
            branch.Code,
            fyLabel,
            block.RangeStart,
            block.RangeEnd,
            _scope.UserId,
            now);

        await _db.Set<InvoiceNumberRange>().AddAsync(range, ct);
        await _audit.WriteAsync(
            branchId,
            "sync.invoice_range.allocated",
            "InvoiceNumberRange",
            range.Id.ToString(),
            new
            {
                deviceId,
                seriesKey,
                range.RangeStart,
                range.RangeEnd,
                blockSize
            },
            ct);

        await _db.SaveChangesAsync(ct);
        return MapDto(range);
    }

    internal static InvoiceNumberRangeDto MapDto(InvoiceNumberRange r) => new(
        r.Id,
        r.BranchId,
        r.DeviceId,
        r.SeriesKey,
        r.BranchCode,
        r.FinancialYearLabel,
        r.RangeStart,
        r.RangeEnd,
        r.NextSeq,
        r.RemainingCount,
        r.Status,
        r.AllocatedByUserId,
        r.AllocatedAt,
        r.UpdatedAt);
}
