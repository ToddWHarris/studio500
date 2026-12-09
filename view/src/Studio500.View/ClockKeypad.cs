using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>#15 (0.3.11) "Set date and time" keypad. Opened by tapping the banner clock (or a button with action
/// "setClock"). Shows the HMI time, the PC time and the source. Type 14 digits (yyyy MM dd HH mm ss), ENTER, then the
/// confirm step; more than a year from the PC clock asks a second time. CLEAR OFFSET goes back to the PC time. Only the
/// HMI clock offset changes, never the Linux clock. Below the set role a tap opens LOG ON; with clock source PLC the
/// keypad shows the PLC clock state and sets nothing.</summary>
public sealed class ClockKeypad
{
    public static ClockKeypad? Last;
    readonly Runtime _rt; readonly MainWindow _win;
    HmiClock Clock => _rt.Clock;
    public string Digits { get; private set; } = "";
    public string Stage { get; private set; } = "entry";   // entry, confirm, far, done, plc
    public string Message { get; private set; } = "";
    public DateTime? Pending { get; private set; }
    public StackPanel View { get; } = new() { Margin = new Thickness(24, 12), Spacing = 8 };
    readonly TextBlock _now = new() { FontSize = 15, Foreground = Hc.WText, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
    readonly TextBlock _display = new() { FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Hc.Live, HorizontalAlignment = HorizontalAlignment.Center, FontFeatures = FontFeatureCollection.Parse("tnum") };
    readonly TextBlock _msg = new() { FontSize = 15, Foreground = Hc.WMuted, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    readonly UniformGrid _keys = new() { Columns = 3, HorizontalAlignment = HorizontalAlignment.Center };
    readonly StackPanel _entryRow = new() { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
    readonly StackPanel _confirmRow = new() { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };
    readonly StackPanel _closeRow = new() { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };
    readonly Border _yes, _yesFar;

    /// <summary>Opens the keypad, or LOG ON first when the user is below the set role (and the source is not the PLC).</summary>
    public static void Open(Runtime rt, MainWindow win)
    {
        rt.Touch();
        if (!rt.Clock.PlcSource && rt.Role < rt.Clock.SetRole && rt.UserName is null) { Popups.Pin(rt, win, () => Open(rt, win)); return; }
        var k = new ClockKeypad(rt, win);
        Last = k;
        win.ShowPopup(win.PopupFrame("SET DATE AND TIME", k.View, close: false), 560, 700, [k.Tick]);
    }

    ClockKeypad(Runtime rt, MainWindow win)
    {
        _rt = rt; _win = win;
        View.Children.Add(_now);
        View.Children.Add(new Border { Height = 56, Background = Hc.Panel, BorderBrush = Hc.ButtonBorder, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(8), Child = _display });
        View.Children.Add(_msg);
        foreach (var key in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "CLR", "0", "BKSP" })
        {
            var kk = key;
            var b = ScreenRenderer.MakeButtonShell(140, 56, kk, null);
            b.Margin = new Thickness(4);
            b.PointerPressed += (_, _) => Press(kk);
            _keys.Children.Add(b);
        }
        View.Children.Add(_keys);
        Btn(_entryRow, "CANCEL", "CANCEL", 150); Btn(_entryRow, "CLEAR OFFSET", "CLEAROFFSET", 170); Btn(_entryRow, "ENTER", "ENTER", 150);
        Btn(_confirmRow, "BACK", "BACK", 180);
        _yes = ScreenRenderer.MakeButtonShell(240, 60, "YES, SET", null); _yes.PointerPressed += (_, _) => Press("YES"); _confirmRow.Children.Add(_yes);
        _yesFar = ScreenRenderer.MakeButtonShell(240, 60, "YES, SET ANYWAY", null); _yesFar.PointerPressed += (_, _) => Press("YES"); _confirmRow.Children.Add(_yesFar);
        Btn(_closeRow, "CLOSE", "CANCEL", 180);
        View.Children.Add(_entryRow); View.Children.Add(_confirmRow); View.Children.Add(_closeRow);
        if (Clock.PlcSource) { Stage = "plc"; }
        else if (Clock.SetRefusal(_rt.Role) is string why) { Stage = "plc"; Message = "Not allowed: " + why; }
        else Digits = Clock.Now.ToString("yyyyMMddHHmmss");
        Refresh();
    }

    void Btn(Panel row, string text, string key, double w) { var b = ScreenRenderer.MakeButtonShell(w, 60, text, null); b.PointerPressed += (_, _) => Press(key); row.Children.Add(b); }

    static string Masked(string d)
    {
        var t = d.PadRight(14, '_');
        return $"{t[..4]}-{t[4..6]}-{t[6..8]}  {t[8..10]}:{t[10..12]}:{t[12..14]}";
    }

    public string SourceText => Clock.Source switch
    {
        HmiClock.SourcePlc => "from the PLC clock (S:37-S:42)",
        HmiClock.SourceHmi => "set on the HMI (offset " + Fmt(Clock.Offset) + ")",
        _ => Clock.PlcSource ? "PC clock (no good PLC clock read yet)" : "PC clock",
    };

    static string Fmt(TimeSpan o) => (o < TimeSpan.Zero ? "-" : "+") + (o.Duration().TotalDays >= 1 ? $"{(int)o.Duration().TotalDays} d " : "") + o.Duration().ToString(@"hh\:mm\:ss");

    /// <summary>Header: HMI time, PC time and source (updated every second while open).</summary>
    public void Tick()
    {
        _now.Text = $"HMI time {Clock.Now:yyyy-MM-dd HH:mm:ss}, {SourceText}\nPC time {Clock.PcNow:yyyy-MM-dd HH:mm:ss}. The PC (Linux) clock is not changed.";
        if (Stage == "plc" && Clock.PlcSource)
            Message = "Time comes from the PLC (station clock source: PLC). Set the PLC clock in RSLogix 500; the HMI never writes S." + (Clock.PlcError is string e ? "\nLast PLC clock read ignored: " + e : "");
        _msg.Text = Message;
    }

    void Refresh()
    {
        _display.Text = Stage == "plc" ? Clock.Now.ToString("yyyy-MM-dd  HH:mm:ss") : Masked(Digits);
        bool confirm = Stage is "confirm" or "far";
        _keys.IsVisible = Stage == "entry"; _entryRow.IsVisible = Stage == "entry";
        _confirmRow.IsVisible = confirm; _closeRow.IsVisible = Stage == "plc";
        _yes.IsVisible = Stage != "far"; _yesFar.IsVisible = Stage == "far";
        Tick();
    }

    void Bad(string m) { Message = m; _msg.Foreground = Hc.P1; }

    public void Press(string key)
    {
        if (Stage == "done") return;
        if (Stage == "plc") { if (key == "CANCEL") { Stage = "done"; _win.ClosePopup(); } return; }
        _rt.Touch();
        switch (key)
        {
            case "CANCEL": Stage = "done"; _win.ClosePopup(); return;
            case "CLR": Digits = ""; Message = ""; break;
            case "BKSP": if (Digits.Length > 0) Digits = Digits[..^1]; break;
            case "BACK": Stage = "entry"; Message = ""; _msg.Foreground = Hc.WMuted; break;
            case "CLEAROFFSET":
            {
                if (Clock.Clear(_rt.Role, _rt.UserName) is string why) { Bad("Not changed: " + why); break; }
                Stage = "done"; _win.ClosePopup(); _win.Refresh(); return;
            }
            case "ENTER":
            {
                if (Digits.Length != 14) { Bad("Type all 14 digits: year, month, day, hours, minutes, seconds"); break; }
                var why = HmiClock.PlcTime([short.Parse(Digits[..4]), short.Parse(Digits[4..6]), short.Parse(Digits[6..8]), short.Parse(Digits[8..10]), short.Parse(Digits[10..12]), short.Parse(Digits[12..14])], out var t);
                if (why is not null) { Bad("Not a date and time: " + why); break; }
                if (t.Year < 2000 || t.Year > 2099) { Bad("Not set: year must be 2000 to 2099"); break; }
                Pending = t;
                Stage = "confirm"; _msg.Foreground = Hc.WText;
                Message = $"Set the HMI time from {Clock.Now:yyyy-MM-dd HH:mm:ss} to {t:yyyy-MM-dd HH:mm:ss}?";
                break;
            }
            case "YES":
                if (Pending is not DateTime p) break;
                if (Stage == "confirm" && Clock.IsFar(p))
                {
                    Stage = "far"; _msg.Foreground = Hc.P1;
                    Message = $"{p:yyyy-MM-dd HH:mm:ss} is more than 1 year from the PC clock ({Clock.PcNow:yyyy-MM-dd}). Set it anyway?";
                    break;
                }
                if (Clock.Set(p, _rt.Role, _rt.UserName, farConfirmed: Stage == "far") is string err) { Stage = "entry"; Bad("Not set: " + err); break; }
                Stage = "done"; _win.ClosePopup(); _win.Refresh(); return;
            default:
                if (key.Length == 1 && char.IsDigit(key[0]) && Digits.Length < 14) { Digits += key; Message = ""; _msg.Foreground = Hc.WMuted; }
                break;
        }
        Refresh();
    }
}
