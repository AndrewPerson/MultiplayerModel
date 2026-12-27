using MultiplayerModel.Actor;
using MultiplayerModel.Extension;
using MultiplayerModel.Rpc.Observables;
using MultiplayerModel.Transport.Client;
using MultiplayerModel.Transport.Shared;

namespace MultiplayerModel.Rpc;

/**
 * <remarks>
 * All methods on this class are thread-safe, although they may not be very efficient in their thread-safety.
 * </remarks>
 */
public class RpcClientContainer : IRpcContainer, IDisposable
{
    public uint Id => Transport.ClientId;

    public IClientTransport Transport { get; }

    // Technically covers both actors and unackedChangesContainer
    private readonly ReaderWriterLockSlim actorsLock = new(LockRecursionPolicy.SupportsRecursion);

    private readonly Dictionary<TypelessActorId, TaskCompletionSource<IActor>> actorDownloads = [];
    private readonly ExecutionContainer unackedChangesContainer;
    private readonly Dictionary<TypelessActorId, IActor> actors = [];
    private readonly ActorWatchRegistry actorWatchRegistry = new();

    private CancellationTokenSource? backgroundTaskCanceller;
    private bool running;

    private bool disposedValue;

    public RpcClientContainer(IClientTransport transport)
    {
        Transport = transport;
        unackedChangesContainer = new(actors, actorWatchRegistry, Id);
    }

