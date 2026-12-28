using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Abstractions;

public interface IAppDbContext : IReportingDbContext
{
    new DbSet<TEntity> Set<TEntity>() where TEntity : class;
    DatabaseFacade Database { get; }
    ChangeTracker ChangeTracker { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<int> ExecuteRawSqlAsync(string sql, object[] parameters, CancellationToken ct = default);
    IQueryable<Product> FilterProductsByAttribute(IQueryable<Product> query, string key, string? value);
    IQueryable<Customer> FilterCustomersByLabel(IQueryable<Customer> query, Guid tenantId, string label);
    IQueryable<Customer> SearchCustomers(IQueryable<Customer> query, Guid tenantId, string term);
    IQueryable<CustomerAccountPayment> GetRecentCustomerAccountPayments(Guid tenantId, Guid[] customerIds, int limitPerCustomer);
    Task<bool> IsOfflineDuplicateApprovalConsumedAsync(Guid tenantId, Guid approvalRequestId, CancellationToken ct = default);
}
