namespace InkTag.Gui.ViewModels;

/// <summary>
/// Responsive layout tier for the main window, derived from its width.
/// </summary>
public enum WindowWidthTier
{
    /// <summary>Everything inline with full labels.</summary>
    Full,

    /// <summary>Icon-only secondary toolbar buttons, two-row filter bar, narrower inspector.</summary>
    Compact,

    /// <summary>Rail and Inspector become overlays on top of the grid.</summary>
    Narrow
}

public static class WindowWidthTiers
{
    public const double FullMinWidth = 1300;
    public const double CompactMinWidth = 1000;

    public static WindowWidthTier FromWidth(double width) =>
        width >= FullMinWidth ? WindowWidthTier.Full :
        width >= CompactMinWidth ? WindowWidthTier.Compact :
        WindowWidthTier.Narrow;
}
