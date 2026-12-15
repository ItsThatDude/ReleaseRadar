namespace ReleaseRadar.Core;

public interface IRepository<TEntity> where TEntity : IEntity
{
    Task<List<TEntity>> GetAllAsync(CancellationToken stoppingToken);
    Task<TEntity> CreateAsync(TEntity entity, CancellationToken stoppingToken);
    Task UpdateAsync(TEntity entity, CancellationToken stoppingToken);
    Task DeleteAsync(TEntity entity, CancellationToken stoppingToken);
}

public interface IRepository<TEntity, TKey> : IRepository<TEntity> where TEntity : IEntity<TKey>
{
    Task<TEntity?> GetAsync(TKey id, CancellationToken stoppingToken);
}