using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Channels;

namespace Core.Infrastructure.Logging;

public sealed class SystemAlertHub
{
  private readonly ConcurrentDictionary<Guid, Channel<SystemAlert>> _subscribers = new();

  public (ChannelReader<SystemAlert> reader, IDisposable subscription) Subscribe()
  {
    var id = Guid.NewGuid();
    var channel = Channel.CreateBounded<SystemAlert>(new BoundedChannelOptions(100)
    {
      SingleReader = true,
      SingleWriter = false,
      FullMode = BoundedChannelFullMode.DropOldest
    });

    _subscribers[id] = channel;
    return (channel.Reader, new Subscription(() => _subscribers.TryRemove(id, out _)));
  }

  public void Publish(SystemAlert alert)
  {
    foreach (var entry in _subscribers.Values)
    {
      entry.Writer.TryWrite(alert);
    }
  }

  private sealed class Subscription(Action dispose) : IDisposable
  {
    private readonly Action _dispose = dispose;
    private int _disposed;

    public void Dispose()
    {
      if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
      _dispose();
    }
  }
}
