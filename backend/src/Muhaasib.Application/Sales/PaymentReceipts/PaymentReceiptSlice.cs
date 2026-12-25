using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.PaymentReceipts;

public record PaymentReceiptDto(
    Guid Id,
    Guid BranchId,
    string ReceiptNumber,
    DateOnly ReceiptDate,
    Guid? CustomerPaymentId,
    Guid? CustomerAccountPaymentId,
    Guid? SaleId,
    string? InvoiceNumber,
    Guid? CustomerId,
    string CustomerName,
    string PaymentMode,
    decimal Amount,
    string? Notes,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId,
    string? OperationId);

public record IssuePaymentReceiptCommand(
    Guid? CustomerPaymentId = null,
    Guid? CustomerAccountPaymentId = null,
    string? Notes = null)
    : IRequest<PaymentReceiptDto>, IRequiresPermission, IReadCommittedWriteRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => CustomerPaymentId.HasValue
        ? $"sales.payment_receipt.sale:{CustomerPaymentId}"
        : $"sales.payment_receipt.account:{CustomerAccountPaymentId}";
    public bool IdempotencyRequired => false;
}

public sealed class IssuePaymentReceiptValidator : AbstractValidator<IssuePaymentReceiptCommand>
{
    public IssuePaymentReceiptValidator()
    {
        RuleFor(x => x)
            .Must(x => x.CustomerPaymentId.HasValue != x.CustomerAccountPaymentId.HasValue)
            .WithMessage("Specify exactly one of CustomerPaymentId or CustomerAccountPaymentId.");
        RuleFor(x => x.Notes)
            .MaximumLength(500)
            .Must(n => n is null || !n.Contains('\0'))
            .WithMessage("Notes must not exceed 500 characters or contain NUL characters.");
    }
}

public sealed class IssuePaymentReceiptHandler : IRequestHandler<IssuePaymentReceiptCommand, PaymentReceiptDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IInvoiceSequenceAllocator _sequenceAllocator;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public IssuePaymentReceiptHandler(
        IAppDbContext db,
        IAccessScope scope,
        IInvoiceSequenceAllocator sequenceAllocator,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _sequenceAllocator = sequenceAllocator;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<PaymentReceiptDto> Handle(IssuePaymentReceiptCommand request, CancellationToken ct)
    {
        // Serialize concurrent receipt issuance against the same source payment using a transaction-scoped
        // advisory lock (customer_payments and customer_account_payments are append-only so storeos_app lacks UPDATE).
        if (request.CustomerPaymentId.HasValue)
        {
            var lockKey = $"payment_receipt:{_scope.TenantId:D}:sale:{request.CustomerPaymentId.Value:D}";
            await _db.ExecuteRawSqlAsync(
                "SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))",
                new object[] { lockKey },
                ct);
            var existing = await _db.Set<PaymentReceipt>().AsNoTracking()
                .FirstOrDefaultAsync(r => r.TenantId == _scope.TenantId && r.CustomerPaymentId == request.CustomerPaymentId.Value, ct);
            if (existing is not null)
                return MapToDto(existing);
        }
        else if (request.CustomerAccountPaymentId.HasValue)
        {
            var lockKey = $"payment_receipt:{_scope.TenantId:D}:acct:{request.CustomerAccountPaymentId.Value:D}";
            await _db.ExecuteRawSqlAsync(
                "SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))",
                new object[] { lockKey },
                ct);
            var existing = await _db.Set<PaymentReceipt>().AsNoTracking()
                .FirstOrDefaultAsync(r => r.TenantId == _scope.TenantId && r.CustomerAccountPaymentId == request.CustomerAccountPaymentId.Value, ct);
            if (existing is not null)
                return MapToDto(existing);
        }

        Guid branchId;
        DateOnly receiptDate;
        Guid? saleId = null;
        string? invoiceNumber = null;
        Guid? customerId = null;
        string? customerName = null;
        string paymentMode;
        decimal amount;

        if (request.CustomerPaymentId.HasValue)
        {
            var payment = await _db.Set<CustomerPayment>().AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.CustomerPaymentId.Value && p.TenantId == _scope.TenantId, ct)
                ?? throw new DomainValidationException("payment_not_found", $"Customer payment '{request.CustomerPaymentId}' was not found.");

            var sale = await _db.Set<Sale>().AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == payment.SaleId && s.TenantId == _scope.TenantId, ct)
                ?? throw new DomainValidationException("sale_not_found", $"Sale '{payment.SaleId}' was not found.");

            branchId = sale.BranchId;
            receiptDate = payment.PaymentDate;
            saleId = sale.Id;
            invoiceNumber = sale.InvoiceNumber;
            customerId = sale.CustomerId;
            customerName = sale.CustomerName;
            paymentMode = payment.PaymentMode;
            amount = payment.Amount;
        }
        else
        {
            var acctPayment = await _db.Set<CustomerAccountPayment>().AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.CustomerAccountPaymentId!.Value && p.TenantId == _scope.TenantId, ct)
                ?? throw new DomainValidationException("payment_not_found", $"Customer account payment '{request.CustomerAccountPaymentId}' was not found.");

            if (!_scope.AllBranches && !_scope.BranchIds.Contains(acctPayment.BranchId))
            {
                throw new DomainException("forbidden", "You do not have access to issue a receipt for a payment at another branch.");
            }

            var custName = await _db.Set<Customer>().AsNoTracking()
                .Where(c => c.Id == acctPayment.CustomerId && c.TenantId == _scope.TenantId)
                .Select(c => c.Name)
                .FirstOrDefaultAsync(ct);

            branchId = acctPayment.BranchId;
            receiptDate = acctPayment.PaymentDate;
            customerId = acctPayment.CustomerId;
            customerName = custName;
            paymentMode = acctPayment.PaymentMode;
            amount = acctPayment.Amount;
        }

        if (!_scope.AllBranches && !_scope.BranchIds.Contains(branchId))
        {
            throw new DomainException("forbidden", "You do not have access to issue a receipt at this branch.");
        }

        var branchCode = await _db.Set<Branch>().AsNoTracking()
            .Where(b => b.Id == branchId && b.TenantId == _scope.TenantId)
            .Select(b => b.Code)
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainException("branch_not_found", "Branch not found.");

        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(receiptDate);
        var seriesKey = InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.PaymentReceipt, fyLabel);
        var seq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, seriesKey, ct);
        var receiptNumber = InvoiceNumberFormatter.FormatDocumentNumber(
            branchCode, DocumentSeriesCodes.PaymentReceipt, fyLabel, seq);

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        var receipt = PaymentReceipt.Create(
            _scope.TenantId,
            branchId,
            receiptNumber,
            receiptDate,
            request.CustomerPaymentId,
            request.CustomerAccountPaymentId,
            saleId,
            invoiceNumber,
            customerId,
            customerName,
            paymentMode,
            amount,
            request.Notes,
            _scope.UserId,
            _clock.UtcNow,
            deviceId,
            operationId);

        await _db.Set<PaymentReceipt>().AddAsync(receipt, ct);
        await _audit.WriteAsync(
            branchId,
            "payment_receipt.issued",
            "PaymentReceipt",
            receipt.Id.ToString(),
            new { receipt.ReceiptNumber, receipt.Amount, receipt.PaymentMode, receipt.SaleId, receipt.CustomerAccountPaymentId },
            ct);

        await _db.SaveChangesAsync(ct);
        return MapToDto(receipt);
    }

    internal static PaymentReceiptDto MapToDto(PaymentReceipt r) => new(
        r.Id,
        r.BranchId,
        r.ReceiptNumber,
        r.ReceiptDate,
        r.CustomerPaymentId,
        r.CustomerAccountPaymentId,
        r.SaleId,
        r.InvoiceNumber,
        r.CustomerId,
        r.CustomerName,
        r.PaymentMode,
        r.Amount,
        r.Notes,
        r.CreatedBy,
        r.CreatedAt,
        r.DeviceId,
        r.OperationId);
}

