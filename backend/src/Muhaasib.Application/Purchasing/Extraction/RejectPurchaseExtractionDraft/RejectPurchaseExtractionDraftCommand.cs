using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Purchasing.Extraction.RejectPurchaseExtractionDraft;

public sealed record RejectPurchaseExtractionDraftCommand(
    Guid DraftId,
    string Reason,
    uint? ExpectedRowVersion = null)
    : IRequest<PurchaseExtractionDraftDto>, IRequiresPermission, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "purchases.extraction_drafts.reject";
    public bool IdempotencyRequired => false;
}

public sealed class RejectPurchaseExtractionDraftValidator : AbstractValidator<RejectPurchaseExtractionDraftCommand>
{
    public RejectPurchaseExtractionDraftValidator()
    {
        RuleFor(x => x.DraftId).NotEmpty();
        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithErrorCode("extraction_rejection_reason_required")
            .WithMessage("A rejection reason is required.")
            .MaximumLength(PurchaseExtractionDraft.MaxRejectionReasonLength);
    }
}

public sealed class RejectPurchaseExtractionDraftHandler
    : IRequestHandler<RejectPurchaseExtractionDraftCommand, PurchaseExtractionDraftDto>
{
    private readonly IAppDbContext _db;
    private readonly IInvoiceOcrModuleGate _gate;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public RejectPurchaseExtractionDraftHandler(
        IAppDbContext db,
        IInvoiceOcrModuleGate gate,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _gate = gate;
        _scope = scope;
        _clientContext = clientContext;
        _clock = clock;
        _audit = audit;
    }

    public async Task<PurchaseExtractionDraftDto> Handle(RejectPurchaseExtractionDraftCommand request, CancellationToken ct)
    {
        await _gate.EnsureEnabledAsync(ct);

        var draft = await _db.Set<PurchaseExtractionDraft>()
            .FirstOrDefaultAsync(d => d.TenantId == _scope.TenantId && d.Id == request.DraftId, ct)
            ?? throw new DomainException("extraction_draft_not_found", $"Extraction draft '{request.DraftId}' was not found.");

        if (!_scope.HasBranchAccess(draft.BranchId))
            throw new DomainException("forbidden", "You do not have access to this branch's extraction drafts.");

        if (request.ExpectedRowVersion.HasValue && draft.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainException("extraction_draft_stale_state", "This extraction draft was modified elsewhere. Reload and try again.");

        var attachment = await _db.Set<DocumentAttachment>().AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == draft.SourceAttachmentId, ct)
            ?? throw new DomainException("extraction_source_attachment_missing", "The source document for this extraction draft could not be found.");

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        draft.Reject(_scope.UserId, deviceId, _clock.UtcNow, request.Reason);

        await _audit.WriteAsync(
            draft.BranchId,
            action: "purchase_extraction_draft.rejected",
            entityType: nameof(PurchaseExtractionDraft),
            entityId: draft.Id.ToString(),
            changes: new
            {
                draft.Status,
                draft.RejectionReason,
                draft.RejectedByDeviceId
            },
            ct: ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("extraction_draft_stale_state", "This extraction draft was modified concurrently. Reload and try again.");
        }

        return PurchaseExtractionDraftMapper.ToDto(draft, attachment);
    }
}
