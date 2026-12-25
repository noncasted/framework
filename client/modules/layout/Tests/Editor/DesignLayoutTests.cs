using System;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Global.UI.Tests;

public class DesignLayoutTests
{
    [Test]
    public void NewLayout_HasPadding()
    {
        var gameObject = new GameObject("layout", typeof(RectTransform));

        try
        {
            Assert.IsNotNull(gameObject.AddComponent<DesignContainer>().Padding);
        }
        finally
        {
            Object.DestroyImmediate(gameObject);
        }
    }

    // No padding is an error of the caller, not a zero padding.
    [Test]
    public void SetPaddingNull_Throws()
    {
        var gameObject = new GameObject("layout", typeof(RectTransform));

        try
        {
            var layout = gameObject.AddComponent<DesignContainer>();

            Assert.Throws<ArgumentNullException>(() => layout.SetPadding(null));
        }
        finally
        {
            Object.DestroyImmediate(gameObject);
        }
    }

    [Test]
    public void Padding_ReturnsDefensiveCopy_AndSetPaddingCopiesInput()
    {
        var gameObject = new GameObject("layout", typeof(RectTransform));

        try
        {
            var layout = gameObject.AddComponent<DesignContainer>();
            var input = new RectOffset(10, 20, 30, 40);
            layout.SetPadding(input);

            input.left = 999;
            var read = layout.Padding;
            read.right = 888;

            Assert.AreEqual(10, layout.Padding.left);
            Assert.AreEqual(20, layout.Padding.right);
            Assert.AreEqual(30, layout.Padding.top);
            Assert.AreEqual(40, layout.Padding.bottom);
        }
        finally
        {
            Object.DestroyImmediate(gameObject);
        }
    }

    [Test]
    public void PercentItem_WithFitExpandAndShrink_Converges()
    {
        var root = CreateRect("container", new Vector2(100f, 100f));

        try
        {
            var container = root.gameObject.AddComponent<DesignContainer>();
            container.SetAxis(DesignAxis.Vertical);
            container.SetPivot(DesignHorizontalPivot.Left, DesignVerticalPivot.Top);
            container.SetFit(DesignContainerFit.None, DesignContainerFit.ExpandAndShrink);

            var fixedChild = CreateRect("fixed", new Vector2(100f, 100f), root);
            var percentChild = CreateRect("percent", new Vector2(100f, 10f), root);
            percentChild.gameObject.AddComponent<DesignItem>().SetSizing(DesignItemSizing.Percent, 0.5f);

            container.Rebuild();

            Assert.AreEqual(200f, root.rect.height, 0.05f);
            Assert.AreEqual(100f, fixedChild.rect.height, 0.05f);
            Assert.AreEqual(100f, percentChild.rect.height, 0.05f);
        }
        finally
        {
            Object.DestroyImmediate(root.gameObject);
        }
    }

    [Test]
    public void DivergentPercentItems_WithExpand_Throws()
    {
        var root = CreateRect("container", new Vector2(100f, 100f));

        try
        {
            var container = root.gameObject.AddComponent<DesignContainer>();
            container.SetAxis(DesignAxis.Vertical);
            container.SetFit(DesignContainerFit.None, DesignContainerFit.Expand);

            var first = CreateRect("first", new Vector2(100f, 10f), root);
            first.gameObject.AddComponent<DesignItem>().SetSizing(DesignItemSizing.Percent, 0.6f);

            var second = CreateRect("second", new Vector2(100f, 10f), root);
            second.gameObject.AddComponent<DesignItem>().SetSizing(DesignItemSizing.Percent, 0.6f);

            Assert.Throws<InvalidOperationException>(container.Rebuild);
        }
        finally
        {
            Object.DestroyImmediate(root.gameObject);
        }
    }

