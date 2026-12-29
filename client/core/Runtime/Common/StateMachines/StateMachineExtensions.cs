using System;
using Internal;

namespace Internal;

public static class StateMachineExtensions
{
    extension<T>(IViewableProperty<T> property)
    {
        public void View(IStateHandle stateHandle, Action listener) => property.View(stateHandle.Lifetime, listener);

        public void View(IStateHandle stateHandle, Action<T> listener) => property.View(stateHandle.Lifetime, listener);

        public void View(IStateHandle stateHandle, Action<IReadOnlyLifetime, T> listener) => property.View(stateHandle.Lifetime, listener);
    }

    // Exits the state when lifetime terminates, for example when an external object
    // the state works with is destroyed. The subscription lives while the state is active.
    public static void ExitOnTermination(this IStateHandle stateHandle, IReadOnlyLifetime lifetime)
    {
        Action exit = stateHandle.Exit;
        lifetime.Listen(exit);
        stateHandle.Lifetime.Listen(() => lifetime.RemoveListener(exit));
    }
}
