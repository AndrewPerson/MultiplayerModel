using System.Diagnostics.CodeAnalysis;
using MultiplayerModel.Actor;
using MultiplayerModel.Rpc.Observables;

namespace MultiplayerModel;

/**
 * Allows an <see cref="IContainer"/> to easily process messages, determine what actors have been mutated, and
 * revert those changes if necessary.
 *
 * <remarks>
 * This works by making copies and keeping track of all actors retrieved through it when processing messages.
 *
 * It also clones the <see cref="actorIdGenerator"/> and <see cref="messageIdGenerator"/> and can roll them back as
 * well.
 * </remarks>
 */
public class ExecutionContainer : IExecutionContainer
{
    public uint Id
    {
        get;
        private set
        {
            actorIdGenerator.DefaultContainerId = value;
            messageIdGenerator.DefaultContainerId = value;
            field = value;
        }
    }

    private ActorIdGenerator actorIdGenerator;
    private ActorIdGenerator backupActorIdGenerator;

    private MessageIdGenerator messageIdGenerator;
    private MessageIdGenerator backupMessageIdGenerator;

    private readonly Dictionary<TypelessActorId, IActor> actors;
    private readonly ActorWatchRegistry actorWatchRegistry;

    /**
     * A collection of all actors that have changed after sending various messages with
     * <see cref="SendMessage{T,TMessage}(ActorId{T}, TMessage)"/> (or any other overload). These actors are NOT the
     * same objects as the actors with corresponding ids in <see cref="parent"/> (they are copies). To apply to a
     * container, copy all the dirty values into the container's internal actor storage. <see cref="ApplyTo"/> can
     * automate this for you.
     *
     * <remarks>A null value means the actor was removed.</remarks>
     *
     * <seealso cref="TryGetActor"/>
     */
    public IReadOnlyDictionary<TypelessActorId, IActor?> DirtyActors => dirtyActors;

    private readonly Dictionary<TypelessActorId, IActor?> dirtyActors = [];

    /**
     * A list of all messages that have been applied using <see cref="SendMessage{T,TMessage}(ActorId{T}, TMessage)"/>
     * (or any other overload).
     */
    public IReadOnlyList<(TypelessActorId, MessageWithId)> AppliedMessages => appliedMessages;

    private readonly List<(TypelessActorId, MessageWithId)> appliedMessages = [];

    public ExecutionContainer(Dictionary<TypelessActorId, IActor> actors, ActorWatchRegistry actorWatchRegistry,
        uint containerId)
    {
        this.actors = actors;
        this.actorWatchRegistry = actorWatchRegistry;

        backupActorIdGenerator = new(containerId);
        actorIdGenerator = backupActorIdGenerator.Clone();

        backupMessageIdGenerator = new(containerId);
        messageIdGenerator = backupMessageIdGenerator.Clone();

        Id = containerId;
    }

    /*/**
     * Resets the container to make it appear as if it was just constructed. This will NOT make it the same as how it
     * was when it was *originally* constructed; i.e. the <see cref="IContainer.ActorIdGenerator"/> and
     * <see cref="IContainer.MessageIdGenerator"/> on the parent may have already moved on.
     *
     * <remarks>
     * Clears all dirty actors and applied messages and re-clones the actor and message id generators from
     * <see cref="parent"/>.
     * </remarks>
     *
     * <seealso cref="DirtyActors"/>
     * <seealso cref="AppliedMessages"/>
     * <seealso cref="ActorIdGenerator"/>
     * <seealso cref="MessageIdGenerator"/>
     */

    public void Rollback()
    {
        dirtyActors.Clear();
        appliedMessages.Clear();
        actorIdGenerator = backupActorIdGenerator.Clone();
        messageIdGenerator = backupMessageIdGenerator.Clone();
    }

    public void Apply()
    {
        foreach (var (id, actor) in DirtyActors)
        {
            if (actor is null)
            {
                var oldActor = actors.Remove(id);
                actorWatchRegistry?.RecordChange(id, oldActor.GetType(), null);
            }
            else
            {
                actors[id] = actor;
                actorWatchRegistry?.RecordChange(id, actor.GetType(), actor.Clone());
            }
        }

        dirtyActors.Clear();
        appliedMessages.Clear();

        backupActorIdGenerator = actorIdGenerator.Clone();
        backupMessageIdGenerator = messageIdGenerator.Clone();
    }