    [Test]
    public void CrossFit_ExcludesStretchChildren_AndKeepsSizeWhenAllStretch()
    {
        var root = CreateRect("container", new Vector2(400f, 200f));

        try
        {
            var container = root.gameObject.AddComponent<DesignContainer>();
            container.SetAxis(DesignAxis.Vertical);
            container.SetCrossAxis(DesignCrossAxisMode.Stretch);
            container.SetFit(DesignContainerFit.ExpandAndShrink, DesignContainerFit.None);

            var stretched = CreateRect("stretched", new Vector2(350f, 50f), root);

            container.Rebuild();
            Assert.AreEqual(400f, root.rect.width, 0.01f, "all-Stretch children should keep current cross size");

            var kept = CreateRect("kept", new Vector2(120f, 50f), root);
            kept.gameObject.AddComponent<DesignItem>().SetCrossAxis(DesignCrossAxisMode.Keep);

            container.Rebuild();
            Assert.AreEqual(120f, root.rect.width, 0.01f, "Stretch child should not hold cross fit open");
            Assert.AreEqual(120f, stretched.rect.width, 0.01f);
        }
        finally
        {
            Object.DestroyImmediate(root.gameObject);
        }
    }

    [Test]
    public void NestedContainerWithFit_InsideGrid_DoesNotOverflowCell()
    {
        var root = CreateRect("grid", new Vector2(300f, 300f));

        try
        {
            var grid = root.gameObject.AddComponent<DesignGrid>();
            grid.SetPivot(DesignHorizontalPivot.Left, DesignVerticalPivot.Top);
            grid.SetConstraint(DesignGridConstraint.FixedColumnCount, 2);
            grid.SetCellSize(new Vector2(100f, 100f));

            var nestedRect = CreateRect("nested", new Vector2(100f, 100f), root);
            var nested = nestedRect.gameObject.AddComponent<DesignContainer>();
            nested.SetAxis(DesignAxis.Vertical);
            nested.SetFit(DesignContainerFit.ExpandAndShrink, DesignContainerFit.ExpandAndShrink);
            CreateRect("big", new Vector2(250f, 250f), nestedRect);

            var sibling = CreateRect("sibling", new Vector2(100f, 100f), root);

            grid.Rebuild();

            Assert.AreEqual(100f, nestedRect.rect.width, 0.01f);
            Assert.AreEqual(100f, nestedRect.rect.height, 0.01f);
            Assert.AreEqual(100f, sibling.anchoredPosition.x, 0.01f);
        }
        finally
        {
            Object.DestroyImmediate(root.gameObject);
        }
    }

    [Test]
    public void NestedGridHeightFit_InsideStretchedContainer_ReflowsWithoutSiblingOverlap()
    {
        var root = CreateRect("container", new Vector2(200f, 400f));

        try
        {
            var container = root.gameObject.AddComponent<DesignContainer>();
            container.SetAxis(DesignAxis.Vertical);
            container.SetPivot(DesignHorizontalPivot.Left, DesignVerticalPivot.Top);
            container.SetCrossAxis(DesignCrossAxisMode.Stretch);
            container.SetFit(DesignContainerFit.None, DesignContainerFit.ExpandAndShrink);

            // Starts wide (400px -> 4 cols x 1 row = 100px tall), shrinks to 200px when stretched (2 cols x 2 rows = 200px tall).
            var nestedGridRect = CreateRect("nested-grid", new Vector2(400f, 100f), root);
            var nestedGrid = nestedGridRect.gameObject.AddComponent<DesignGrid>();
            nestedGrid.SetFlow(DesignGridFlow.Vertical);
            nestedGrid.SetConstraint(DesignGridConstraint.Flexible);
            nestedGrid.SetCellSize(new Vector2(100f, 100f));
            nestedGrid.SetFit(DesignContainerFit.None, DesignContainerFit.ExpandAndShrink);

            for (var i = 0; i < 4; i++)
                CreateRect("cell-" + i, new Vector2(100f, 100f), nestedGridRect);

            var sibling = CreateRect("sibling", new Vector2(100f, 50f), root);

            container.Rebuild();

            Assert.AreEqual(200f, nestedGridRect.rect.width, 0.01f);
            Assert.AreEqual(200f, nestedGridRect.rect.height, 0.01f);
            Assert.AreEqual(-200f, sibling.anchoredPosition.y, 0.01f, "sibling overlapped the grown nested grid");
            Assert.AreEqual(250f, root.rect.height, 0.01f);
        }
        finally
        {
            Object.DestroyImmediate(root.gameObject);
        }
    }

    private static RectTransform CreateRect(string name, Vector2 size, RectTransform parent = null)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;

        if (parent != null)
            rect.SetParent(parent, false);

        rect.sizeDelta = size;
        return rect;
    }
}
