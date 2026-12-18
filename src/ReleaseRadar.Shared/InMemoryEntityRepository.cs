using ReleaseRadar.Core;
using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.Shared;

public abstract class InMemoryEntityRepository<TEntity, TKey> : IRepository<TEntity, TKey> where TEntity : IEntity<TKey>
{
    private readonly List<TEntity> _entities;

    public InMemoryEntityRepository(List<TEntity> entities)
    {
        _entities = entities;
    }

    public virtual Task<TEntity> CreateAsync(TEntity entity, CancellationToken stoppingToken)
    {
        _entities.Add(entity);

        return Task.FromResult(entity);
    }

    public Task DeleteAsync(TEntity entity, CancellationToken stoppingToken)
    {
        _entities.Remove(entity);

        return Task.CompletedTask;
    }

    public Task<List<TEntity>> GetAllAsync(CancellationToken stoppingToken)
    {
        return Task.FromResult(_entities);
    }

    public Task<TEntity?> GetAsync(TKey id, CancellationToken stoppingToken)
    {
        return Task.FromResult(_entities.Find((w) => w.Id!.Equals(id)));
    }

    public Task UpdateAsync(TEntity entity, CancellationToken stoppingToken)
    {
        var idx = _entities.FindIndex((w) => w.Id!.Equals(entity.Id));

        if(idx >= 0)
            _entities[idx] = entity;

        return Task.CompletedTask;
    }
}