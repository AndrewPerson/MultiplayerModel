namespace MultiplayerModel.Actor;

public interface IMessage
{
    /**
     * Attempt to send the message to the actor by picking the right <see cref="IActor{TMessage}"/>
     * implementation. If the actor does not implement the correct <see cref="IActor{TMessage}"/>
     * interface, do nothing.
     */
    public void TryDispatch(IExecutionContainer container, MessageId messageId, IActor actor);
}
