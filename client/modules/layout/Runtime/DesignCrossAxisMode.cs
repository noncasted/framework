namespace Global.UI;

// How the children are sized across the layout axis.
public enum DesignCrossAxisMode
{
    // The child keeps its own size and is aligned by the cross axis pivot.
    Keep,

    // The child is stretched to the container size minus padding.
    Stretch
}
