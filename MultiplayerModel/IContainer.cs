using System.Diagnostics.CodeAnalysis;
using MultiplayerModel.Actor;
using MultiplayerModel.Rpc;

namespace MultiplayerModel;

public interface IContainer
{
    public uint Id { get; }

    /**
     * <summary>Sends a message to the actor with the corresponding <paramref name="actorId"/>.</summary>
     *
     * <remarks>
     * If no such actor exists, then the actor is treated as if it received the message, but made
     * no action based off of it. This does <i>NOT</i> mean this function is itself a no-op, as
     * other misc. processing may still occur, i.e. replicating the message in the case of
     * <see cref="RpcClientContainer"/>
     * </remarks>
     */
    public T? SendMessage<T, TMessage>(ActorId<T> actorId, TMessage message)
        where T : ITypedActor<T, TMessage> where TMessage : IMessage;

    /**
     * <summary>Sends a message to the actor with the corresponding <paramref name="actorId"/>.</summary>
     *
     * <remarks>
     * If no such actor exists, then the actor is treated as if it received the message, but made
     * no action based off of it. This does <i>NOT</i> mean this function is itself a no-op, as
     * other misc. processing may still occur, i.e. replicating the message in the case of
     * <see cref="RpcClientContainer"/>
     * </remarks>
     *
     * <returns>
     * Null if no such actor exists, otherwise the value of the actor after the message has been applied
     * </returns>
     */
    public IActor? SendMessage(TypelessActorId actorId, IMessage message);

    /**
     * <summary>Watches the actor with the corresponding <paramref name="id"/> for changes.</summary>
     *
     * <remarks>
     * Emits the actor's current value upon subscription (if it exists), then emits the new value each time the actor
     * changes, and <c>null</c> when the actor is removed.
     * <br/>
     * The subscription stays alive after removal, so if the actor is re-added its value will be emitted again.
     * <br/>
     * Changes are batched: at most one value is emitted per actor per change batch (i.e. one applied message
     * ordering on a client, or one local change on a server), although the same value may be emitted more than once.
     * <br/>
     * Values are emitted on the thread that applied the change, so observers may be called from arbitrary threads and
     * are responsible for marshalling if needed.
     * </remarks>
     *
     * <seealso cref="Watch()"/>
     */
    public IObservable<ActorWithId<T>?> Watch<T>(ActorId<T> id) where T : IActor;

    /**
     * <summary>Watches all actors of type <typeparamref name="T"/> for changes.</summary>
     *
     * <remarks>
     * Emits the value and id of any actor of type <typeparamref name="T"/> that changes (or is removed, in which case
     * the value is null). Nothing is emitted upon subscribing.
     * <br/>
     * Changes are batched: at most one value is emitted per actor per change batch (i.e. one applied message
     * ordering on a client, or one local change on a server), although the same value may be emitted more than once.
     * <br/>
     * Values are emitted on the thread that applied the change, so observers may be called from arbitrary threads and
     * are responsible for marshalling if needed.
     * </remarks>
     *
     * <seealso cref="Watch{T}(ActorId{T})"/>
     */
    public IObservable<(ActorId<T>, T?)> Watch<T>() where T : IActor;

    public IReadOnlySet<TypelessActorId> ListActors();
    public IReadOnlySet<ActorId<T>> ListActors<T>() where T : IActor;

    public bool ContainsActor<T>(ActorId<T> id) where T : IActor;
    public bool ContainsActor(TypelessActorId id);
}
