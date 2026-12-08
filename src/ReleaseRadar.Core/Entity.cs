namespace ReleaseRadar.Core;

public class Entity : Entity<Guid> { }

public class Entity<TKey> : IEntity, IEntity<TKey>
{
    public TKey Id { get; set; } = default!;
}