public record GetPaymentReceiptsQuery(
    Guid? BranchId = null,
    Guid? CustomerId = null,
    Guid? SaleId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<PaymentReceiptDto>>, IReportingRequest, IRequiresAnyPermission
{
    public IReadOnlyList<string> RequiredAnyPermissions => Muhaasib.Application.Sales.CreditNotes.GetCreditNotesQuery.SalesReadPermissions;
}

public sealed class GetPaymentReceiptsHandler : IRequestHandler<GetPaymentReceiptsQuery, PagedResult<PaymentReceiptDto>>
{
    private readonly IReportingDbContext _db;

    public GetPaymentReceiptsHandler(IReportingDbContext db) => _db = db;

    public async Task<PagedResult<PaymentReceiptDto>> Handle(GetPaymentReceiptsQuery request, CancellationToken ct)
    {
        var query = _db.Set<PaymentReceipt>().AsNoTracking();
        if (request.BranchId.HasValue) query = query.Where(r => r.BranchId == request.BranchId.Value);
        if (request.CustomerId.HasValue) query = query.Where(r => r.CustomerId == request.CustomerId.Value);
        if (request.SaleId.HasValue) query = query.Where(r => r.SaleId == request.SaleId.Value);
        if (request.FromDate.HasValue) query = query.Where(r => r.ReceiptDate >= request.FromDate.Value);
        if (request.ToDate.HasValue) query = query.Where(r => r.ReceiptDate <= request.ToDate.Value);

        var total = await query.CountAsync(ct);
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);

        var items = await query
            .OrderByDescending(r => r.ReceiptDate)
            .ThenByDescending(r => r.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new PaymentReceiptDto(
                r.Id, r.BranchId, r.ReceiptNumber, r.ReceiptDate, r.CustomerPaymentId,
                r.CustomerAccountPaymentId, r.SaleId, r.InvoiceNumber, r.CustomerId,
                r.CustomerName, r.PaymentMode, r.Amount, r.Notes, r.CreatedBy,
                r.CreatedAt, r.DeviceId, r.OperationId))
            .ToListAsync(ct);

        return new PagedResult<PaymentReceiptDto>(items, total, page, pageSize);
    }
}

public record GetPaymentReceiptByIdQuery(Guid Id) : IRequest<PaymentReceiptDto>, IRepeatableReadRequest, IRequiresAnyPermission
{
    public IReadOnlyList<string> RequiredAnyPermissions => Muhaasib.Application.Sales.CreditNotes.GetCreditNotesQuery.SalesReadPermissions;
}

public sealed class GetPaymentReceiptByIdHandler : IRequestHandler<GetPaymentReceiptByIdQuery, PaymentReceiptDto>
{
    private readonly IAppDbContext _db;

    public GetPaymentReceiptByIdHandler(IAppDbContext db) => _db = db;

    public async Task<PaymentReceiptDto> Handle(GetPaymentReceiptByIdQuery request, CancellationToken ct)
    {
        var receipt = await _db.Set<PaymentReceipt>().AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == request.Id, ct)
            ?? throw new DomainValidationException("payment_receipt_not_found", $"Payment receipt '{request.Id}' was not found.");

        return IssuePaymentReceiptHandler.MapToDto(receipt);
    }
}
