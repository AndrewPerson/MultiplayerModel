using MultiplayerModel.Actor;
using MultiplayerModel.Extension;
using MultiplayerModel.Rpc.Observables;
using MultiplayerModel.Transport.Server;
using MultiplayerModel.Transport.Shared;

namespace MultiplayerModel.Rpc;

/**
 * <remarks>
 * All methods on this class are thread-safe, although they may not be very efficient in their thread-safety.
 * </remarks>
 */
public class RpcServerContainer : IRpcContainer, IListActorsHandler, IActorDownloadHandler, IDisposable
{
    public uint Id => 0;

    public IServerTransport Transport { get; }

    private readonly ReaderWriterLockSlim actorsLock = new(LockRecursionPolicy.SupportsRecursion);
    private readonly Dictionary<TypelessActorId, IActor> actors = [];
    private readonly ActorWatchRegistry actorWatchRegistry = new();

    private readonly ExecutionContainer nextMessageOrderingContainer;
    private long messageOrderingVersion;

    private CancellationTokenSource? backgroundTaskCanceller;
    private bool running;

    private bool disposedValue;

    public RpcServerContainer(IServerTransport transport)
    {
        Transport = transport;
        transport.ListActorsHandler = this;
        transport.DownloadHandler = this;

        // Pass in a dummy registry because we emit events as we receive the messages.
        // TODO: Make an actualy dummy registry that is less resource intensive
        nextMessageOrderingContainer = new(actors, new ActorWatchRegistry(), Id);
    }

    public async Task Run(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref running, true))
        {
            throw new InvalidOperationException($"{nameof(RpcServerContainer)} is already running.");
        }

        try
        {
            backgroundTaskCanceller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var backgroundCancellationToken = backgroundTaskCanceller.Token;

            async Task MessageOrdering()
            {
                while (!backgroundCancellationToken.IsCancellationRequested)
                {
                    var sleepTask = Task.Delay(100, backgroundCancellationToken);

                    List<(TypelessActorId, MessageWithId)> appliedMessages;
                    Dictionary<TypelessActorId, int?> dirtyActorHashes;

                    using (actorsLock.EnterWriteScope())
                    {
                        appliedMessages = nextMessageOrderingContainer.AppliedMessages.ToList();
                        dirtyActorHashes = nextMessageOrderingContainer.DirtyActors.ToDictionary(
                            kv => kv.Key,
                            kv => kv.Value?.StableHash()
                        );

                        nextMessageOrderingContainer.Apply();
                    }

                    if (appliedMessages.Count != 0 || dirtyActorHashes.Count != 0)
                    {
                        await Transport.SendMessageOrdering
                        (
                            appliedMessages.Select(tup => new AddressedMessage(tup.Item1, tup.Item2)).ToList(),
                            dirtyActorHashes,
                            Interlocked.Increment(ref messageOrderingVersion) - 1, // We want the value pre-increment
                            backgroundCancellationToken
                        );
                    }

                    await sleepTask;
                }

                backgroundCancellationToken.ThrowIfCancellationRequested();
            }

            async Task ReceiveMessages()
            {
                while (!backgroundCancellationToken.IsCancellationRequested)
                {
                    var (actorId, message) = await Transport.ReceiveMessage(backgroundCancellationToken);
                    SendMessage(actorId, message);
                }

                backgroundCancellationToken.ThrowIfCancellationRequested();
            }

            await await Task.WhenAny(Transport.Run(backgroundCancellationToken), MessageOrdering(), ReceiveMessages());
        }
        finally
        {
            backgroundTaskCanceller?.Cancel();
            Interlocked.Exchange(ref running, false);
        }
    }

    public T? SendMessage<T, TMessage>(ActorId<T> actorId, TMessage message)
        where T : ITypedActor<T, TMessage> where TMessage : IMessage
    {
        T? newActor;

        using (actorsLock.EnterWriteScope())
        {
            newActor = nextMessageOrderingContainer.SendMessage(actorId, message);

            if (newActor is not null)
            {
                actorWatchRegistry.RecordChange(actorId, typeof(T), newActor);
            }
        }

        actorWatchRegistry.ReleaseChanges();

        return newActor;
    }
    
    public IActor? SendMessage(TypelessActorId actorId, IMessage message)
    {
        IActor? newActor;

        using (actorsLock.EnterWriteScope())
        {
            newActor = nextMessageOrderingContainer.SendMessage(actorId, message);

            if (newActor is not null)
            {
                actorWatchRegistry.RecordChange(actorId, newActor.GetType(), newActor);
            }
        }

        actorWatchRegistry.ReleaseChanges();

        return newActor;
    }

    private void SendMessage(TypelessActorId actorId, MessageWithId message)
    {
        using (actorsLock.EnterWriteScope())
        {
            var newActor = nextMessageOrderingContainer.SendMessage(actorId, message);

            if (newActor is not null)
            {
                actorWatchRegistry.RecordChange(actorId, newActor.GetType(), newActor);
            }
        }

        actorWatchRegistry.ReleaseChanges();
    }

    public IReadOnlySet<TypelessActorId> ListActors()
    {
        using (actorsLock.EnterReadScope())
        {
            var result = actors.Keys.ToHashSet();
            result.UnionWith(nextMessageOrderingContainer.DirtyActors.Keys);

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

            result.UnionWith(
                nextMessageOrderingContainer.DirtyActors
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
     * Gets the effective value of an actor (pending changes preferred over committed ones) for use as a watch
     * snapshot.
     *
     * <remarks>Must be called with the read lock held. In contrast to <see cref="TryGetActor"/>, this does not
     * copy the actor into the pending container.</remarks>
     */
    private ActorWithId? GetActorForWatch(TypelessActorId id)
    {
        if (nextMessageOrderingContainer.DirtyActors.TryGetValue(id, out var pendingActor))
        {
            // A null value means the actor has been removed.
            return pendingActor is null ? null : new(id, pendingActor);
        }

        var actor = actors.GetValueOrDefault(id);
        return actor is null ? null : new(id, actor);
    }

    public bool ContainsActor<T>(ActorId<T> id) where T : IActor
    {
        using (actorsLock.EnterReadScope())
        {
            if (nextMessageOrderingContainer.DirtyActors.TryGetValue(id, out var unackedActor))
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
            if (nextMessageOrderingContainer.DirtyActors.TryGetValue(id, out var actor))
            {
                return actor is not null;
            }

            return actors.ContainsKey(id);
        }
    }

    public ActorWithId<T> AddActor<T>(in T actor) where T : IActor
    {
        ActorWithId<T> actorWithId;
        using (actorsLock.EnterWriteScope())
        {
            actorWithId = nextMessageOrderingContainer.AddActor(actor);
            actorWatchRegistry.RecordChange(actorWithId.Id, typeof(T), actorWithId.Actor);
        }

        actorWatchRegistry.ReleaseChanges();

        return actorWithId;
    }

    IActor? IActorDownloadHandler.GetActorForDownload(TypelessActorId actorId)
    {
        using (actorsLock.EnterReadScope())
        {
            if (actors.TryGetValue(actorId, out var actor))
            {
                return actor;
            }
        }

        return null;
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

    ~RpcServerContainer()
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