    // TODO: These list actor methods don't take into account actors currently being downloaded
    public IReadOnlySet<TypelessActorId> ListActors()
    {
        return actors.Keys.ToHashSet();
    }

    public IReadOnlySet<ActorId<T>> ListActors<T>() where T : IActor
    {
        return actors
            .Where(kv => kv.Value is T)
            .Select(kv => new ActorId<T>(kv.Key.ContainerId, kv.Key.LocalId))
            .ToHashSet();
    }

    /**
     * <inheritdoc/>
     *
     * <remarks>
     * This will call <see cref="IContainer.ContainsActor{T}"/> on <see cref="parent"/>, so make sure the
     * implementation on <see cref="parent"/> doesn't call this as well.
     * </remarks>
     */
    public bool ContainsActor<T>(ActorId<T> id) where T : IActor
    {
        if (dirtyActors.TryGetValue(id, out var uncastActor))
        {
            return uncastActor switch
            {
                null => false,
                T => true,
                _ => actors.ContainsKey(id)
            };
        }

        return actors.ContainsKey(id);
    }

    /**
     * <inheritdoc/>
     *
     * <remarks>
     * This will call <see cref="IContainer.ContainsActor"/> on <see cref="parent"/>, so make sure the
     * implementation on <see cref="parent"/> doesn't call this as well.
     * </remarks>
     */
    public bool ContainsActor(TypelessActorId id)
    {
        if (dirtyActors.TryGetValue(id, out var actor))
        {
            return actor is not null;
        }

        return actors.ContainsKey(id);
    }

    /**
     * <inheritdoc/>
     * <seealso cref="DirtyActors"/>
     * <seealso cref="AppliedMessages"/>
     */
    public T? SendMessage<T, TMessage>(ActorId<T> actorId, TMessage message)
        where T : ITypedActor<T, TMessage> where TMessage : IMessage
        => SendMessage(actorId, message, out _);

    public T? SendMessage<T, TMessage>(ActorId<T> actorId, TMessage message, out MessageWithId<TMessage> messageWithId)
        where T : ITypedActor<T, TMessage> where TMessage : IMessage
    {
        messageWithId = new MessageWithId<TMessage>(messageIdGenerator.Generate(), message);
        if (TryGetActor(actorId, out var actor))
        {
            actor.ProcessMessage(this, messageWithId);
            appliedMessages.Add((actorId, messageWithId));

            return actor.Clone();
        }
        else
        {
            appliedMessages.Add((actorId, messageWithId));
            return default;
        }
    }

    /**
     * <seealso cref="DirtyActors"/>
     * <seealso cref="AppliedMessages"/>
     */
    public T? SendMessage<T, TMessage>(ActorId<T> actorId, MessageWithId<TMessage> message)
        where T : ITypedActor<T, TMessage> where TMessage : IMessage
    {
        if (TryGetActor(actorId, out var actor))
        {
            // Impersonate the container that sent the message
            var oldId = Id;

            try
            {
                Id = message.Id.ContainerId;

                actor.ProcessMessage(this, message);
                appliedMessages.Add((actorId, message));

                return actor.Clone();
            }
            finally
            {
                Id = oldId;
            }
        }
        else
        {
            appliedMessages.Add((actorId, message));
            return default;
        }
    }

    /**
     * <inheritdoc/>
     * <seealso cref="DirtyActors"/>
     * <seealso cref="AppliedMessages"/>
     */
    public IActor? SendMessage(TypelessActorId actorId, IMessage message) => SendMessage(actorId, message, out _);

    public IActor? SendMessage(TypelessActorId actorId, IMessage message, out MessageWithId messageWithId)
    {
        messageWithId = new MessageWithId(messageIdGenerator.Generate(), message);
        if (TryGetActor(actorId, out var actor))
        {
            message.TryDispatch(this, messageWithId.Id, actor);
            appliedMessages.Add((actorId, messageWithId));

            return actor.Clone();
        }
        else
        {
            appliedMessages.Add((actorId, messageWithId));
            return null;
        }
    }

