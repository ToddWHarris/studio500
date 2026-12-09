namespace Studio500.View.Comms;

/// <summary>0.3.12.8: size, position, chrome and behavior defaults for Popup screens.
/// Null properties on ScreenDef keep older project JSON compact (older confirm / pin popups stay unchanged on disk).</summary>
public static class PopupLayout
{
    public const int DefaultWidth = 480, DefaultHeight = 320;

    public static bool IsPopup(ScreenDef s) =>
        string.Equals(s.Kind, "popup", StringComparison.OrdinalIgnoreCase);

    public static int Width(ScreenDef s) => s.Width > 0 ? s.Width : DefaultWidth;
    public static int Height(ScreenDef s) => s.Height > 0 ? s.Height : DefaultHeight;
    public static bool Centered(ScreenDef s) => s.Centered ?? true;
    public static int X(ScreenDef s) => s.X ?? 0;
    public static int Y(ScreenDef s) => s.Y ?? 0;
    public static bool Modal(ScreenDef s) => s.Modal ?? true;
    public static bool CloseOnOutsideTap(ScreenDef s) => s.CloseOnOutsideTap ?? false;
    public static bool ShowCloseButton(ScreenDef s) => s.ShowCloseButton ?? true;
    public static bool ShowTitleBar(ScreenDef s) => s.ShowTitleBar ?? true;
    public static int BorderThickness(ScreenDef s) => Math.Clamp(s.BorderThickness ?? 1, 0, 12);
}
