using Microsoft.EntityFrameworkCore;
using ReleaseRadar.Core;

namespace ReleaseRadar.Data.EntityFramework;

public abstract class EfCoreRepositoryBase<TEntity, TKey> : IRepository<TEntity, TKey> where TEntity : IEntity<TKey>
{
    protected readonly ReleaseRadarDbContext DbContext;

    public EfCoreRepositoryBase(ReleaseRadarDbContext dbContext)
    {
        DbContext = dbContext;
    }

    public abstract Task<List<TEntity>> GetAllAsync(CancellationToken stoppingToken);

    public abstract Task<TEntity?> GetAsync(Guid id, CancellationToken stoppingToken);
}