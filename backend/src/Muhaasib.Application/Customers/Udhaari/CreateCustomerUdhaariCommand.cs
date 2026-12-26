using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Customers.Udhaari;

public record CreateCustomerUdhaariCommand(
    Guid? CustomerId,
    NewCustomerUdhaariInput? NewCustomer,
    Guid? BranchId,
    string UdhaariType,
    decimal Amount,
    DateOnly? EntryDate,
    DateOnly? DueDate,
    string Notes,
    string? Reference = null,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    bool ConfirmDuplicatePhone = false)
    : IRequest<CreateCustomerUdhaariResult>,
      IRequiresPermission,
      IIdempotentRequest,
      ISerializableRequest,
      IOnlineOnlyOperation
{
    public string RequiredPermission => PermissionCatalog.CustomersUdhaariManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "customers.create_udhaari";
    public bool IdempotencyRequired => true;
}

public class CreateCustomerUdhaariValidator : AbstractValidator<CreateCustomerUdhaariCommand>
{
    public CreateCustomerUdhaariValidator()
    {
        RuleFor(x => x.Amount)
            .GreaterThan(0m)
            .WithMessage("Udhaari amount must be greater than zero.")
            .LessThanOrEqualTo(CustomerUdhaari.MaxAmount)
            .WithMessage($"Udhaari amount must not exceed {CustomerUdhaari.MaxAmount:F2}.");

        RuleFor(x => x.UdhaariType)
            .NotEmpty()
            .WithMessage("Udhaari type is required.")
            .Must(t => CustomerUdhaariType.All.Contains(t.Trim()))
            .WithMessage("Udhaari type must be UnitemizedCredit or CashGiven.");

        RuleFor(x => x.Notes)
            .NotEmpty()
            .WithMessage("Notes / reason is required.")
            .MaximumLength(CustomerUdhaari.MaxNotesLength);

        RuleFor(x => x.Reference)
            .MaximumLength(CustomerUdhaari.MaxReferenceLength)
            .When(x => x.Reference is not null);
    }
}

public class CreateCustomerUdhaariHandler
    : IRequestHandler<CreateCustomerUdhaariCommand, CreateCustomerUdhaariResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateCustomerUdhaariHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _ledgerService = ledgerService;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public Task<CreateCustomerUdhaariResult> Handle(
        CreateCustomerUdhaariCommand request,
        CancellationToken ct)
        => CustomerUdhaariPostingService.CreateOrRequestApprovalAsync(
            _db, _scope, _branchContext, _ledgerService, _audit, _clock,
            _clientContext, _operationContext, request, ct);
}
