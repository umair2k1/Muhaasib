using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Cash;

public record OpenDailyCashSessionCommand(
    Guid BranchId,
    decimal OpeningCash,
    DateOnly? BusinessDate = null,
    string? Notes = null)
    : IRequest<DailyCashSessionDto>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "cash.sessions.open";
    public bool IdempotencyRequired => true;
}

public class OpenDailyCashSessionValidator : AbstractValidator<OpenDailyCashSessionCommand>
{
    public OpenDailyCashSessionValidator()
    {
        RuleFor(x => x.BranchId).NotEmpty();
        RuleFor(x => x.OpeningCash).GreaterThanOrEqualTo(0m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("Opening cash must be non-negative with at most 2 decimal places.");
        RuleFor(x => x.Notes).MaximumLength(CashLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class OpenDailyCashSessionHandler : IRequestHandler<OpenDailyCashSessionCommand, DailyCashSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public OpenDailyCashSessionHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<DailyCashSessionDto> Handle(OpenDailyCashSessionCommand request, CancellationToken ct)
    {
        var deviceId = CashHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        await CashHelper.EnsureBranchAccessibleAsync(_db, _scope, request.BranchId, ct);
        var branch = await CashHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, request.BranchId, requireActive: true, requireCashBalance: true, ct);

        var businessDate = request.BusinessDate ?? _clock.BusinessDate;

        var existing = await _db.Set<DailyCashSession>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(s => s.TenantId == _scope.TenantId
                && s.BranchId == branch.Id
                && s.BusinessDate == businessDate, ct);
        if (existing)
        {
            throw new DomainValidationException(
                "cash_session_already_exists",
                $"A daily cash session already exists for {branch.Name} on {businessDate:yyyy-MM-dd}.");
        }

        var now = _clock.UtcNow;
        var session = DailyCashSession.Open(
            _scope.TenantId,
            branch.Id,
            businessDate,
            request.OpeningCash,
            _scope.UserId,
            now,
            request.Notes,
            deviceId);

        await CashHelper.EnsureShopCashAccountAsync(_db, _scope.TenantId, branch, _scope.UserId, now, deviceId, ct);
        await _db.Set<DailyCashSession>().AddAsync(session, ct);
        await _db.Set<DailyCashSessionEvent>().AddAsync(
            DailyCashSessionEvent.Create(session, DailyCashSessionEventType.Opened, _scope.UserId, now, request.Notes, deviceId, operationId),
            ct);

        await _audit.WriteAsync(
            branch.Id,
            "cash.day_opened",
            "DailyCashSession",
            session.Id.ToString(),
            new { session.BranchId, session.BusinessDate, session.OpeningCash },
            ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (CashHelper.IsUniqueViolation(ex, "ux_daily_cash_sessions_tenant_branch_date"))
        {
            throw new DomainValidationException(
                "cash_session_already_exists",
                $"A daily cash session already exists for {branch.Name} on {businessDate:yyyy-MM-dd}.");
        }

        return CashHelper.MapSessionDto(session, branch.Name);
    }
}

public record SubmitDailyCashClosingCommand(
    Guid SessionId,
    decimal CountedClosingCash,
    string? DiscrepancyReason = null,
    uint? ExpectedRowVersion = null)
    : IRequest<DailyCashSessionDto>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"cash.sessions.submit:{SessionId}";
    public bool IdempotencyRequired => true;
}

public class SubmitDailyCashClosingValidator : AbstractValidator<SubmitDailyCashClosingCommand>
{
    public SubmitDailyCashClosingValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
        RuleFor(x => x.CountedClosingCash).GreaterThanOrEqualTo(0m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("Counted closing cash must be non-negative with at most 2 decimal places.");
        RuleFor(x => x.DiscrepancyReason).MaximumLength(CashLimits.MaxReasonLength).When(x => x.DiscrepancyReason is not null);
    }
}

public class SubmitDailyCashClosingHandler : IRequestHandler<SubmitDailyCashClosingCommand, DailyCashSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public SubmitDailyCashClosingHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<DailyCashSessionDto> Handle(SubmitDailyCashClosingCommand request, CancellationToken ct)
    {
        var deviceId = CashHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        var session = await _db.Set<DailyCashSession>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("cash_session_not_found", $"Daily cash session '{request.SessionId}' was not found.");

        await CashHelper.EnsureBranchAccessibleAsync(_db, _scope, session.BranchId, ct);
        if (request.ExpectedRowVersion.HasValue && session.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("cash_session_stale_state", "Daily cash session was modified concurrently. Reload and retry.");

        var branch = await CashHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, session.BranchId, requireActive: false, requireCashBalance: true, ct);

        var summary = await DayEndCashCalculator.ComputeCashSummaryAsync(
            _db, _scope.TenantId, session.BranchId, session.BusinessDate, session.OpeningCash, ct);

        var now = _clock.UtcNow;
        session.SubmitClosing(
            summary.ExpectedClosingCash,
            request.CountedClosingCash,
            request.DiscrepancyReason,
            _scope.UserId,
            now,
            deviceId);

        await _db.Set<DailyCashSessionEvent>().AddAsync(
            DailyCashSessionEvent.Create(
                session,
                DailyCashSessionEventType.ClosingSubmitted,
                _scope.UserId,
                now,
                session.DiscrepancyReason,
                deviceId,
                operationId),
            ct);

        await _audit.WriteAsync(
            session.BranchId,
            session.Status == DailyCashSessionStatus.Closed ? "cash.day_closed_matched" : "cash.day_closing_pending_approval",
            "DailyCashSession",
            session.Id.ToString(),
            new
            {
                session.BusinessDate,
                session.Status,
                session.OpeningCash,
                session.ExpectedClosingCash,
                session.CountedClosingCash,
                session.DiscrepancyAmount,
                session.DiscrepancyReason
            },
            ct);

        await _db.SaveChangesAsync(ct);

        return CashHelper.MapSessionDto(session, branch.Name);
    }
}

public record ApproveDailyCashClosingCommand(
    Guid SessionId,
    string? Notes = null,
    uint? ExpectedRowVersion = null)
    : IRequest<DailyCashSessionDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"cash.sessions.approve:{SessionId}";
    public bool IdempotencyRequired => true;
}

