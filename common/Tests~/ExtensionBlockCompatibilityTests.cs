using FluentAssertions;
using Internal;
using Xunit;

namespace Framework.Common.Tests;

public class ExtensionBlockCompatibilityTests
{
    [Fact]
    public void LifetimeExtensions_StaticAndExtensionCalls_Match()
    {
        var parent = new Lifetime();
        var other = new Lifetime();

        var childExt = parent.Child();
        var childStatic = LifetimeExtensions.Child(parent);
        var interExt = parent.Intersect(other);
        var interStatic = LifetimeExtensions.Intersect(parent, other);

        childExt.IsTerminated.Should().BeFalse();
        childStatic.IsTerminated.Should().BeFalse();
        interExt.IsTerminated.Should().BeFalse();
        interStatic.IsTerminated.Should().BeFalse();

        other.Terminate();

        interExt.IsTerminated.Should().BeTrue();
        interStatic.IsTerminated.Should().BeTrue();
        childExt.IsTerminated.Should().BeFalse();
        childStatic.IsTerminated.Should().BeFalse();

        parent.Terminate();

        childExt.IsTerminated.Should().BeTrue();
        childStatic.IsTerminated.Should().BeTrue();
    }

    [Fact]
    public void LifetimedValueExtensions_StaticAndExtensionCalls_Match()
    {
        var lifetime = new Lifetime();
        var prop = new ViewableProperty<string>("a");
        var seenExt = new List<string>();
        var seenStatic = new List<string>();

        prop.ViewNotNull(lifetime, v => seenExt.Add(v));
        LifetimedValueExtensions.ViewNotNull(prop, lifetime, v => seenStatic.Add(v));

        prop.Set(null!);
        prop.Set("b");

        seenExt.Should().Equal("a", "b");
        seenStatic.Should().Equal("a", "b");

        var flag = new ViewableProperty<bool>(false);
        var trueExt = 0;
        var trueStatic = 0;

        flag.AdviseTrue(lifetime, () => trueExt++);
        LifetimedValueExtensions.AdviseTrue(flag, lifetime, () => trueStatic++);

        flag.Set(true);

        trueExt.Should().Be(1);
        trueStatic.Should().Be(1);
    }

    [Fact]
    public void ViewablePropertyAndCollections_StaticAndExtensionCalls_Match()
    {
        var counter = new ViewableProperty<int>(10);
        counter.Increase();
        ViewablePropertyExtensions.Increase(counter);
        ViewablePropertyExtensions.Add(counter, 3);
        counter.Value.Should().Be(15);

        var lifetime = new Lifetime();
        var list = new ViewableList<int>();
        var listItemsExt = new List<int>();
        var listItemsStatic = new List<int>();

        list.View(lifetime, (_, v) => listItemsExt.Add(v));
        ViewableListExtensions.View(list, lifetime, (_, v) => listItemsStatic.Add(v));

        list.Add(7);
        listItemsExt.Should().Equal(7);
        listItemsStatic.Should().Equal(7);

        var dict = new ViewableDictionary<string, int>();
        var dictValuesExt = new List<int>();
        var dictValuesStatic = new List<int>();

        dict.View(lifetime, (_, _, v) => dictValuesExt.Add(v));
        ViewableDictionaryExtensions.View(dict, lifetime, (_, _, v) => dictValuesStatic.Add(v));

        dict.Add("k", 42);
        dictValuesExt.Should().Equal(42);
        dictValuesStatic.Should().Equal(42);
    }
}
