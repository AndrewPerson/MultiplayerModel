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
public readonly record struct TypelessActorId(uint ContainerId, ulong LocalId) : IActorId;

public readonly record struct ActorWithId(TypelessActorId Id, IActor Actor);
public readonly record struct ActorWithId<T>(ActorId<T> Id, T Actor) where T : IActor;