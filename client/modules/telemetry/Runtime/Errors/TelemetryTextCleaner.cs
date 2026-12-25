using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Global.Telemetry;

// Texts as the contract wants them: cut, so the expressions get a bounded text; scrubbed; cut again, the placeholders
// are longer than what they replace. A loop of errors gives the same text again and again, it is scrubbed once.
public class TelemetryTextCleaner
{
    private const string _tooSlow = "<too slow to scrub>";

    private readonly Memo _messages = new();
    private readonly Memo _stacks = new();
    private int _scrubsLeft;

    public void BeginPass()
    {
        _scrubsLeft = TelemetryErrorLimits.MaxScrubsPerPass;
    }

    public bool TryCleanMessage(string raw, out string clean)
    {
        return TryClean(_messages, raw, TelemetryLimits.MaxMessageLength, out clean);
    }

    // The contract has no empty stack: without one the field is absent, the clean text is null.
    public bool TryCleanStack(string raw, out string clean)
    {
        clean = null;
        return string.IsNullOrEmpty(raw) || TryClean(_stacks, raw, TelemetryLimits.MaxStackLength, out clean);
    }

    // False: no budget in this pass for a new text.
    private bool TryClean(Memo memo, string raw, int limit, out string clean)
    {
        var cut = TelemetryLimits.Cut(raw, limit);

        if (memo.TryGet(cut, out clean))
            return true;

        if (_scrubsLeft == 0)
            return false;

        _scrubsLeft--;
        clean = TelemetryLimits.Cut(Scrub(cut), limit);
        memo.Add(cut, clean);
        return true;
    }

    // The reaction to a text the expressions choke on: the record stays, without the text. Never the raw one.
    private static string Scrub(string text)
    {
        try
        {
            return TelemetryScrubber.Scrub(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return _tooSlow;
        }
    }

    private class Memo
    {
        private readonly Dictionary<string, string> _entries = new(TelemetryErrorLimits.MaxMemoTexts);
        private readonly string[] _keys = new string[TelemetryErrorLimits.MaxMemoTexts];
        private int _next;

        public bool TryGet(string key, out string value)
        {
            return _entries.TryGetValue(key, out value);
        }

        public void Add(string key, string value)
        {
            var oldest = _keys[_next];

            if (oldest != null)
                _entries.Remove(oldest);

            _keys[_next] = key;
            _entries[key] = value;
            _next = (_next + 1) % _keys.Length;
        }
    }
}
