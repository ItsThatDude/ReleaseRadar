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

    public abstract Task<TEntity?> GetAsync(TKey id, CancellationToken stoppingToken);

    public virtual async Task<TEntity> CreateAsync(TEntity entity, CancellationToken stoppingToken)
    {
        var e = await DbContext.AddAsync(entity);
        await DbContext.SaveChangesAsync();

        return (TEntity)e.Entity;
    }

    public virtual async Task DeleteAsync(TEntity entity, CancellationToken stoppingToken)
    {
        DbContext.Remove(entity);
        await DbContext.SaveChangesAsync();
    }
    public virtual async Task UpdateAsync(TEntity entity, CancellationToken stoppingToken)
    {
        DbContext.Update(entity);
        await DbContext.SaveChangesAsync();
    }
}