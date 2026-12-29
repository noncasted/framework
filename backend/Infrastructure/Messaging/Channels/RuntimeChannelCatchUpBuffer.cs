using Common.Extensions;
using Microsoft.Extensions.Logging;

namespace Infrastructure;

// The numbering of the messages of one channel activation and the ring of the last ones a client catches up from.
internal class RuntimeChannelCatchUpBuffer
{
    public RuntimeChannelCatchUpBuffer(int size, string channelName, ILogger logger)
    {
        _size = size;
        _buffer = new SequencedMessage?[size];
        _channelName = channelName;
        _logger = logger;
    }

    private readonly string _channelName;
    private readonly ILogger _logger;

    // The sequence numbers live in this activation only: the epoch tells a client that saw the numbers of another
    // activation that its LastSeenSequence means nothing here (RuntimeChannelResubscription).
    private readonly Guid _epoch = Guid.NewGuid();

    private int _size;
    private SequencedMessage?[] _buffer;
    private long _sequenceNumber;
    private long _oldest = 1;

    public ChannelPosition Position => new() { Sequence = _sequenceNumber, Epoch = _epoch };

    public void EnsureSize(int size)
    {
        if (size < 1 || size == _size)
            return;

        var next = new SequencedMessage?[size];
        // Growing the ring cannot restore messages evicted at a smaller capacity.
        var keepFrom = Math.Max(_oldest, _sequenceNumber - size + 1);

        for (var seq = keepFrom; seq <= _sequenceNumber; seq++)
        {
            var entry = _buffer[seq % _size];

            if (entry != null && entry.Sequence == seq)
                next[seq % size] = entry;
        }

        _size = size;
        _buffer = next;
        _oldest = keepFrom;
    }

    public SequencedMessage Add(object message)
    {
        _sequenceNumber++;
        _oldest = Math.Max(_oldest, _sequenceNumber - _size + 1);
        var sequenced = new SequencedMessage { Sequence = _sequenceNumber, Payload = message, Epoch = _epoch };
        _buffer[_sequenceNumber % _size] = sequenced;
        return sequenced;
    }

    public CatchUpResult CatchUp(long lastSeenSequence)
    {
        if (lastSeenSequence > _sequenceNumber)
        {
            RuntimeChannelTelemetry.GapDetected.Add(1);

            _logger.LogWarning(
                "[Messaging] [Channel] Sequence reset/gap detected on {ChannelName}: requested seq {RequestedSeq}, current seq {CurrentSeq}",
                _channelName, lastSeenSequence, _sequenceNumber);

            return new CatchUpResult
            {
                GapDetected = true,
                CurrentSequence = _sequenceNumber,
                Epoch = _epoch
            };
        }

        if (lastSeenSequence == _sequenceNumber)
        {
            return new CatchUpResult
            {
                CurrentSequence = _sequenceNumber,
                Epoch = _epoch
            };
        }

        var gapDetected = lastSeenSequence < _oldest - 1;
        var startSequence = Math.Max(lastSeenSequence + 1, _oldest);

        var messages = new List<SequencedMessage>();

        for (var seq = startSequence; seq <= _sequenceNumber; seq++)
        {
            var entry = _buffer[seq % _size];

            if (entry != null && entry.Sequence == seq)
                messages.Add(entry);
        }

        if (messages.Count > 0)
        {
            RuntimeChannelTelemetry.CatchUpExecuted.Add(1);
            RuntimeChannelTelemetry.CatchUpMessages.Record(messages.Count);
        }

        if (gapDetected)
        {
            RuntimeChannelTelemetry.GapDetected.Add(1);

            _logger.LogWarning(
                "[Messaging] [Channel] Gap detected on {ChannelName}: requested seq {RequestedSeq}, oldest available {OldestSeq}, current seq {CurrentSeq}",
                _channelName, lastSeenSequence, _oldest, _sequenceNumber);
        }

        return new CatchUpResult
        {
            Messages = messages,
            GapDetected = gapDetected,
            CurrentSequence = _sequenceNumber,
            Epoch = _epoch
        };
    }
}
