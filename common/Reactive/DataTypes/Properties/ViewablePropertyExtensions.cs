using System;

namespace Internal;

public static class ViewablePropertyExtensions
{
    extension(ViewableProperty<int> property)
    {
        // The value is clamped before it is set: the listeners never see one over the maximum.
        public int AddClampMax(int add, int maxValue)
        {
            var value = Math.Min(property.Value + add, maxValue);
            property.Set(value);
            return value;
        }

        public int Increase()
        {
            var value = property.Value + 1;
            property.Set(value);
            return value;
        }

        public int IncreaseClampMax(int maxValue)
        {
            return property.AddClampMax(1, maxValue);
        }

        public int Decrease()
        {
            var value = property.Value - 1;
            property.Set(value);
            return value;
        }

        public bool IsZero()
        {
            return property.Value == 0;
        }

        public void Add(int amount)
        {
            var currentValue = property.Value;
            property.Set(currentValue + amount);
        }

        public void Remove(int amount)
        {
            var currentValue = property.Value;
            property.Set(currentValue - amount);
        }
    }

    public static bool IsZero(this IViewableProperty<int> property)
    {
        return property.Value == 0;
    }
}