public class ApproveDailyCashClosingValidator : AbstractValidator<ApproveDailyCashClosingCommand>
{
    public ApproveDailyCashClosingValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
        RuleFor(x => x.ExpectedRowVersion)
            .NotNull()
            .WithErrorCode("expected_row_version_required")
            .WithMessage("ExpectedRowVersion is required to bind approval to the reviewed pending submission.");
        RuleFor(x => x.Notes).MaximumLength(CashLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class ApproveDailyCashClosingHandler : IRequestHandler<ApproveDailyCashClosingCommand, DailyCashSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ApproveDailyCashClosingHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<DailyCashSessionDto> Handle(ApproveDailyCashClosingCommand request, CancellationToken ct)
    {
        CashHelper.EnsureOnlineOnly(_clientContext, "Approving a daily cash closing");
        var deviceId = CashHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        var session = await _db.Set<DailyCashSession>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("cash_session_not_found", $"Daily cash session '{request.SessionId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && session.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("cash_session_stale_state", "Daily cash session was modified concurrently. Reload and retry.");

        var branch = await CashHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, session.BranchId, requireActive: false, requireCashBalance: true, ct);

        var currentSummary = await DayEndCashCalculator.ComputeCashSummaryAsync(
            _db, _scope.TenantId, session.BranchId, session.BusinessDate, session.OpeningCash, ct);

        var now = _clock.UtcNow;
        session.ApproveClosing(currentSummary.ExpectedClosingCash, _scope.UserId, now, request.Notes, deviceId);

        await _db.Set<DailyCashSessionEvent>().AddAsync(
            DailyCashSessionEvent.Create(
                session,
                DailyCashSessionEventType.ClosingApproved,
                _scope.UserId,
                now,
                session.ApprovalNotes ?? session.DiscrepancyReason,
                deviceId,
                operationId),
            ct);

        await _audit.WriteAsync(
            session.BranchId,
            "cash.day_closing_approved",
            "DailyCashSession",
            session.Id.ToString(),
            new
            {
                session.BusinessDate,
                session.ExpectedClosingCash,
                session.CountedClosingCash,
                session.DiscrepancyAmount,
                session.DiscrepancyReason,
                session.ApprovalNotes
            },
            ct);

        await _db.SaveChangesAsync(ct);

        return CashHelper.MapSessionDto(session, branch.Name);
    }
}

public record RejectDailyCashClosingCommand(
    Guid SessionId,
    string Reason,
    uint? ExpectedRowVersion = null)
    : IRequest<DailyCashSessionDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"cash.sessions.reject:{SessionId}";
    public bool IdempotencyRequired => true;
}

