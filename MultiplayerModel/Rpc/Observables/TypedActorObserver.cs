using MultiplayerModel.Actor;

namespace MultiplayerModel.Rpc.Observables;

/**
 * Adapts an untyped <see cref="IActor"/> watch to a typed <see cref="T"/> observer.
 */
internal sealed class TypedActorObserver<T>(IObserver<ActorWithId<T>?> observer) : IObserver<ActorWithId?> where T : IActor
{
    public void OnCompleted() => observer.OnCompleted();

    public void OnError(Exception error) => observer.OnError(error);

    public void OnNext(ActorWithId? value)
    {
        switch (value)
        {
            case null:
                observer.OnNext(null);
                break;
            case (Id: var id, Actor: T typedActor):
                observer.OnNext(new ActorWithId<T>(new ActorId<T>(id.ContainerId, id.LocalId), typedActor));
                break;
            default:
                throw new InvalidOperationException(
                    $"Actor {value} was expected to be of type {typeof(T).Name}, but was {value.GetType().Name}.");
        }
    }
}