    /**
     * <seealso cref="DirtyActors"/>
     * <seealso cref="AppliedMessages"/>
     */
    public IActor? SendMessage(TypelessActorId actorId, MessageWithId message)
    {
        if (TryGetActor(actorId, out var actor))
        {
            var oldId = Id;

            try
            {
                // Impersonate the container that sent the message
                Id = message.Id.ContainerId;

                message.Message.TryDispatch(this, message.Id, actor);
                appliedMessages.Add((actorId, message));

                return actor.Clone();
            }
            finally
            {
                Id = oldId;
            }
        }
        else
        {
            appliedMessages.Add((actorId, message));
            return null;
        }
    }

    /**
     * <inheritdoc/>
     * <remarks>Forwards to <see cref="TryGetActor"/> under the hood</remarks>
     */
    public T GetActor<T>(ActorId<T> id) where T : IActor
    {
        if (TryGetActor(id, out var actor))
        {
            return actor;
        }

        throw new KeyNotFoundException();
    }

    /**
     * <inheritdoc/>
     *
     * <remarks>
     * Forwards to <see cref="IContainer.TryGetActor{T}"/> on <see cref="parent"/> if the id is not already present
     * in <see cref="DirtyActors"/>.
     * <br/>
     * Any new actors retrieved through this method are copied (due to being structs) and added to
     * <see cref="DirtyActors"/>.
     * <br/>
     * This allows changes to actors to be tracked and also applied in isolation to the actors in <see cref="parent"/>
     * </remarks>
     */
    public bool TryGetActor<T>(ActorId<T> id, [MaybeNullWhen(false)] out T actor) where T : IActor
    {
        if (dirtyActors.TryGetValue(id, out var uncastActor))
        {
            // A null value means the actor has been removed.
            if (uncastActor is null)
            {
                actor = default;
                return false;
            }

            if (uncastActor is T castActor)
            {
                actor = castActor;
                return true;
            }
        }

        if (actors.TryGetValue(id, out var parentActor))
        {
            // Store the exact instance that is handed out, so that mutating it (which is how messages are
            // applied) is the change that gets tracked, while staying isolated from <see cref="parent"/>.
            actor = (T)parentActor.Clone();
            dirtyActors[id] = actor;
            return true;
        }

        actor = default;
        return false;
    }

    public bool TryGetActor(TypelessActorId id, [MaybeNullWhen(false)] out IActor actor)
    {
        if (dirtyActors.TryGetValue(id, out actor))
        {
            // A null value means the actor has been removed.
            return actor is not null;
        }

        if (actors.TryGetValue(id, out var parentActor))
        {
            // See the note in the typed overload.
            actor = parentActor.Clone();
            dirtyActors[id] = actor;
            return true;
        }

        actor = null;
        return false;
    }

    /**
     * <inheritdoc/>
     *
     * <remarks>
     * Any actors added through this method are added to <see cref="DirtyActors"/>, but NOT cloned.
     * <br/>
     * This is because this method should only be called by actors processing messages from this container, meaning the
     * new actors added are wholly new and not used anywhere else, meaning they need to be cloned to be isolated.
     * </remarks>
     */
    public ActorWithId<T> AddActor<T>(in T actor) where T : IActor
    {
        var actorWithId = new ActorWithId<T>(actorIdGenerator.Generate<T>(), (T)actor.Clone());
        dirtyActors.Add(actorWithId.Id, actorWithId.Actor);

        return actorWithId;
    }

    public T RemoveActor<T>(ActorId<T> id) where T : IActor
    {
        if (TryRemoveActor(id, out var actor))
        {
            return actor;
        }

        throw new KeyNotFoundException();
    }

    public bool TryRemoveActor<T>(ActorId<T> id, [MaybeNullWhen(false)] out T actor) where T : IActor
    {
        if (TryGetActor(id, out actor))
        {
            dirtyActors[id] = null;
            return true;
        }

        return false;
    }
}