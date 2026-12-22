namespace MultiplayerModel.Actor;

public interface IActorIdGenerator
{
    public ActorId<T> Generate<T>(uint containerId) where T : IActor;
    public IActorIdGenerator Clone();
}

public class ActorIdGenerator(uint defaultContainerId) : IActorIdGenerator
{
    public uint DefaultContainerId { get; set; } = defaultContainerId;

    private readonly IdGenerator generator = new();

    private ActorIdGenerator(uint defaultContainerId, IdGenerator generator) : this(defaultContainerId)
    {
        this.generator = generator;
    }

    public ActorId<T> Generate<T>() where T : IActor => Generate<T>(DefaultContainerId);

    public ActorId<T> Generate<T>(uint containerId) where T : IActor
    {
        return new(containerId, generator.NextULong(containerId));
    }

    IActorIdGenerator IActorIdGenerator.Clone() => Clone();

    public ActorIdGenerator Clone()
    {
        return new ActorIdGenerator(DefaultContainerId, generator.Clone());
    }
}