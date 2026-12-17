using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<TEntity> Set<TEntity>() where TEntity : class;
    DatabaseFacade Database { get; }
    ChangeTracker ChangeTracker { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<int> ExecuteRawSqlAsync(string sql, object[] parameters, CancellationToken ct = default);
    IQueryable<Product> FilterProductsByAttribute(IQueryable<Product> query, string key, string? value);
}
