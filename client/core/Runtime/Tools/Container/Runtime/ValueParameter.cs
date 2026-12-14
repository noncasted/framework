using Unity.Scripting.LifecycleManagement;

namespace Internal;

// A value type passed to WithParameter stays typed until the constructor reads it. Only a consumer
// asking for object or an interface needs a box, shared by every such read of the registration.
internal abstract class ValueParameter
{
    public abstract object Boxed { get; }
    public abstract void Return();

    // Main-thread only, like the registration lists. An outstanding build owns its slot until MarkBuilt.
    [NoAutoStaticsCleanup]
    internal sealed class Slot<T> : ValueParameter
    {
        private static Slot<T> _free;
        private Slot<T> _next;
        private object _boxed;

        public T Value { get; private set; }
        public override object Boxed => _boxed ??= Value;

        public static Slot<T> Take(T value)
        {
            var slot = _free ?? new Slot<T>();
            _free = slot._next;
            slot._next = null;
            slot.Value = value;
            return slot;
        }

        public override void Return()
        {
            Value = default;
            _boxed = null;
            _next = _free;
            _free = this;
        }
    }
}
