using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;

namespace Muhaasib.Application.Settings.GetCreditLimitPolicy;

public class GetCreditLimitPolicyHandler : IRequestHandler<GetCreditLimitPolicyQuery, CreditLimitPolicyDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCreditLimitPolicyHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<CreditLimitPolicyDto> Handle(GetCreditLimitPolicyQuery request, CancellationToken ct)
    {
        var defaultMode = await CreditLimitPolicySupport.LoadDefaultModeAsync(_db, _scope.TenantId, ct);
        return CreditLimitPolicySupport.ToDto(defaultMode);
    }
}
