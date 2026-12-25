namespace Infrastructure;

public interface IRuntimeChannelObserver : IGrainObserver
{
    Task Send(object message);
}

public class RuntimeChannelObserver : IRuntimeChannelObserver
{
    public RuntimeChannelObserver(Action<object> onMessage, Func<int>? maxBufferedMessages = null)
        : this(message =>
        {
            onMessage(message);
            return Task.CompletedTask;
        }, maxBufferedMessages)
    {
    }

    public RuntimeChannelObserver(Func<object, Task> onMessage, Func<int>? maxBufferedMessages = null)
    {
        _onMessage = onMessage;
        _maxBufferedMessages = maxBufferedMessages ?? (() => DefaultMaxBufferedMessages);
    }

    private const int DefaultMaxBufferedMessages = 4096;

    private readonly Func<object, Task> _onMessage;
    private readonly Func<int> _maxBufferedMessages;
    private readonly SemaphoreSlim _deliveryGate = new(1, 1);
    private readonly object _bufferGate = new();
    private readonly object _lastSeenGate = new();

    private List<object> _bufferedMessages = new();
    private bool _isBuffering;
    private long _lastSeenSequence;
    private Guid _lastSeenEpoch;

    // A delivery failed: the messages after it are not taken until a catch-up replays from the last seen sequence,
    // otherwise the last seen sequence would skip the failed one and the catch-up would not find it.
    private bool _needsCatchUp;

    public Guid Id { get; } = Guid.NewGuid();

    public long LastSeenSequence
    {
        get
        {
            lock (_lastSeenGate)
                return _lastSeenSequence;
        }
    }

    // The channel activation LastSeenSequence belongs to (SequencedMessage.Epoch), empty before the first message.
    public Guid LastSeenEpoch
    {
        get
        {
            lock (_lastSeenGate)
                return _lastSeenEpoch;
        }
    }

    public (Guid Epoch, long Sequence) GetLastSeen()
    {
        lock (_lastSeenGate)
            return (_lastSeenEpoch, _lastSeenSequence);
    }

    public async Task WaitIdle(TimeSpan timeout)
    {
        if (await _deliveryGate.WaitAsync(timeout) == false)
            throw new TimeoutException($"Channel observer {Id} delivery handler did not finish within {timeout}");

        _deliveryGate.Release();
    }

    public void BeginBuffering()
    {
        lock (_bufferGate)
        {
            _bufferedMessages.Clear();
            _isBuffering = true;
        }
    }

    public Task ReplayCatchUp(IReadOnlyList<SequencedMessage> messages)
    {
        return ReplayCatchUp(messages, Timeout.InfiniteTimeSpan);
    }

    public async Task ReplayCatchUp(IReadOnlyList<SequencedMessage> messages, TimeSpan timeout)
    {
        if (await _deliveryGate.WaitAsync(timeout) == false)
            throw new TimeoutException($"Channel observer {Id} delivery gate remained busy during catch-up");

        try
        {
            foreach (var message in messages)
                await Deliver(message);

            Volatile.Write(ref _needsCatchUp, false);
        }
        finally
        {
            _deliveryGate.Release();
        }
    }

    public Task EndBuffering()
    {
        return EndBuffering(Timeout.InfiniteTimeSpan);
    }

    public async Task EndBuffering(TimeSpan timeout)
    {
        // Acquire _deliveryGate before clearing _isBuffering so no live Send can overtake buffered messages
        // and advance LastSeenSequence ahead of them.
        if (await _deliveryGate.WaitAsync(timeout) == false)
        {
            lock (_bufferGate)
            {
                _bufferedMessages.Clear();
                _isBuffering = false;
            }

            Volatile.Write(ref _needsCatchUp, true);
            throw new TimeoutException($"Channel observer {Id} delivery gate remained busy while ending buffering");
        }

        try
        {
            List<object> bufferedMessages;

            lock (_bufferGate)
            {
                bufferedMessages = _bufferedMessages;
                _bufferedMessages = new List<object>();
                _isBuffering = false;
            }

            // The catch-up of the next resubscribe brings them again.
            if (Volatile.Read(ref _needsCatchUp))
                return;

            foreach (var message in bufferedMessages)
                await Deliver(message);
        }
        finally
        {
            _deliveryGate.Release();
        }
    }

    public void ResetLastSeen(Guid epoch, long lastSeenSequence)
    {
        lock (_lastSeenGate)
        {
            _lastSeenEpoch = epoch;
            _lastSeenSequence = lastSeenSequence;
        }
    }

    public async Task Send(object message)
    {
        lock (_bufferGate)
        {
            if (_isBuffering)
            {
                var limit = Math.Max(1, _maxBufferedMessages());

                if (_bufferedMessages.Count >= limit)
                {
                    _bufferedMessages.Clear();
                    _isBuffering = false;
                    Volatile.Write(ref _needsCatchUp, true);
                    throw new InvalidOperationException($"Channel observer {Id} buffering limit ({limit}) exceeded");
                }

                _bufferedMessages.Add(message);
                return;
            }
        }

        await _deliveryGate.WaitAsync();

        try
        {
            // Thrown to the grain: it drops the observer, the next resubscribe catches up.
            if (Volatile.Read(ref _needsCatchUp))
                throw new InvalidOperationException($"Channel observer {Id} waits for a catch-up after a failed delivery");

            await Deliver(message);
        }
        finally
        {
            _deliveryGate.Release();
        }
    }

    private async Task Deliver(object message)
    {
        try
        {
            await SendLocked(message);
        }
        catch
        {
            Volatile.Write(ref _needsCatchUp, true);
            throw;
        }
    }

    private async Task SendLocked(object message)
    {
        if (message is not SequencedMessage sequenced)
        {
            await _onMessage(message);
            return;
        }

        Guid epoch;
        long lastSeen;

        lock (_lastSeenGate)
        {
            // The first message tells the epoch. A message of another epoch is a late one of a previous activation: the
            // switch to a new activation happens in the resubscribe, with its catch-up (RuntimeChannelResubscription).
            if (_lastSeenSequence == 0 && _lastSeenEpoch == Guid.Empty)
                _lastSeenEpoch = sequenced.Epoch;

            epoch = _lastSeenEpoch;
            lastSeen = _lastSeenSequence;
        }

        if (sequenced.Epoch != epoch || sequenced.Sequence <= lastSeen)
            return;

        await _onMessage(sequenced.Payload);

        lock (_lastSeenGate)
        {
            // Do not overwrite the sequence if ResetLastSeen switched to a new epoch while _onMessage was running.
            if (_lastSeenEpoch == sequenced.Epoch && sequenced.Sequence > _lastSeenSequence)
                _lastSeenSequence = sequenced.Sequence;
        }
    }
}
