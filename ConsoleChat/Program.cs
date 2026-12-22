using System.Collections.Immutable;
using System.Reactive.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ConsoleChat;
using Microsoft.Extensions.Logging;
using MultiplayerModel.Actor;
using MultiplayerModel.Extension;
using MultiplayerModel.Rpc;
using MultiplayerModel.Serialisation;
using MultiplayerModel.Serialisation.Json;
using MultiplayerModel.Transport.Default;

using var loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());
var logger = loggerFactory.CreateLogger("Log");

Console.Write("Host session? (y/n) ");
var host = Console.ReadKey().Key == ConsoleKey.Y;
Console.WriteLine();

var actorJsonSerialisationOpts = new JsonSerializerOptions(JsonSerializerOptions.Default)
{
    TypeInfoResolver = JsonTypeInfoResolver.Combine
    (
        new PolymorphicTypeResolver(
            typeof(IActor),
            ActorSerialisationRegistry.GetActorKeys()
        ),
        new PolymorphicTypeResolver(
            typeof(IActorId),
            [new(typeof(TypelessActorId), "typeless"), ..ActorSerialisationRegistry.GetActorIdKeys()]
        ),
        new DefaultJsonTypeInfoResolver()
    )
};

var messageJsonSerialisationOpts = new JsonSerializerOptions(JsonSerializerOptions.Default)
{
    TypeInfoResolver = JsonTypeInfoResolver.Combine
    (
        new PolymorphicTypeResolver(
            typeof(IMessage),
            MessageSerialisationRegistry.GetMessageKeys()
        ),
        new PolymorphicTypeResolver(
            typeof(IActorId),
            [new(typeof(TypelessActorId), "typeless"), ..ActorSerialisationRegistry.GetActorIdKeys()]
        ),
        new DefaultJsonTypeInfoResolver()
    )
};

IRpcContainer container;
if (host)
{
    var serverTransport = new DefaultServerTransport(
        ["http://localhost:8000/"],
        actorJsonSerialisationOpts,
        messageJsonSerialisationOpts,
        logger
    );

    var serverContainer = new RpcServerContainer(serverTransport);

    serverContainer.AddActor(new Chat(new(
        ImmutableList<Message>.Empty,
        ImmutableDictionary<string, uint>.Empty
    )));

    container = serverContainer;
}
else
{
    var clientTransport = await DefaultClientTransport.Create(
        new("http://localhost:8000/"),
        actorJsonSerialisationOpts,
        messageJsonSerialisationOpts,
        logger
    );

    container = new RpcClientContainer(clientTransport);
}

_ = container.Run().ContinueWith(t =>
{
    if (t.IsFaulted)
    {
        logger.LogCritical(t.Exception, "Stopped running with exception");
    }
    else
    {
        logger.LogCritical("Stopped running cleanly");
    }
});

var chatIds = container.ListActors<Chat>();
var chatId = chatIds.Count > 0 ? chatIds.First() : (await container.Watch<Chat>().FirstAsync()).Item1!;

Console.Write("Username: ");
var username = Console.ReadLine()!;

container.SendMessage(chatId, new Chat.JoinMessage(username));

var consoleLock = new SemaphoreSlim(1);
container.Watch(chatId).Subscribe(c =>
{
    if (c is null)
    {
        return;
    }

    using (consoleLock.EnterWaitScope())
    {
        Console.Clear();
        foreach (var chatMessage in c.State.Messages.TakeLast(10))
        {
            Console.WriteLine($"{chatMessage.Username}: {chatMessage.Text}");
        }

        Console.Write("> ");
    }
});

while (true)
{
    var message = Console.ReadLine();
    if (!string.IsNullOrEmpty(message))
    {
        container.SendMessage(chatId, new Chat.SendMessageMessage(new(username, message)));
    }
}