    public async Task Run(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref running, true))
        {
            throw new InvalidOperationException($"{nameof(RpcClientContainer)} is already running.");
        }

        try
        {
            backgroundTaskCanceller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            var backgroundCancellationToken = backgroundTaskCanceller.Token;

            var transportTask = Transport.Run(backgroundCancellationToken);

            var actorIds = await Transport.ListActors(backgroundCancellationToken);
            foreach (var id in actorIds)
            {
                DownloadActor(id);
            }

            async Task MessageOrdering()
            {
                while (!backgroundCancellationToken.IsCancellationRequested)
                {
                    var messageOrdering = await Transport.ReceiveMessageOrdering(backgroundCancellationToken);
                    await Task.Run(() => ApplyMessageOrdering(messageOrdering), backgroundCancellationToken);
                }

                backgroundCancellationToken.ThrowIfCancellationRequested();
            }

            await await Task.WhenAny(transportTask, MessageOrdering());
        }
        finally
        {
            backgroundTaskCanceller?.Cancel();
            Interlocked.Exchange(ref running, false);
        }
    }

    /**
     * <inheritdoc/>
     *
     * <remarks>
     * Will also send the message to the <see cref="RpcServerContainer"/> over the configured
     * <see cref="Transport"/>
     * </remarks>
     */
    public T? SendMessage<T, TMessage>(ActorId<T> actorId, TMessage message)
        where T : ITypedActor<T, TMessage> where TMessage : IMessage
    {
        T? newActor;

        using (actorsLock.EnterWriteScope())
        {
            newActor = unackedChangesContainer.SendMessage(actorId, message, out var messageWithId);
            Transport.SendMessage(actorId, messageWithId).ConfigureAwait(true);

            if (newActor is not null)
            {
                actorWatchRegistry.RecordChange(actorId, typeof(T), newActor);
            }
        }

        actorWatchRegistry.ReleaseChanges();

        return newActor;
    }

    /**
     * <inheritdoc/>
     *
     * <remarks>
     * Will also send the message to the <see cref="RpcServerContainer"/> over the configured
     * <see cref="Transport"/>
     * </remarks>
     */
    public IActor? SendMessage(TypelessActorId actorId, IMessage message)
    {
        IActor? newActor;

        using (actorsLock.EnterWriteScope())
        {
            newActor = unackedChangesContainer.SendMessage(actorId, message, out var messageWithId);
            Transport.SendMessage(actorId, messageWithId).ConfigureAwait(true);

            if (newActor is not null)
            {
                actorWatchRegistry.RecordChange(actorId, newActor.GetType(), newActor);
            }
        }

        actorWatchRegistry.ReleaseChanges();

        return newActor;
    }

    public IReadOnlySet<TypelessActorId> ListActors()
    {
        using (actorsLock.EnterReadScope())
        {
            var result = actors.Keys.ToHashSet();
            result.UnionWith(actorDownloads.Keys);
            result.UnionWith(unackedChangesContainer.DirtyActors.Keys);

            return result;
        }
    }

    public IReadOnlySet<ActorId<T>> ListActors<T>() where T : IActor
    {
        using (actorsLock.EnterReadScope())
        {
            var result = actors
                .Where(kv => kv.Value is T)
                .Select(kv => new ActorId<T>(kv.Key.ContainerId, kv.Key.LocalId))
                .ToHashSet();

            // TODO: Add the correct IDs from actorDownloads?

            result.UnionWith(
                unackedChangesContainer.DirtyActors
                    .Where(kv => kv.Value is T)
                    .Select(kv => new ActorId<T>(kv.Key.ContainerId, kv.Key.LocalId))
            );

            return result;
        }
    }

    public IObservable<ActorWithId<T>?> Watch<T>(ActorId<T> id) where T : IActor
    {
        TypelessActorId typelessId = id;

        return new DelegateObservable<ActorWithId<T>?>(observer =>
        {
            // Holding the read lock while subscribing orders the initial snapshot before any subsequently
            // recorded changes, without comparing values.
            using (actorsLock.EnterReadScope())
            {
                return actorWatchRegistry.Subscribe(typelessId, new TypedActorObserver<T>(observer), GetActorForWatch(typelessId));
            }
        });
    }

    public IObservable<(ActorId<T>, T?)> Watch<T>() where T : IActor
    {
        return new DelegateObservable<(ActorId<T>, T?)>(observer =>
        {
            // Holding the read lock while subscribing orders the initial snapshot before any subsequently
            // recorded changes, without comparing values.
            using (actorsLock.EnterReadScope())
            {
                return actorWatchRegistry.Subscribe<T>(new IdAndTypedActorObserver<T>(observer));
            }
        });
    }

    /**
     * Gets the effective value of an actor (unacked changes preferred over committed ones) for use as a watch
     * snapshot.
     *
     * <remarks>Must be called with the read lock held. In-flight downloads are intentionally skipped; their
     * completion records a change that will be delivered to watchers. In contrast to <see cref="TryGetActor"/>,
     * this does not copy the actor into the unacked container nor block.</remarks>
     */
    private ActorWithId? GetActorForWatch(TypelessActorId id)
    {
        if (unackedChangesContainer.DirtyActors.TryGetValue(id, out var unackedActor))
        {
            // A null value means the actor has been removed.
            return unackedActor is null ? null : new(id, unackedActor.Clone());
        }

        var actor = actors.GetValueOrDefault(id);
        return actor is null ? null : new(id, actor.Clone());
    }

    public bool ContainsActor<T>(ActorId<T> id) where T : IActor
    {
        using (actorsLock.EnterReadScope())
        {
            if (unackedChangesContainer.DirtyActors.TryGetValue(id, out var unackedActor))
            {
                if (unackedActor is T) return true;
                if (unackedActor is null) return false; // A null value means the actor has been removed
            }

            return actors.TryGetValue(id, out var actor) && actor is T;
        }
    }

    public bool ContainsActor(TypelessActorId id)
    {
        using (actorsLock.EnterReadScope())
        {
            if (unackedChangesContainer.DirtyActors.TryGetValue(id, out var actor))
            {
                return actor is not null;
            }

            return actors.ContainsKey(id);
        }
    }

    private void ApplyMessageOrdering(MessageOrdering ordering)
    {
        // Dictionary<MessageId, (int Index, (TypelessActorId, IMessage) Item)> unackedMessagesDict;
        using (actorsLock.EnterWriteScope())
        {
            var ackedMessages = ordering.Ordering;
            
            var unackedMessagesDict = unackedChangesContainer.AppliedMessages
                .Index().ToDictionary(x => x.Item.Item2.Id);

            unackedChangesContainer.Rollback();
            
            for (int i = 0; i < ackedMessages.Count; i++)
            {
                var (id, message) = ackedMessages[i];
                unackedChangesContainer.SendMessage(id, message);

                unackedMessagesDict.Remove(message.Id);
            }

            var dirtyActors = unackedChangesContainer.DirtyActors.ToDictionary();
            unackedChangesContainer.Apply();

            foreach (var (id, actor) in dirtyActors)
            {
                if (!ordering.ActorHashes.TryGetValue(id, out var correctHash))
                {
                    DownloadActor(id);
                    continue;
                }

                if (actor is null && correctHash is not null)
                {
                    DownloadActor(id);
                }
                else if (actor is not null && actor.StableHash() != correctHash)
                {
                    DownloadActor(id);
                }
            }
            
            foreach (var (id, correctHash) in ordering.ActorHashes)
            {
                if (correctHash is null)
                {
                    // A null hash means the actor was removed on the server; remove it locally (this also covers
                    // actors that the acked replay re-created, as the server's hash reflects its final state).
                    if (actors.Remove(id, out var actor))
                    {
                        actorWatchRegistry.RecordChange(id, actor.GetType(), null);
                    }

                    continue;
                }

                if (!dirtyActors.ContainsKey(id))
                {
                    // There must be some non-deterministic action happening, re-download the actor to remain in sync
                    DownloadActor(id);
                }
            }
            
            var unackedMessages = unackedMessagesDict.Values.OrderBy(x => x.Index).Select(x => x.Item).ToList();
            for (int i = 0; i < unackedMessages.Count; i++)
            {
                var (id, message) = unackedMessages[i];
                var newActor = unackedChangesContainer.SendMessage(id, message);

                if (newActor is not null)
                {
                    actorWatchRegistry.RecordChange(id, newActor.GetType(), newActor);
                }
            }
        }

        actorWatchRegistry.ReleaseChanges();
    }

    /**
     * <remarks>
     * Enters a write lock, so make sure to use an upgradeable read lock outside if you need to
     * read anything.
     * </remarks>
     */
    private void DownloadActor(TypelessActorId id)
    {
        using (actorsLock.EnterWriteScope())
        {
            if (!actorDownloads.ContainsKey(id))
            {
                var tcs = new TaskCompletionSource<IActor>();
                actorDownloads.Add(id, tcs);

                Transport.DownloadActor(id).ContinueWith(t =>
                {
                    tcs.SetFromTask(t);
                    using (actorsLock.EnterWriteScope())
                    {
                        if (t.IsCompletedSuccessfully)
                        {
                            var actor = t.Result.Clone();

                            actors[id] = actor;
                            actorWatchRegistry.RecordChange(id, actor.GetType(), actor);
                        }

                        actorDownloads.Remove(id);
                    }

                    actorWatchRegistry.ReleaseChanges();
                });
            }
        }
    }

    private void Dispose(bool disposing)
    {
        if (!disposedValue)
        {
            if (disposing)
            {
                backgroundTaskCanceller?.Cancel();
                actorsLock.Dispose();
                actorWatchRegistry.Dispose();
            }

            Transport.Dispose();

            disposedValue = true;
        }
    }

    ~RpcClientContainer()
    {
        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        Dispose(disposing: false);
    }

    public void Dispose()
    {
        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}