using System.Text.Json.Serialization;
using MultiplayerModel.Actor.Json;

namespace MultiplayerModel.Actor;

public interface IActorId
{
    public uint ContainerId { get; }
    public ulong LocalId { get; }
}

public readonly record struct ActorId<T>(uint ContainerId, ulong LocalId) : IActorId where T : IActor
{
    public ActorId<U> As<U>() where U : IActor
    {
        return new ActorId<U>(ContainerId, LocalId);
    }

    public static implicit operator TypelessActorId(ActorId<T> self)
    {
        return new TypelessActorId(self.ContainerId, self.LocalId);
    }
}

[JsonConverter(typeof(TypelessActorIdConverter))]
public readonly record struct TypelessActorId(uint ContainerId, ulong LocalId) : IActorId
{
    public ActorId<T> As<T>() where T : IActor
    {
        return new ActorId<T>(ContainerId, LocalId);
    }
}
