using System;

namespace Internal;

internal readonly struct ContainerHole(int index, Type type, object value)
{
    public int Index { get; } = index;
    public Type Type { get; } = type;

    public object Value => value is ValueParameter parameter ? parameter.Boxed : value;

    public T Read<T>() => value is ValueParameter.Slot<T> slot ? slot.Value : (T)Value;

    public void Release()
    {
        if (value is ValueParameter parameter)
            parameter.Return();
    }
}
