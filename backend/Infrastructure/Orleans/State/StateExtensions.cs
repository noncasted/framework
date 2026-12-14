namespace Infrastructure.State;

public static class StateExtensions
{
    extension<T>(State<T> state) where T : class, IDirectStateValue, new()
    {
        public async Task Write(Action<T> action)
        {
            await state.Read();
            action(state.Value);
            await state.Write();
        }

        public async Task<T> Update(Action<T> action)
        {
            await state.Read();
            action(state.Value);
            await state.Write();

            return state.Value;
        }

        public async Task<T> ReadValue()
        {
            await state.Read();
            return state.Value;
        }

        public async Task<TResult> Read<TResult>(Func<T, TResult> func)
        {
            await state.Read();
            return func(state.Value);
        }
    }
}
