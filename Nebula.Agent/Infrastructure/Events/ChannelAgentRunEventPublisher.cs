using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Nebula.Agent.Application.Events;

namespace Nebula.Agent.Infrastructure.Events;

public sealed class ChannelAgentRunEventPublisher : IAgentRunEventPublisher, IDisposable
{
    private const int MaxCompletedRunsToRetain = 128;
    private const int RunCapacity = 256;
    private readonly Channel<AgentRunEvent> _globalChannel;
    private long _droppedGlobalEvents;
    private long _droppedSubscriberEvents;
    private readonly Dictionary<Guid, List<Channel<AgentRunEvent>>> _runChannels = [];
    private readonly Dictionary<Guid, Queue<AgentRunEvent>> _runHistory = [];
    private readonly HashSet<Guid> _finished = [];
    private readonly Queue<Guid> _completedRuns = new();
    private readonly object _lock = new();
    private bool _disposed;

    public ChannelAgentRunEventPublisher()
    {
        _globalChannel = CreateBuffer(512, _ => Interlocked.Increment(ref _droppedGlobalEvents));
    }

    public long DroppedGlobalEvents => Interlocked.Read(ref _droppedGlobalEvents);
    public long DroppedSubscriberEvents => Interlocked.Read(ref _droppedSubscriberEvents);

    // UI progress is a rolling window. A slow observer must never block the executor.
    private static Channel<AgentRunEvent> CreateBuffer(int capacity, Action<AgentRunEvent> onDropped) =>
        Channel.CreateBounded<AgentRunEvent>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        }, onDropped);

    public void Publish(AgentRunEvent @event)
    {
        lock (_lock)
        {
            if (_disposed || _finished.Contains(@event.RunId))
            {
                return;
            }

            _globalChannel.Writer.TryWrite(@event);

            if (!_runHistory.TryGetValue(@event.RunId, out var history))
            {
                history = [];
                _runHistory.Add(@event.RunId, history);
            }

            if (history.Count == RunCapacity)
            {
                history.Dequeue();
            }
            history.Enqueue(@event);

            if (_runChannels.TryGetValue(@event.RunId, out var channels))
            {
                foreach (var channel in channels)
                {
                    channel.Writer.TryWrite(@event);
                }
            }

            if (@event is AgentRunCompletedEvent or AgentRunFailedEvent or AgentRunCancelledEvent)
            {
                _finished.Add(@event.RunId);
                if (_runChannels.Remove(@event.RunId, out var subscribers))
                {
                    foreach (var subscriber in subscribers)
                    {
                        subscriber.Writer.TryComplete();
                    }
                }

                _completedRuns.Enqueue(@event.RunId);
                while (_completedRuns.Count > MaxCompletedRunsToRetain)
                {
                    var expired = _completedRuns.Dequeue();
                    _runHistory.Remove(expired);
                    _finished.Remove(expired);
                }
            }
        }
    }

    public async IAsyncEnumerable<AgentRunEvent> Subscribe(
        Guid runId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var channel = CreateBuffer(RunCapacity, _ => Interlocked.Increment(ref _droppedSubscriberEvents));
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_runHistory.TryGetValue(runId, out var history))
            {
                foreach (var @event in history)
                {
                    channel.Writer.TryWrite(@event);
                }
            }

            if (_finished.Contains(runId))
            {
                channel.Writer.TryComplete();
            }
            else
            {
                if (!_runChannels.TryGetValue(runId, out var subscribers))
                {
                    _runChannels[runId] = subscribers = [];
                }
                subscribers.Add(channel);
            }
        }

        try
        {
            await foreach (var evt in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return evt;
            }
        }
        finally
        {
            lock (_lock)
            {
                if (_runChannels.TryGetValue(runId, out var list))
                {
                    list.Remove(channel);
                    if (list.Count == 0)
                    {
                        _runChannels.Remove(runId);
                    }
                }
            }
            channel.Writer.TryComplete();
        }
    }

    public IAsyncEnumerable<AgentRunEvent> SubscribeAll(CancellationToken cancellationToken = default)
        => _globalChannel.Reader.ReadAllAsync(cancellationToken);

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _globalChannel.Writer.TryComplete();
            foreach (var kvp in _runChannels)
            {
                foreach (var ch in kvp.Value)
                {
                    ch.Writer.TryComplete();
                }
            }

            _runChannels.Clear();
            _runHistory.Clear();
            _finished.Clear();
            _completedRuns.Clear();
        }
    }
}