public class RejectDailyCashClosingValidator : AbstractValidator<RejectDailyCashClosingCommand>
{
    public RejectDailyCashClosingValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(CashLimits.MaxReasonLength);
    }
}

public class RejectDailyCashClosingHandler : IRequestHandler<RejectDailyCashClosingCommand, DailyCashSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RejectDailyCashClosingHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<DailyCashSessionDto> Handle(RejectDailyCashClosingCommand request, CancellationToken ct)
    {
        CashHelper.EnsureOnlineOnly(_clientContext, "Rejecting a daily cash closing");
        var deviceId = CashHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        var session = await _db.Set<DailyCashSession>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("cash_session_not_found", $"Daily cash session '{request.SessionId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && session.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("cash_session_stale_state", "Daily cash session was modified concurrently. Reload and retry.");

        var branch = await CashHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, session.BranchId, requireActive: false, requireCashBalance: true, ct);

        var now = _clock.UtcNow;
        session.RejectClosing(_scope.UserId, now, request.Reason, deviceId);

        await _db.Set<DailyCashSessionEvent>().AddAsync(
            DailyCashSessionEvent.Create(
                session,
                DailyCashSessionEventType.ClosingRejected,
                _scope.UserId,
                now,
                session.ApprovalNotes,
                deviceId,
                operationId),
            ct);

        await _audit.WriteAsync(
            session.BranchId,
            "cash.day_closing_rejected",
            "DailyCashSession",
            session.Id.ToString(),
            new { session.BusinessDate, reason = session.ApprovalNotes },
            ct);

        await _db.SaveChangesAsync(ct);

        return CashHelper.MapSessionDto(session, branch.Name);
    }
}

public record ReopenDailyCashSessionCommand(
    Guid SessionId,
    string Reason,
    uint? ExpectedRowVersion = null)
    : IRequest<DailyCashSessionDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"cash.sessions.reopen:{SessionId}";
    public bool IdempotencyRequired => true;
}

public class ReopenDailyCashSessionValidator : AbstractValidator<ReopenDailyCashSessionCommand>
{
    public ReopenDailyCashSessionValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(CashLimits.MaxReasonLength);
    }
}

public class ReopenDailyCashSessionHandler : IRequestHandler<ReopenDailyCashSessionCommand, DailyCashSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ReopenDailyCashSessionHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<DailyCashSessionDto> Handle(ReopenDailyCashSessionCommand request, CancellationToken ct)
    {
        CashHelper.EnsureOnlineOnly(_clientContext, "Reopening a closed shop day");
        var deviceId = CashHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        var session = await _db.Set<DailyCashSession>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("cash_session_not_found", $"Daily cash session '{request.SessionId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && session.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("cash_session_stale_state", "Daily cash session was modified concurrently. Reload and retry.");

        var branch = await CashHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, session.BranchId, requireActive: false, requireCashBalance: true, ct);

        var now = _clock.UtcNow;
        session.Reopen(_scope.UserId, now, request.Reason, deviceId);

        await _db.Set<DailyCashSessionEvent>().AddAsync(
            DailyCashSessionEvent.Create(
                session,
                DailyCashSessionEventType.DayReopened,
                _scope.UserId,
                now,
                session.LastReopenReason,
                deviceId,
                operationId),
            ct);

        await _audit.WriteAsync(
            session.BranchId,
            "cash.day_reopened",
            "DailyCashSession",
            session.Id.ToString(),
            new { session.BusinessDate, session.ReopenCount, reason = session.LastReopenReason },
            ct);

        await _db.SaveChangesAsync(ct);

        return CashHelper.MapSessionDto(session, branch.Name);
    }
}
