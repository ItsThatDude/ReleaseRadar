namespace ReleaseRadar.Core;

public interface IRepository<TEntity> where TEntity : IEntity
{
    Task<List<TEntity>> GetAllAsync(CancellationToken stoppingToken);
}

public interface IRepository<TEntity, TKey> where TEntity : IEntity<TKey>
{
    Task<TEntity?> GetAsync(Guid id, CancellationToken stoppingToken);
}