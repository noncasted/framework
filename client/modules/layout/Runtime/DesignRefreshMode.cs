namespace Global.UI;

public enum DesignRefreshMode
{
    // Rebuild when the container, its children or their sizes change.
    OnChange,

    EveryFrame,

    // Rebuild only on an explicit Rebuild() call (still previews in the editor).
    Manual
}
