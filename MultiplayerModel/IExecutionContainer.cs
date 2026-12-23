using System.Diagnostics.CodeAnalysis;
using MultiplayerModel.Actor;

namespace MultiplayerModel;

public interface IExecutionContainer
{
    /**
     * <summary>Sends a message to the actor with the corresponding <paramref name="actorId"/>.</summary>
     *
     * <remarks>
     * If no such actor exists, then the actor is treated as if it received the message, but made
     * no action based off of it. This does <i>NOT</i> mean this function is itself a no-op, as
     * other misc. processing may still occur, i.e. replicating the message in the case of
     * <see cref="RpcClientActorContainer"/>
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
     * <see cref="RpcClientActorContainer"/>
     * </remarks>
     *
     * <returns>
     * Null if no such actor exists, otherwise the value of the actor after the message has been applied
     * </returns>
     */
    public IActor? SendMessage(TypelessActorId actorId, IMessage message);

    public IReadOnlySet<TypelessActorId> ListActors();
    public IReadOnlySet<ActorId<T>> ListActors<T>() where T : IActor;

    public bool ContainsActor<T>(ActorId<T> id) where T : IActor;
    public bool ContainsActor(TypelessActorId id);

    /**
     * Gets the actor with the corresponding <paramref name="id"/>.
     *
     * <exception cref="KeyNotFoundException">The <paramref name="id"/> was not found.</exception>
     */
    public T GetActor<T>(ActorId<T> id) where T : IActor;

    /**
     * Gets the actor with the corresponding <paramref name="id"/>.
     *
     * <returns>true if the actor with the corresponding <paramref name="id"/> is found, false otherwise.</returns>
     */
    public bool TryGetActor<T>(ActorId<T> id, [MaybeNullWhen(false)] out T actor) where T : IActor;

    /**
     * <remarks>Less stringently typed version of <see cref="TryGetActor{T}"/></remarks>
     */
    public bool TryGetActor(TypelessActorId id, [MaybeNullWhen(false)] out IActor actor);

    public ActorWithId<T> AddActor<T>(in T actor) where T : IActor;

    public T RemoveActor<T>(ActorId<T> id) where T : IActor;
    public bool TryRemoveActor<T>(ActorId<T> id, [MaybeNullWhen(false)] out T actor) where T : IActor;
}