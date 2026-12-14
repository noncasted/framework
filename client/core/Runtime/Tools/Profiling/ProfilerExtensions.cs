using System;
using Cysharp.Threading.Tasks;

namespace Internal;

public static class ProfilerExtensions
{
    extension(IProfilerScope parent)
    {
        /// <summary>
        /// Measures a nested operation on a specific scope, without the stack: needed where
        /// operations start in parallel (WhenAll) and stack nesting cannot be built.
        /// </summary>
        public async UniTask Measure(string name, UniTask task)
        {
            var scope = parent.Child(name);
            scope.Start();

            try
            {
                await task;
            }
            finally
            {
                scope.Stop();
            }
        }

        public async UniTask<T> Measure<T>(string name, UniTask<T> task)
        {
            var scope = parent.Child(name);
            scope.Start();

            try
            {
                return await task;
            }
            finally
            {
                scope.Stop();
            }
        }

        /// <summary>Same, but the task is created already under the started scope.</summary>
        public async UniTask Measure(string name, Func<UniTask> factory)
        {
            var scope = parent.Child(name);
            scope.Start();

            try
            {
                await factory.Invoke();
            }
            finally
            {
                scope.Stop();
            }
        }

        public async UniTask<T> Measure<T>(string name, Func<UniTask<T>> factory)
        {
            var scope = parent.Child(name);
            scope.Start();

            try
            {
                return await factory.Invoke();
            }
            finally
            {
                scope.Stop();
            }
        }

        /// <summary>
        /// Measures a step inside which unrelated code is measured: for the duration of the wait the span
        /// is made current, so nested measurements go into it rather than into the scope's stage.
        /// Suitable only for a linear chain - siblings running in parallel would nest here too.
        /// </summary>
        public async UniTask MeasureNested(string name, Func<UniTask> factory)
        {
            var scope = parent.Child(name);
            scope.Start();

            using (GameProfiler.Ambient(scope))
            {
                try
                {
                    await factory.Invoke();
                }
                finally
                {
                    scope.Stop();
                }
            }
        }

        public async UniTask<T> MeasureNested<T>(string name, Func<UniTask<T>> factory)
        {
            var scope = parent.Child(name);
            scope.Start();

            using (GameProfiler.Ambient(scope))
            {
                try
                {
                    return await factory.Invoke();
                }
                finally
                {
                    scope.Stop();
                }
            }
        }

        /// <summary>
        /// Closes an already open span when the task finishes: for measurements that
        /// open in one place and finish in another.
        /// </summary>
        public async UniTask Track(UniTask task)
        {
            try
            {
                await task;
            }
            finally
            {
                parent.Stop();
            }
        }

        public async UniTask<T> Track<T>(UniTask<T> task)
        {
            try
            {
                return await task;
            }
            finally
            {
                parent.Stop();
            }
        }

        public void Measure(string name, Action action)
        {
            var scope = parent.Child(name);
            scope.Start();

            try
            {
                action.Invoke();
            }
            finally
            {
                scope.Stop();
            }
        }
    }
}