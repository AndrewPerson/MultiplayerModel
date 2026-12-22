namespace MultiplayerModel.Actor;

public interface IMessageIdGenerator
{
    public MessageId Generate(uint containerId);
    public IMessageIdGenerator Clone();
}

public class MessageIdGenerator(uint defaultContainerId) : IMessageIdGenerator
{
    public uint DefaultContainerId { get; set; } = defaultContainerId;

    private readonly IdGenerator generator = new();

    private MessageIdGenerator(uint defaultContainerId, IdGenerator generator) : this(defaultContainerId)
    {
        this.generator = generator;
    }

    public MessageId Generate() => Generate(DefaultContainerId);
    
    public MessageId Generate(uint containerId)
    {
        return new(containerId, generator.Next(containerId));
    }

    IMessageIdGenerator IMessageIdGenerator.Clone() => Clone();

    public MessageIdGenerator Clone()
    {
        return new MessageIdGenerator(DefaultContainerId, generator.Clone());
    }
}
