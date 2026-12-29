namespace Global.UI;

// How the children are placed along the layout axis.
public enum DesignMainAxisMode
{
    // Items keep their size, the gap between them is exactly spacing,
    // the whole block is aligned by the main axis pivot.
    Group,

    // Items keep their size, the free space is split evenly between them.
    Distribute,

    // Items are resized so the content fills the container.
    Fill
}
