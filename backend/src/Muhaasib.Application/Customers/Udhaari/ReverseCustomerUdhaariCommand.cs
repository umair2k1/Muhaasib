using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.Udhaari;

public record ReverseCustomerUdhaariCommand(
    Guid UdhaariId,
    string Reason)
    : IRequest<CustomerUdhaariReversalDto>,
      IRequiresPermission,
      IIdempotentRequest,
      ISerializableRequest,
      IOnlineOnlyOperation
{
    public string RequiredPermission => PermissionCatalog.CustomersUdhaariManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "customers.reverse_udhaari";
    public bool IdempotencyRequired => true;
}

public class ReverseCustomerUdhaariValidator : AbstractValidator<ReverseCustomerUdhaariCommand>
{
    public ReverseCustomerUdhaariValidator()
    {
        RuleFor(x => x.UdhaariId)
            .NotEmpty()
            .WithMessage("Udhaari ID is required.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithMessage("Reversal reason is required.")
            .MaximumLength(CustomerUdhaariReversal.MaxReasonLength);
    }
}

public class ReverseCustomerUdhaariHandler
    : IRequestHandler<ReverseCustomerUdhaariCommand, CustomerUdhaariReversalDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ReverseCustomerUdhaariHandler(
        IAppDbContext db,
        IAccessScope scope,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _ledgerService = ledgerService;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<CustomerUdhaariReversalDto> Handle(
        ReverseCustomerUdhaariCommand request,
        CancellationToken ct)
    {
        CustomerPaymentAllocationHelper.ValidateAttribution(_clientContext);

        var udhaari = await _db.Set<CustomerUdhaari>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.TenantId == _scope.TenantId && u.Id == request.UdhaariId, ct)
            ?? throw new DomainValidationException("udhaari_not_found", $"Udhaari entry '{request.UdhaariId}' was not found.");

        CustomerPaymentAllocationHelper.EnsureBranchAccessible(
            _scope, udhaari.BranchId, "You do not have access to reverse udhaari for this branch.");

        var alreadyReversed = await _db.Set<CustomerUdhaariReversal>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(r => r.TenantId == _scope.TenantId && r.CustomerUdhaariId == udhaari.Id, ct);
        if (alreadyReversed)
        {
            throw new DomainValidationException(
                "udhaari_already_reversed",
                $"Udhaari '{udhaari.UdhaariNumber}' has already been reversed.");
        }

        var allocatedMap = await CustomerUdhaariPostingService.GetAllocatedTotalsByUdhaariIdsAsync(
            _db, _scope.TenantId, new[] { udhaari.Id }, ct);
        var activeAllocated = allocatedMap.GetValueOrDefault(udhaari.Id, 0m);
        if (activeAllocated > 0m)
        {
            throw new DomainValidationException(
                "udhaari_has_allocated_payments",
                $"Cannot reverse udhaari '{udhaari.UdhaariNumber}' while ₹{activeAllocated:F2} in customer payment(s) are allocated to it. Reverse the payment allocation(s) first.");
        }

        var reversalDate = _clock.BusinessDate;
        var now = _clock.UtcNow;

        if (udhaari.UdhaariType == CustomerUdhaariType.CashGiven)
        {
            await DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, udhaari.BranchId, reversalDate, ct);
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var normalizedIdem = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);

        var reversal = CustomerUdhaariReversal.Create(
            udhaari,
            reversalDate,
            request.Reason,
            _scope.UserId,
            now,
            deviceId,
            operationId,
            normalizedIdem);

        await _db.Set<CustomerUdhaariReversal>().AddAsync(reversal, ct);

        await _ledgerService.RecordManualUdhaariReversalCreditAsync(
            udhaari.CustomerId, udhaari.Id, reversal.Amount, udhaari.BranchId, reversalDate, now, reversal.Id.ToString(), ct);

        if (udhaari.UdhaariType == CustomerUdhaariType.CashGiven)
        {
            await CashHelper.RecordPaymentAccountEntryAsync(
                _db, _scope.TenantId, reversal.PaymentAccountId, udhaari.BranchId,
                isInflow: true, reversal.Amount, reversalDate,
                "CustomerUdhaariReversal", reversal.Id.ToString(), reversal.Reason,
                _scope.UserId, deviceId, operationId, now, ct);
        }

        await _audit.WriteAsync(
            udhaari.BranchId,
            "customer.udhaari_reversed",
            "CustomerUdhaariReversal",
            reversal.Id.ToString(),
            new
            {
                udhaariId = udhaari.Id,
                udhaari.UdhaariNumber,
                udhaari.CustomerId,
                udhaari.BranchId,
                udhaari.UdhaariType,
                reversal.Amount,
                reversal.ReversalDate,
                reversal.Reason,
                reversal.PaymentAccountId
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var branchName = await _db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId && b.Id == udhaari.BranchId)
            .Select(b => b.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var accountName = reversal.PaymentAccountId.HasValue
            ? await _db.Set<FinancialAccount>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.TenantId == _scope.TenantId && a.Id == reversal.PaymentAccountId.Value)
                .Select(a => a.Name)
                .FirstOrDefaultAsync(ct)
            : null;

        var userName = await _db.Set<User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId && u.Id == _scope.UserId)
            .Select(u => u.DisplayName)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        return new CustomerUdhaariReversalDto(
            reversal.Id,
            reversal.CustomerUdhaariId,
            reversal.CustomerId,
            reversal.BranchId,
            branchName,
            reversal.Amount,
            reversal.ReversalDate,
            reversal.Reason,
            reversal.PaymentAccountId,
            accountName,
            reversal.ReversedBy,
            userName,
            reversal.ReversedAt,
            reversal.DeviceId,
            reversal.OperationId);
    }
}
