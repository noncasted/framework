using System;
using Cysharp.Threading.Tasks;

namespace Internal;

public static class UpdatableActionExtensions
{
    extension(IUpdater updater)
    {
        public UniTask RunFixedAction(IReadOnlyLifetime lifetime, Func<bool> predicate, Action<float> callback)
        {
            var action = new FixedUpdatableActions(lifetime, updater, callback, predicate);
            return action.Process();
        }

        public UniTask RunUpdateAction(IReadOnlyLifetime lifetime, Func<bool> predicate, Action<float> callback)
        {
            var action = new UpdatableAction(lifetime, updater, callback, predicate);
            return action.Process();
        }

        public UniTask RunUpdateAction(IReadOnlyLifetime lifetime, Action<float> callback)
        {
            var action = new UpdatableAction(lifetime, updater, callback, () => true);
            return action.Process();
        }

        // Every PostUpdate with the delta until the lifetime ends, nothing to await: the drawing of a state on the lifetime
        // of its handle. A callback that throws is reported by the updater and called again on the next frame.
        public void RunPostUpdate(IReadOnlyLifetime lifetime, Action<float> callback)
        {
            updater.Add(lifetime, new PostUpdatableAction(callback));
        }

        // Waits the time of the updater (the sum of its deltas: a paused updater does not move it).
        // The end of the lifetime cancels it (OperationCanceledException).
        public UniTask RunDelay(IReadOnlyLifetime lifetime, float time)
        {
            if (time < 0f || float.IsNaN(time))
                throw new ArgumentOutOfRangeException(nameof(time), time, "The time of a delay is negative");

            var action = new TimedUpdatableAction(lifetime, updater, time, null);
            return action.Process();
        }

        public UniTask RunUpdateAction(IReadOnlyLifetime lifetime, float time, Action<float> callback)
        {
            // The time of the updater, as RunDelay: Time.time goes on while the updater is paused or slowed down.
            if (time < 0f || float.IsNaN(time))
                throw new ArgumentOutOfRangeException(nameof(time), time, "The time of an update action is negative");

            var action = new TimedUpdatableAction(lifetime, updater, time, callback);
            return action.Process();
        }
    }
}