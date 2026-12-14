using System;

namespace Internal;

// An ordered, typed view over the build's pooled targets. Only the generated constructor can consume it
// before the buffer goes back to the pool. Repeated Inject sites of one type share one loop.
public readonly ref struct InjectionTargets<T>
{
    internal InjectionTargets(ReadOnlySpan<object> targets)
    {
        for (var i = 0; i < targets.Length; i++)
        {
            if (targets[i] is T)
            {
                _targets = targets[i..];
                return;
            }
        }

        throw new InvalidOperationException($"No injections of type {typeof(T).FullName}.");
    }

    private readonly ReadOnlySpan<object> _targets;

    public Enumerator GetEnumerator() => new(_targets);

    public ref struct Enumerator
    {
        internal Enumerator(ReadOnlySpan<object> targets)
        {
            _targets = targets;
            _index = -1;
        }

        private readonly ReadOnlySpan<object> _targets;
        private int _index;

        public readonly T Current => (T)_targets[_index];

        public bool MoveNext()
        {
            while (++_index < _targets.Length)
            {
                if (_targets[_index] is T)
                    return true;
            }

            return false;
        }
    }
}
