using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Customers.Udhaari;

public record GetCustomerUdhaariListQuery(
    Guid CustomerId,
    Guid? BranchId = null,
    bool IncludeReversed = true,
    int Page = 1,
    int PageSize = 50)
    : IRequest<PagedResult<CustomerUdhaariDto>>, IReadOnlyRequest;

public record GetCustomerUdhaariByIdQuery(Guid UdhaariId)
    : IRequest<CustomerUdhaariDto>, IReadOnlyRequest;

public class GetCustomerUdhaariListHandler
    : IRequestHandler<GetCustomerUdhaariListQuery, PagedResult<CustomerUdhaariDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerUdhaariListHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<CustomerUdhaariDto>> Handle(
        GetCustomerUdhaariListQuery request,
        CancellationToken ct)
    {
        await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(_db, _scope, request.CustomerId, ct);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        var query = _db.Set<CustomerUdhaari>()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId && u.CustomerId == request.CustomerId);

        if (request.BranchId.HasValue)
        {
            CustomerPaymentAllocationHelper.EnsureBranchAccessible(
                _scope, request.BranchId.Value, "You do not have access to view udhaari for the specified branch.");
            query = query.Where(u => u.BranchId == request.BranchId.Value);
        }

        if (!request.IncludeReversed)
        {
            var reversedIds = _db.Set<CustomerUdhaariReversal>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == _scope.TenantId && r.CustomerId == request.CustomerId)
                .Select(r => r.CustomerUdhaariId);
            query = query.Where(u => !reversedIds.Contains(u.Id));
        }

        var totalCount = await query.CountAsync(ct);

        var rows = await query
            .OrderByDescending(u => u.EntryDate)
            .ThenByDescending(u => u.CreatedAt)
            .ThenByDescending(u => u.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var dtos = await CustomerUdhaariPostingService.MapDtosAsync(_db, _scope.TenantId, rows, ct);
        return new PagedResult<CustomerUdhaariDto>(dtos, totalCount, page, pageSize);
    }
}

public class GetCustomerUdhaariByIdHandler
    : IRequestHandler<GetCustomerUdhaariByIdQuery, CustomerUdhaariDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerUdhaariByIdHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<CustomerUdhaariDto> Handle(GetCustomerUdhaariByIdQuery request, CancellationToken ct)
    {
        var entity = await _db.Set<CustomerUdhaari>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.TenantId == _scope.TenantId && u.Id == request.UdhaariId, ct)
            ?? throw new DomainValidationException("udhaari_not_found", $"Udhaari entry '{request.UdhaariId}' was not found.");

        CustomerPaymentAllocationHelper.EnsureBranchAccessible(
            _scope, entity.BranchId, "You do not have access to this branch's udhaari record.");

        return (await CustomerUdhaariPostingService.MapDtosAsync(_db, _scope.TenantId, new[] { entity }, ct))[0];
    }
}
