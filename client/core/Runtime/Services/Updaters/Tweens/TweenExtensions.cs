using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Internal;

// Tweens over the time of the updater. Each lives while the given lifetime lives: its termination stops the
// tween at the current value and cancels the task. A tween nobody awaits is started with NoAwait().
public static class TweenExtensions
{
    extension(IUpdater updater)
    {
        // callback gets the eased share of the way: 0 at the start, exactly 1 on the last call.
        public UniTask Tween(IReadOnlyLifetime lifetime, float time, EaseType ease, Action<float> callback)
        {
            if (time < 0f || float.IsNaN(time))
                throw new ArgumentOutOfRangeException(nameof(time), time, "The time of a tween is negative");

            if (time == 0f)
            {
                if (lifetime.IsTerminated)
                    return UniTask.FromCanceled(lifetime.Token);

                callback.Invoke(Easing.Evaluate(ease, 1f));
                return UniTask.CompletedTask;
            }

            return updater.Progression(lifetime, time, Callback);

            void Callback(float progress)
            {
                callback.Invoke(Easing.Evaluate(ease, progress));
            }
        }

        public UniTask Tween(
            IReadOnlyLifetime lifetime,
            float time,
            AnimationCurve curve,
            Action<float> callback)
        {
            if (time < 0f || float.IsNaN(time))
                throw new ArgumentOutOfRangeException(nameof(time), time, "The time of a tween is negative");

            if (time == 0f)
            {
                if (lifetime.IsTerminated)
                    return UniTask.FromCanceled(lifetime.Token);

                callback.Invoke(curve.Evaluate(1f));
                return UniTask.CompletedTask;
            }

            return updater.Progression(lifetime, time, Callback);

            void Callback(float progress)
            {
                callback.Invoke(curve.Evaluate(progress));
            }
        }

        public UniTask Move(
            IReadOnlyLifetime lifetime,
            Transform target,
            Vector3 position,
            float time,
            EaseType ease = EaseType.OutQuad)
        {
            var start = target.position;

            return updater.Tween(lifetime, time, ease,
                factor => target.position = Vector3.LerpUnclamped(start, position, factor));
        }

        // A tween of one axis does not touch the others, so X and Y can run in parallel.
        public UniTask MoveX(
            IReadOnlyLifetime lifetime,
            Transform target,
            float x,
            float time,
            EaseType ease = EaseType.OutQuad)
        {
            var start = target.position.x;

            return updater.Tween(lifetime, time, ease, Apply);

            void Apply(float factor)
            {
                var position = target.position;
                position.x = Mathf.LerpUnclamped(start, x, factor);
                target.position = position;
            }
        }

        public UniTask MoveY(
            IReadOnlyLifetime lifetime,
            Transform target,
            float y,
            float time,
            EaseType ease = EaseType.OutQuad)
        {
            var start = target.position.y;

            return updater.Tween(lifetime, time, ease, Apply);

            void Apply(float factor)
            {
                var position = target.position;
                position.y = Mathf.LerpUnclamped(start, y, factor);
                target.position = position;
            }
        }

        public UniTask LocalMoveX(
            IReadOnlyLifetime lifetime,
            Transform target,
            float x,
            float time,
            EaseType ease = EaseType.OutQuad)
        {
            var start = target.localPosition.x;

            return updater.Tween(lifetime, time, ease, Apply);

            void Apply(float factor)
            {
                var position = target.localPosition;
                position.x = Mathf.LerpUnclamped(start, x, factor);
                target.localPosition = position;
            }
        }

        // The rotation takes the shortest arc.
        public UniTask Rotate(
            IReadOnlyLifetime lifetime,
            Transform target,
            Quaternion rotation,
            float time,
            EaseType ease = EaseType.OutQuad)
        {
            var start = target.rotation;

            return updater.Tween(lifetime, time, ease,
                factor => target.rotation = Quaternion.SlerpUnclamped(start, rotation, factor));
        }

        public UniTask LocalRotate(
            IReadOnlyLifetime lifetime,
            Transform target,
            Quaternion rotation,
            float time,
            EaseType ease = EaseType.OutQuad)
        {
            var start = target.localRotation;

            return updater.Tween(lifetime, time, ease,
                factor => target.localRotation = Quaternion.SlerpUnclamped(start, rotation, factor));
        }

        public UniTask Scale(
            IReadOnlyLifetime lifetime,
            Transform target,
            Vector3 scale,
            float time,
            EaseType ease = EaseType.OutQuad)
        {
            var start = target.localScale;

            return updater.Tween(lifetime, time, ease,
                factor => target.localScale = Vector3.LerpUnclamped(start, scale, factor));
        }

        // A shake around the start position: random offsets within strength per axis fade out towards the end, on
        // the last frame the target returns to its place. vibrato is the number of offsets per second.
        public UniTask ShakePosition(
            IReadOnlyLifetime lifetime,
            Transform target,
            float time,
            Vector3 strength,
            int vibrato)
        {
            if (time < 0f || float.IsNaN(time))
                throw new ArgumentOutOfRangeException(nameof(time), time, "The time of a shake is negative");

            var start = target.position;
            var count = Mathf.Max(2, Mathf.CeilToInt(vibrato * time));
            var offsets = new Vector3[count + 1];

            for (var i = 1; i < count; i++)
            {
                var fade = 1f - (float)i / count;
                var direction = UnityEngine.Random.insideUnitCircle.normalized;
                offsets[i] = new Vector3(direction.x * strength.x, direction.y * strength.y, 0f) * fade;
            }

            return updater.Tween(lifetime, time, EaseType.Linear, Apply);

            void Apply(float factor)
            {
                var scaled = factor * count;
                var segment = Mathf.Min(Mathf.FloorToInt(scaled), count - 1);
                var offset = Vector3.Lerp(offsets[segment], offsets[segment + 1], scaled - segment);
                target.position = start + offset;
            }
        }
    }
}
