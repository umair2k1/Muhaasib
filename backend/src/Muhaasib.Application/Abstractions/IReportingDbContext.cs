using Microsoft.EntityFrameworkCore;

namespace Muhaasib.Application.Abstractions;

public interface IReportingDbContext
{
    DbSet<TEntity> Set<TEntity>() where TEntity : class;
}
