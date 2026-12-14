using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Internal;

public static class ProgressionExtensions
{
    extension(IUpdater updater)
    {
        public IUpdateProgression CreateProgression(
            IReadOnlyLifetime lifetime,
            float time,
            Action<float> callback,
            ProgressionLoop loop = ProgressionLoop.Frame)
        {
            return loop switch
            {
                ProgressionLoop.Frame => new UpdateUpdateProgression(lifetime, updater, time, callback),
                ProgressionLoop.Fixed => new FixedUpdateProgression(lifetime, updater, time, callback),
                _ => throw new ArgumentOutOfRangeException(nameof(loop), loop, null)
            };
        }

        public async UniTask Progression(
            IReadOnlyLifetime lifetime,
            float time,
            Action<float> callback,
            ProgressionLoop loop = ProgressionLoop.Frame)
        {
            var handle = updater.CreateProgression(lifetime, time, callback, loop);
            await handle.Process();
        }

        public UniTask CurveProgression(
            IReadOnlyLifetime lifetime,
            AnimationCurve curve,
            float time,
            Action<float> callback)
        {
            return updater.Progression(lifetime, time, Callback);

            void Callback(float progress)
            {
                var factor = curve.Evaluate(progress);
                callback?.Invoke(factor);
            }
        }

        public UniTask CurveProgression(IReadOnlyLifetime lifetime, ICurveDefinition curve, Action<float> callback)
        {
            return updater.CurveProgression(lifetime, curve.Animation, curve.Time, callback);
        }
    }
}