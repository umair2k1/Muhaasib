using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Purchasing.ReclassifyPurchaseInvoice;

public record ReclassifyPurchaseInvoiceCommand(
    Guid PurchaseInvoiceId,
    string SupplierInvoiceNo,
    string Reason,
    uint? ExpectedRowVersion = null,
    string? DuplicateOverrideReason = null)
    : IRequest<PurchaseInvoiceDto>, IRequiresPermission, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"purchases.reclassify_invoice:{PurchaseInvoiceId}";
    public bool IdempotencyRequired => false;
}

public class ReclassifyPurchaseInvoiceValidator : AbstractValidator<ReclassifyPurchaseInvoiceCommand>
{
    public ReclassifyPurchaseInvoiceValidator()
    {
        RuleFor(x => x.PurchaseInvoiceId)
            .NotEmpty().WithMessage("PurchaseInvoiceId is required.");

        RuleFor(x => x.SupplierInvoiceNo)
            .NotEmpty()
            .WithErrorCode("supplier_invoice_no_required")
            .WithMessage("Supplier invoice number is required to reclassify a purchase invoice to INVOICED.")
            .Must(s => s is null || (!s.Contains('\0') && s.Trim().Length <= 100))
            .WithErrorCode("invalid_supplier_invoice_no")
            .WithMessage("Supplier invoice number cannot contain NUL characters or exceed 100 characters.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithErrorCode("reclassification_reason_required")
            .WithMessage("Reason is required when reclassifying a purchase invoice.")
            .MaximumLength(500)
            .WithErrorCode("invalid_reclassification_reason")
            .WithMessage("Reclassification reason cannot exceed 500 characters.")
            .Must(s => s is null || !s.Contains('\0'))
            .WithErrorCode("invalid_reclassification_reason")
            .WithMessage("Reclassification reason cannot contain NUL characters.");

        RuleFor(x => x.DuplicateOverrideReason)
            .Must(s => s is null || (!s.Contains('\0') && s.Trim().Length <= 500))
            .WithErrorCode("invalid_duplicate_override_reason")
            .WithMessage("Duplicate override reason cannot contain NUL characters or exceed 500 characters.");
    }
}

public class ReclassifyPurchaseInvoiceHandler : IRequestHandler<ReclassifyPurchaseInvoiceCommand, PurchaseInvoiceDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public ReclassifyPurchaseInvoiceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
    }

    public async Task<PurchaseInvoiceDto> Handle(ReclassifyPurchaseInvoiceCommand request, CancellationToken ct)
    {
        var invoice = await _db.Set<PurchaseInvoice>()
            .Include(pi => pi.Lines)
            .FirstOrDefaultAsync(pi => pi.TenantId == _scope.TenantId && pi.Id == request.PurchaseInvoiceId, ct)
            ?? throw new DomainException("purchase_invoice_not_found", $"Purchase invoice '{request.PurchaseInvoiceId}' was not found.");

        await EnsureLiveBranchPermissionAsync(_db, _scope, invoice.BranchId, ct);

        if (request.ExpectedRowVersion.HasValue && invoice.RowVersion != request.ExpectedRowVersion.Value)
        {
            throw new DomainValidationException(
                "purchase_stale_state",
                "This purchase invoice was modified since you opened it. Please reload and try again.");
        }

        if (string.Equals(invoice.DocumentClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "purchase_already_invoiced",
                "This purchase invoice is already classified as INVOICED.");
        }

        var trimmedInvoiceNo = PurchaseInvoiceAllocator.TrimSupplierInvoiceNo(request.SupplierInvoiceNo)
            ?? throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required when reclassifying an UNBILLED purchase invoice to INVOICED.");
        var normalizedInvoiceNo = PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo(trimmedInvoiceNo)!;
        var now = _clock.UtcNow;

        Guid? matchedDuplicateId = null;
        Guid? overrideUserId = null;
        DateTimeOffset? overrideAt = null;
        string? overrideReason = null;

        if (invoice.SupplierId.HasValue)
        {
            var dup = await PurchaseInvoicePostingService.ResolveDuplicateHandlingAsync(
                _db,
                _scope,
                invoice.SupplierId.Value,
                trimmedInvoiceNo,
                normalizedInvoiceNo,
                invoice.FinancialYear,
                request.DuplicateOverrideReason,
                invoice.ImportBatchId,
                excludeInvoiceId: invoice.Id,
                now,
                ct);
            matchedDuplicateId = dup.MatchedDuplicateId;
            overrideUserId = dup.OverrideUserId;
            overrideAt = dup.OverrideAt;
            overrideReason = dup.OverrideReason;
        }

        var previousClassification = invoice.DocumentClassification;
        var previousInvoiceNo = invoice.SupplierInvoiceNo;

        invoice.ReclassifyToInvoiced(
            trimmedInvoiceNo,
            _scope.UserId,
            now,
            request.Reason,
            overrideUserId,
            overrideAt,
            overrideReason);

        await _audit.WriteAsync(
            branchId: invoice.BranchId,
            action: "purchase_invoice.document_reclassified",
            entityType: "PurchaseInvoice",
            entityId: invoice.Id.ToString(),
            changes: new
            {
                PreviousClassification = previousClassification,
                NewClassification = invoice.DocumentClassification,
                PreviousSupplierInvoiceNo = previousInvoiceNo,
                NewSupplierInvoiceNo = invoice.SupplierInvoiceNo,
                LineCount = invoice.Lines.Count,
                ReclassifiedByUserId = _scope.UserId,
                invoice.ReclassifiedAt,
                Reason = invoice.ReclassificationReason
            },
            ct: ct);

        if (matchedDuplicateId.HasValue && overrideUserId.HasValue)
        {
            await _audit.WriteAsync(
                branchId: invoice.BranchId,
                action: "purchase_invoice.duplicate_override",
                entityType: "PurchaseInvoice",
                entityId: invoice.Id.ToString(),
                changes: new
                {
                    MatchedDuplicateInvoiceId = matchedDuplicateId.Value,
                    invoice.SupplierId,
                    invoice.SupplierInvoiceNo,
                    invoice.NormalizedSupplierInvoiceNo,
                    invoice.FinancialYear,
                    OverrideByUserId = overrideUserId.Value,
                    OverrideAt = overrideAt,
                    OverrideReason = overrideReason,
                    Source = "reclassify_document"
                },
                ct: ct);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainValidationException(
                "purchase_stale_state",
                "This purchase invoice was modified concurrently. Please reload and try again.");
        }
        catch (DbUpdateException ex) when (ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_purchase_invoices_supplier_invoice_fy"))
        {
            throw new DomainException(
                "duplicate_supplier_invoice",
                $"Supplier invoice '{trimmedInvoiceNo}' already exists for this supplier in financial year {invoice.FinancialYear}.");
        }

        return await PurchaseInvoicePostingService.LoadInvoiceDtoAsync(_db, _scope.TenantId, invoice, ct: ct);
    }

    internal static async Task EnsureLiveBranchPermissionAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid branchId,
        CancellationToken ct)
    {
        if (!scope.HasBranchAccess(branchId))
            throw new DomainException("forbidden", "You do not have access to this purchase invoice's location.");

        var assignedRoles = await (
            from a in db.Set<UserRoleAssignment>().IgnoreQueryFilters()
            join r in db.Set<Role>().IgnoreQueryFilters() on a.RoleId equals r.Id
            join b in db.Set<Branch>().IgnoreQueryFilters() on a.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where a.UserId == scope.UserId && r.TenantId == scope.TenantId
            select new { r.Id, r.IsOwner, BranchId = (Guid?)b.Id }
        ).Distinct().ToListAsync(ct);

        var isLiveOwner = assignedRoles.Any(r => r.IsOwner && r.BranchId == null);
        if (isLiveOwner)
            return;

        var eligibleRoleIds = assignedRoles
            .Where(r => r.BranchId == null || r.BranchId == branchId)
            .Select(r => r.Id)
            .Distinct()
            .ToList();

        var hasPermissionForBranch = eligibleRoleIds.Count > 0 && await db.Set<RolePermission>().IgnoreQueryFilters()
            .AnyAsync(rp => eligibleRoleIds.Contains(rp.RoleId)
                && rp.PermissionCode == PermissionCatalog.PurchasesManage, ct);

        if (!hasPermissionForBranch)
        {
            throw new DomainException(
                "forbidden",
                $"Missing required permission '{PermissionCatalog.PurchasesManage}' for this purchase invoice's location.");
        }
    }
}
