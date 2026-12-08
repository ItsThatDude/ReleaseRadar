namespace ReleaseRadar.Core;

public interface IEntity
{
    
}

public interface IEntity<TKey>
{
    TKey Id { get; }
}