using Avalonia.Controls;
using Avalonia.Styling;

namespace Studio500.View;

/// <summary>0.3.11.2: the Studio 500 View window icon (the Launcher's View tile, studio500-hmi-32.png, redrawn at 16 to
/// 256 px). Without it Avalonia on Linux X11 sets no _NET_WM_ICON and some desktops show a generic gear on the
/// taskbar and in alt-tab. A style sets it on every Window (MainWindow, Designer, wizard, browsers and the small
/// Confirm / Alert dialogs) so a new dialog cannot be missed.</summary>
static class AppIcon
{
    public const int Size = 128;   // Avalonia X11 sends one 128x128 _NET_WM_ICON; hand it the 128 px drawing
    static WindowIcon? _icon;

    public static string ResourceName(int size = Size) => $"Studio500.View.Assets.studio500-view-{size}.png";

    public static WindowIcon? Icon
    {
        get
        {
            if (_icon is not null) return _icon;
            try
            {
                using var s = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName());
                if (s is null) return null;
                _icon = new WindowIcon(s);
            }
            catch { _icon = null; }
            return _icon;
        }
    }

    public static Style WindowStyle()
    {
        var st = new Style(x => x.Is<Window>());
        if (Icon is WindowIcon i) st.Setters.Add(new Setter(Window.IconProperty, i));
        return st;
    }
}
