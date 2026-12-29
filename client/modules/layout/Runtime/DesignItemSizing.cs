namespace Global.UI;

// Per child override of the size it takes along the layout axis.
public enum DesignItemSizing
{
    // Keep the size the child already has.
    Preferred,

    // Take a fraction (0..1) of the container size.
    Percent,

    // Share the free space with other weighted items. Used by DesignMainAxisMode.Fill.
    Weight,

    // The child is not laid out at all.
    Ignore
}
