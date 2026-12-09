namespace ReleaseRadar.Core;

public interface IRepository<TEntity> where TEntity : IEntity
{
    Task<List<TEntity>> GetAllAsync(CancellationToken stoppingToken);
}

public interface IRepository<TEntity, TKey> : IRepository<TEntity> where TEntity : IEntity<TKey>
{
    Task<TEntity?> GetAsync(TKey id, CancellationToken stoppingToken);
}