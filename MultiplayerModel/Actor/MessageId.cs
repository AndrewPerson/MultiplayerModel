namespace MultiplayerModel.Actor;

public record struct MessageId(uint ContainerId, Guid LocalId);

public record struct MessageWithId(MessageId Id, IMessage Message);

public record struct MessageWithId<T>(MessageId Id, T Message) where T : IMessage
{
    public static implicit operator MessageWithId(MessageWithId<T> self)
    {
        return new(self.Id, self.Message);
    }
}