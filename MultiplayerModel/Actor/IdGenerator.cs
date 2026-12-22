using MultiplayerModel.Extension;

namespace MultiplayerModel.Actor;

public class IdGenerator
{
    private readonly Dictionary<uint, ulong> clientCounters = [];

    public IdGenerator()
    {
    }

    private IdGenerator(Dictionary<uint, ulong> clientCounters)
    {
        this.clientCounters = clientCounters;
    }

    public Guid Next(uint clientId)
    {
        if (!clientCounters.TryGetValue(clientId, out var counter))
        {
            counter = 0;
        }

        var guid = Guid.CreateVersion8(counter++, clientId);

        clientCounters[clientId] = counter;

        return guid;
    }
    
    public ulong NextULong(uint clientId)
    {
        if (!clientCounters.TryGetValue(clientId, out var counter))
        {
            counter = 0;
        }

        var localId = counter++;

        clientCounters[clientId] = counter;

        return localId;
    }

    public IdGenerator Clone()
    {
        return new(new(clientCounters));
    }
}