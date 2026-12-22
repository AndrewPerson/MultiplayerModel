using MultiplayerModel.Actor;

namespace MultiplayerModel.Rpc;

public interface IRpcContainer : IContainer
{
    /**
     * Starts any long-running processes the container may need, and returns a task that doesn't complete/error until
     * they stop running (either because the <paramref name="cancellationToken"/> was cancelled or an exception occured).
     *
     * Also runs the underlying transport.
     */
    public Task Run(CancellationToken cancellationToken = default);
}