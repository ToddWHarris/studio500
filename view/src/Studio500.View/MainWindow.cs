using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>1280 x 800 shell: header 0-64, alarm banner 64-104, content 104-720, nav bar 720-800 (HMI_Design_Standard_r2 section 2).</summary>
public sealed class MainWindow : Window
{
    public const int W = 1280, H = 800, ContentTop = 104, ContentH = 616;
    readonly Runtime _rt;
    readonly bool _testRun;
    /// <summary>Project screen size (station.json display; 1280 x 800 when the project has none) and the content height between the
    /// alarm line and the nav bar. The chrome and every popup are laid out for this size.</summary>
    readonly int _w, _h, _ch;
    readonly DisplayFit _fit;
    readonly bool _navTouch;
    public int DesignWidth => _w;
    public int DesignHeight => _h;
    readonly Canvas _root, _content, _overlay;
    readonly TextBlock _title = new(), _station = new(), _clock = new(), _user = new(), _comms = new(), _bannerText = new(), _bannerCount = new();
    readonly Border _commsChip = new(), _banner = new();
    readonly Dictionary<string, Border> _navButtons = new();
    readonly List<Action> _updaters = [];
    readonly List<Action> _overlayUpdaters = [];
    public string CurrentScreen { get; private set; } = "";
    readonly ScreenHistory _history = new();
    Border? _helpBtn, _backBtn, _fwdBtn, _prevBtn, _whyBtn;
    /// <summary>The banner clock text (tests).</summary>
    public string ClockText => _date.Text ?? "";
    int _tick;

    public MainWindow(Runtime rt, bool testRun = false) : this(rt, testRun, startPoller: true) { }

    /// <summary>startPoller = false only for the self tests (seeded values, no socket).</summary>
    internal MainWindow(Runtime rt, bool testRun, bool startPoller)
    {
        _rt = rt;
        _testRun = testRun;
        (_w, _h, _fit) = DisplaySettings.Resolve(rt.Project.Station);
        _navTouch = DisplaySettings.NavTouch(rt.Project.Station);
        _ch = DisplaySettings.ContentHeight(_h);
        _root = new Canvas { Width = _w, Height = _h, Background = Hc.Screen };
        _content = new Canvas { Width = _w, Height = _ch, ClipToBounds = true };
        _overlay = new Canvas { Width = _w, Height = _h, IsVisible = false };
        Title = (testRun ? "TEST RUN - " : "Studio 500 HMI - ") + rt.Project.Station.Title;
        Icon = AppIcon.Icon;   // 0.3.11.2 (the App style also sets it on every dialog)
        Width = _w; Height = _h; CanResize = false;
        Background = Hc.Screen;
        if (Program.FullScreen) { WindowState = WindowState.FullScreen; WindowDecorations = Avalonia.Controls.WindowDecorations.None; }
        else if (Program.Geometry is { } g && !testRun) WindowPlacement.PlaceAt(this, g.W, g.H, g.X, g.Y);
        else WindowPlacement.CenterOnScreen(this);
        Hc.ApplyTheme(RuntimeTheme.Parse(rt.Project.Station.Theme));
        BuildChrome();
        Canvas.SetTop(_content, ContentTop);
        _root.Children.Add(_content);
        _root.Children.Add(_overlay);
        // Screen size > what happens on a monitor that is not the project size: Scale with fixed aspect ratio (letterbox),
        // Stretch to fit, or Do not scale (1:1, centered).
        Content = new Viewbox { Stretch = _fit switch { DisplayFit.Stretch => Stretch.Fill, DisplayFit.Actual => Stretch.None, _ => Stretch.Uniform }, Child = _root, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        rt.Poller.Updated += () => Dispatcher.UIThread.Post(Refresh);
        AddHandler(PointerPressedEvent, (_, _) => _rt.Touch(), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && _overlay.IsVisible) { ClosePopup(); e.Handled = true; } };
        KeyDown += (_, e) => { foreach (var h in VdKeyHandlers.ToList()) h.Handler(e.Key, true); };
        KeyUp += (_, e) => { foreach (var h in VdKeyHandlers.ToList()) h.Handler(e.Key, false); };
        WireSystemTags();
        Navigate(rt.Project.Station.HomeScreen);
        if (startPoller) { rt.Poller.Start(); rt.StartClock(); }
        DispatcherTimer.Run(() => { UpdateClock(); if (_rt.CheckAutoLogout()) Navigate(CurrentScreen); CommsWatch(); WriteState(); return true; }, TimeSpan.FromSeconds(1));
    }

    // ---- Phase 3: system tags, project events, screen number report ----

    const string ClockRef = "::" + Expr.SysRef + "." + SystemTagCatalog.CurrentValue;

    /// <summary>The banner clock is a binding to ::Local:HMIDevice.DateTime.CurrentValue (same look as before).</summary>
    void UpdateClock()
    {
        var v = _rt.Bind.Read(ClockRef);
        _date.Text = v is long us ? SystemTagValues.FromMicros(us).ToString("yyyy-MM-dd HH:mm:ss") : "";
    }

    void WireSystemTags()
    {
        _rt.Sys.ScreenIdNow = () => CurrentScreen;
        _rt.Sys.Navigate = NavigateFromTag;
        _rt.Sys.Resolution = () => (_w, _h);
        _rt.Events.Execute = RunEventCommand;
    }

    /// <summary>Navigation asked by a system tag write or a project event (the PLC or an expression, not a touch). Same rules
    /// as the N7:10 follow: not while a popup is open and not away from LOGIN. A role-locked screen shows its lock.</summary>
    public string? NavigateFromTag(string id)
    {
        if (!_rt.Project.Screens.TryGetValue(id, out var s) || s.Kind != "screen") return $"no screen {id}";
        if (_overlay.IsVisible) return "a popup is open";
        if (CurrentScreen == "login" && !s.Id.Equals("login", StringComparison.OrdinalIgnoreCase)) return "the LOGIN screen is shown";
        if (!s.Id.Equals(CurrentScreen, StringComparison.OrdinalIgnoreCase)) Navigate(s.Id);
        return null;
    }

    string? RunEventCommand(ProjectEventDef e, ProjectEventCommand c)
    {
        switch (c.Type)
        {
            case "screenNavigate": return NavigateFromTag(c.Screen ?? "");
            case "write":
            {
                var v = _rt.Bind.Read(c.Value);
                if (v is null) return "no value (the expression has no data)";
                _ = _rt.WriteAsync(c.Target!, v);
                return null;
            }
            case "toggle": _ = _rt.ToggleAsync(c.Target!); return null;
            case "increment":
            {
                var cur = _rt.Value(c.Target);
                if (cur is null) return "no current value";
                _ = _rt.WriteAsync(c.Target!, Expr.Num(cur) + (c.By ?? 1));
                return null;
            }
            case "logoff": _rt.Logout(); Navigate(CurrentScreen); return null;
            case "ackAll": _rt.AckAll(); return null;
        }
        return "unknown command " + c.Type;
    }

    /// <summary>Report the screen number to a PLC word (station reportScreenNumberTo; off by default). Through the normal write
    /// check: the word must be a writable N word in tags.json, and the user's role must reach its Min role.</summary>
    void ReportScreen()
    {
        var (on, target) = _rt.Project.Station.ReportScreen();
        if (!on || target.Length == 0) return;
        _ = _rt.WriteAsync(target, (short)_rt.Sys.NumberOf(CurrentScreen));
    }


    // The poller only raises Updated after a good poll, so a dead PLC would leave the last good screen up. The 1 s timer
    // repaints when quality changes (NO COMMS pill, COMMS alarm) and keeps doing so while comms are down.
    Quality _lastQ = Quality.Good;
    void CommsWatch()
    {
        var q = _rt.Poller.Quality;
        if (q != _lastQ || q != Quality.Good) Refresh();
        _lastQ = q;
    }

    // N7:10 follow: the PLC MOVs a window number into N7:10 (EBPro global window control). We change screen when the
    // value CHANGES to a mapped value, so the operator can still leave the screen. Not while a popup is open or on LOGIN.
    object? _lastSel; public string? LastPlcScreen;
    void FollowPlcScreen()
    {
        var ps = _rt.Project.Station.PlcScreenSelect;
        if (ps is null || !ps.Follow || _rt.Poller.Quality != Quality.Good) return;
        var v = _rt.Value(ps.Word);
        if (v is null || Equals(v, _lastSel)) return;
        bool first = _lastSel is null; _lastSel = v;
        if (first && ps.FollowOnConnect != true) return;
        // 0.3.12.4: N selects the screen whose Number is N, then a legacy table row (older N7:10 map).
        string? id = null;
        try { id = SystemTagCatalog.ScreenForNumber(_rt.Project.Screens.Values, ps, Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture)); }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { }
        if (id is null) return;
        LastPlcScreen = id;
        if (_overlay.IsVisible || CurrentScreen == "login" || CurrentScreen == id) return;
        Navigate(id);
    }

    // Test hook: STUDIO500_VIEW_STATE_FILE=<path> writes what the operator sees (screen, user, banner, alarms, popup text) once a
    // second and on each refresh (max 3/s). Off unless the variable is set.
    static readonly string? StateFile = Studio500.View.Comms.ViewEnv.Get("STATE_FILE");
    DateTime _stateAt;
    void WriteState(bool force = true)
    {
        if (StateFile is null || (!force && (DateTime.UtcNow - _stateAt).TotalMilliseconds < 300)) return;
        _stateAt = DateTime.UtcNow;
        static List<string> Texts(Control c) => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(c)
            .OfType<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Length > 0).ToList();
        var o = new System.Text.Json.Nodes.JsonObject
        {
            ["t"] = DateTime.Now.ToString("HH:mm:ss.fff"), ["screen"] = CurrentScreen, ["title"] = _title.Text,
            ["user"] = _rt.UserName, ["role"] = _rt.Role, ["quality"] = _rt.Poller.Quality.ToString(), ["mode"] = _modeText.Text,
            ["banner"] = _bannerText.Text, ["plcScreen"] = LastPlcScreen, ["lastWriteError"] = _rt.LastWriteError,
            ["alarms"] = new System.Text.Json.Nodes.JsonArray(_rt.Alarms.Select(a => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                { ["id"] = a.Def.Id, ["msg"] = a.Message, ["acked"] = a.Acked, ["detail"] = a.Detail }).ToArray()),
            ["popup"] = _overlay.IsVisible ? new System.Text.Json.Nodes.JsonArray(Texts(_overlay).Select(x => (System.Text.Json.Nodes.JsonNode)x!).ToArray()) : null,
            ["content"] = new System.Text.Json.Nodes.JsonArray(Texts(_content).Take(80).Select(x => (System.Text.Json.Nodes.JsonNode)x!).ToArray()),
        };
        lock (_rt.WriteLog) o["writes"] = new System.Text.Json.Nodes.JsonArray(_rt.WriteLog.TakeLast(10).Select(x => (System.Text.Json.Nodes.JsonNode)x!).ToArray());
        try { File.WriteAllText(StateFile + ".tmp", o.ToJsonString()); File.Move(StateFile + ".tmp", StateFile, true); } catch { }
    }

    public Runtime Runtime => _rt;

    readonly Border _modePill = new(), _bannerStrip = new();
    readonly TextBlock _modeText = new(), _bannerActive = new(), _bannerUnack = new(), _date = new(), _status = new();
    readonly ContentControl _bannerIcon = new();
    readonly Border _missingBtn = new();
    /// <summary>0.3.12.1: Studio 500 Logic's 2x2 running-status indicator in the title strip, between ? and the comms pill.</summary>
    readonly RunningStatusIndicator _runInd = new();
    public RunningStatusIndicator RunIndicator => _runInd;
    readonly TextBlock _missingText = new();
    double _titleW;
    /// <summary>The TAGS NOT IN PLC item text while shown, else null (self tests).</summary>
    public string? MissingItem => _missingBtn.IsVisible ? _missingText.Text : null;
    readonly Border _viewBtn = new();
    readonly Dictionary<string, TextBlock> _navText = new();
    List<string> _statusTags = [];

    // r27 style chrome, scaled to 1280 x 800: title strip 0-64, alarm line 64-104, content 104-720, nav bar 720-800.
    void BuildChrome()
    {
        // Title strip: station name stacked above the screen title, optional Test Run, WHY NOT RUNNING?,
        // compact Back / Forward arrows, Help, comms pill, date. Positions come from TitleStripLayout
        // so the pill never covers Help (1280x800 window or fullscreen; also laid out at 1024).
        var header = new Border { Width = _w, Height = TitleStripLayout.Height, Background = Hc.Bar };
        var hc = new Canvas { Width = _w, Height = TitleStripLayout.Height };
        var L = TitleStripLayout.Compute(_testRun, _w);
        _station.Text = _rt.Project.Station.Title;
        _station.Foreground = Hc.BarMuted; _station.FontSize = TitleStripLayout.NameFont; _station.FontWeight = FontWeight.SemiBold;
        _station.Width = L.Name.W; _station.TextWrapping = TextWrapping.NoWrap; _station.TextTrimming = TextTrimming.CharacterEllipsis;
        Canvas.SetLeft(_station, L.Name.X); Canvas.SetTop(_station, L.Name.Y); hc.Children.Add(_station);
        _title.Foreground = Hc.BarText; _title.FontSize = TitleStripLayout.TitleFont; _title.FontWeight = FontWeight.Bold;
        _title.Width = L.Title.W; _title.TextWrapping = TextWrapping.NoWrap; _title.TextTrimming = TextTrimming.CharacterEllipsis;
        Canvas.SetLeft(_title, L.Title.X); Canvas.SetTop(_title, L.Title.Y); hc.Children.Add(_title);
        _backBtn = MakeHeaderArrow(forward: false, L.Back.W, L.Back.H);
        _backBtn.PointerPressed += (_, _) => { if (_history.Back() is string b) Navigate(b, record: false); };
        Canvas.SetLeft(_backBtn, L.Back.X); Canvas.SetTop(_backBtn, L.Back.Y); hc.Children.Add(_backBtn);
        _fwdBtn = MakeHeaderArrow(forward: true, L.Forward.W, L.Forward.H);
        _fwdBtn.PointerPressed += (_, _) => { if (_history.Forward() is string f) Navigate(f, record: false); };
        Canvas.SetLeft(_fwdBtn, L.Forward.X); Canvas.SetTop(_fwdBtn, L.Forward.Y); hc.Children.Add(_fwdBtn);
        _helpBtn = MakeHeaderButton(L.Help.W, L.Help.H, "Help");
        _helpBtn.PointerPressed += (_, _) => Popups.Help(_rt, this, CurrentScreen);
        Canvas.SetLeft(_helpBtn, L.Help.X); Canvas.SetTop(_helpBtn, L.Help.Y); hc.Children.Add(_helpBtn);
        // WHY? = "Waiting on" for the running program on every screen.
        var why = _whyBtn = MakeHeaderButton(L.Why.W, L.Why.H, "WHY NOT RUNNING?", 12);
        why.PointerPressed += (_, _) => Popups.WaitingOn(_rt, this, auto: false);
        Canvas.SetLeft(why, L.Why.X); Canvas.SetTop(why, L.Why.Y); hc.Children.Add(why);
        // #19 (0.3.10): amber TAGS NOT IN PLC (n) over the right end of the title, only while n > 0 and comms are good.
        _missingText.FontSize = 15; _missingText.FontWeight = FontWeight.Bold; _missingText.Foreground = Hc.Text;
        _missingText.HorizontalAlignment = HorizontalAlignment.Center; _missingText.VerticalAlignment = VerticalAlignment.Center;
        _missingBtn.Width = 230; _missingBtn.Height = 46; _missingBtn.Background = Hc.P3; _missingBtn.CornerRadius = new CornerRadius(Hc.BtnRadius);
        _missingBtn.BorderBrush = Hc.ButtonBorder; _missingBtn.BorderThickness = new Thickness(1); _missingBtn.Child = _missingText; _missingBtn.IsVisible = false;
        _missingBtn.Cursor = new Cursor(StandardCursorType.Hand);
        _missingBtn.PointerPressed += (_, _) => Popups.NotInPlc(_rt, this);
        _titleW = L.Title.W;
        Canvas.SetLeft(_missingBtn, L.Title.X + L.Title.W - 230); Canvas.SetTop(_missingBtn, L.Help.Y); hc.Children.Add(_missingBtn);
        _modeText.FontSize = 15; _modeText.FontWeight = FontWeight.Bold;
        _modeText.HorizontalAlignment = HorizontalAlignment.Center; _modeText.VerticalAlignment = VerticalAlignment.Center;
        _modeText.TextWrapping = TextWrapping.NoWrap; _modeText.TextAlignment = TextAlignment.Center;
        _modePill.Width = L.Pill.W; _modePill.Height = L.Pill.H; _modePill.Background = Hc.Accent; _modePill.Padding = new Thickness(4, 2);
        var mi = new Border { Child = _modeText }; _modePill.Child = mi;
        Canvas.SetLeft(_modePill, L.Pill.X); Canvas.SetTop(_modePill, L.Pill.Y); hc.Children.Add(_modePill);
        Canvas.SetLeft(_runInd, L.Run.X); Canvas.SetTop(_runInd, L.Run.Y); hc.Children.Add(_runInd);
        UpdateRunIndicator();
        var dt = new StackPanel { Width = L.Date.W, Spacing = 0 };
        _date.Foreground = Hc.BarText; _date.FontSize = 14; _date.FontWeight = FontWeight.Bold; _date.FontFeatures = FontFeatureCollection.Parse("tnum"); _date.HorizontalAlignment = HorizontalAlignment.Right;
        _user.Foreground = Hc.BarMuted; _user.FontSize = 14; _user.HorizontalAlignment = HorizontalAlignment.Right;
        dt.Children.Add(_date); dt.Children.Add(_user);
        // #15 (0.3.11): tap the clock to set the HMI date and time (same look; the Linux clock is never changed).
        _date.Cursor = new Cursor(StandardCursorType.Hand);
        _date.PointerPressed += (_, _) => ClockKeypad.Open(_rt, this);
        Canvas.SetLeft(dt, L.Date.X); Canvas.SetTop(dt, L.Date.Y); hc.Children.Add(dt);
        if (_testRun && L.Badge is { } badgeSlot && L.Stop is { } stopSlot)
        {
            var badge = new Border
            {
                Width = badgeSlot.W, Height = badgeSlot.H, Background = Hc.P3, CornerRadius = new CornerRadius(3),
                Child = new TextBlock
                {
                    Text = "TEST RUN", FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Hc.Text,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap
                }
            };
            Canvas.SetLeft(badge, badgeSlot.X); Canvas.SetTop(badge, badgeSlot.Y); hc.Children.Add(badge);
            var stop = MakeHeaderButton(stopSlot.W, stopSlot.H, "STOP");
            stop.PointerPressed += (_, e) => { e.Handled = true; Close(); };
            Canvas.SetLeft(stop, stopSlot.X); Canvas.SetTop(stop, stopSlot.Y); hc.Children.Add(stop);
        }
        header.Child = hc;
        _root.Children.Add(header);

        // Alarm line (S01 L4649-L5530): #E4E4E4 with machine status when no alarm; full strip in the alarm color
        // with priority icon, time, text, Active/Unack counts and VIEW when alarms are active.
        _banner.Width = _w; _banner.Height = 40; Canvas.SetTop(_banner, 64);
        _banner.Background = Hc.BannerFill; _banner.BorderBrush = Hc.BannerBorder; _banner.BorderThickness = new Thickness(0, 0, 0, 1);
        var bg = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto") };
        _bannerIcon.Margin = new Thickness(12, 0, 8, 0); _bannerIcon.VerticalAlignment = VerticalAlignment.Center;
        bg.Children.Add(_bannerIcon);
        var lt = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, VerticalAlignment = VerticalAlignment.Center };
        _bannerText.FontSize = 17; _bannerText.Foreground = Hc.Text; _bannerText.TextTrimming = TextTrimming.CharacterEllipsis; _bannerText.FontFeatures = FontFeatureCollection.Parse("tnum");
        _status.FontSize = 17; _status.FontWeight = FontWeight.Bold; _status.Foreground = Hc.Text;
        lt.Children.Add(_bannerText); lt.Children.Add(_status);
        Grid.SetColumn(lt, 1); bg.Children.Add(lt);
        foreach (var (t, col) in new[] { (_bannerActive, 2), (_bannerUnack, 3) })
        { t.FontSize = 17; t.FontWeight = FontWeight.Bold; t.Foreground = Hc.Text; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 20, 0); Grid.SetColumn(t, col); bg.Children.Add(t); }
        var view = ScreenRenderer.MakeButtonShell(84, 34, "VIEW", null, null, false, chrome: true);
        view.Margin = new Thickness(0, 0, 8, 0); view.VerticalAlignment = VerticalAlignment.Center;
        view.PointerPressed += (_, e) => { e.Handled = true; Navigate("alarms"); };
        _viewBtn.Child = view; Grid.SetColumn(_viewBtn, 4); bg.Children.Add(_viewBtn);
        _banner.Child = bg;
        _banner.Cursor = new Cursor(StandardCursorType.Hand);
        _banner.PointerPressed += (_, _) => Navigate("alarms");
        _root.Children.Add(_banner);

        // Nav bar (S01 L5565-L5832): 8 gray buttons, current one #8C9BAA. 152 x 64, 6 px gaps, 11 px margins.
        var nav = new Border { Width = _w, Height = NavBarLayout.Height, Background = Hc.Bar };
        Canvas.SetTop(nav, _h - NavBarLayout.Height);
        var np = new Canvas();
        int navIndex = 0;
        foreach (var id in _rt.Project.Station.NavBar)
        {
            var ns = _navTouch ? NavBarLayout.SlotTouch(navIndex++, _rt.Project.Station.NavBar.Count, _w) : NavBarLayout.Slot(navIndex++, _w);
            var title = _rt.Project.Screens.TryGetValue(id, out var s) ? s.Title : id.ToUpperInvariant();
            var tb = new TextBlock { Text = title, Foreground = Hc.TabText, FontSize = Hc.ButtonText * Math.Clamp(ns.W / (double)NavBarLayout.ButtonW, 0.7, 1.0), FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var b = new Border
            {
                Width = ns.W, Height = ns.H, CornerRadius = new CornerRadius(Hc.BtnRadius), Background = Hc.TabFill,
                BorderBrush = Hc.TabBorder, BorderThickness = new Thickness(1), Child = tb,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            Canvas.SetLeft(b, ns.X); Canvas.SetTop(b, ns.Y);
            var slot = id;
            b.PointerPressed += (_, _) => NavigateNav(slot);
            np.Children.Add(b); _navButtons[id] = b; _navText[id] = tb;
        }
        // 0.4.2: Previous takes the first free nav slot (shown only on screens that are not in the nav bar), so it never covers screen content.
        if ((_navTouch ? (_rt.Project.Station.NavBar.Count >= NavBarLayout.MaxSlots ? null : NavBarLayout.SlotTouch(_rt.Project.Station.NavBar.Count, _rt.Project.Station.NavBar.Count, _w) with { Id = "previous" })
                : NavBarLayout.PreviousSlot(_rt.Project.Station.NavBar.Count, _w)) is { } ps)
        {
            _prevBtn = ScreenRenderer.MakeButtonShell((int)ps.W, (int)ps.H, "Previous", null, null, false, chrome: true);
            _prevBtn.PointerPressed += (_, _) => Navigate(_history.PreviousOrHome(_rt.Project.Station.HomeScreen));
            Canvas.SetLeft(_prevBtn, ps.X); Canvas.SetTop(_prevBtn, ps.Y); _prevBtn.IsVisible = false;
            np.Children.Add(_prevBtn);
        }
        nav.Child = np;
        _root.Children.Add(nav);

        // Status text for the alarm line: the job-latch states of the first multiState object in the project.
        foreach (var sc in _rt.Project.Screens.Values)
            foreach (var o in sc.Objects)
                if ((string?)o["type"] == "multiState" && _statusTags.Count == 0 && o["states"] is System.Text.Json.Nodes.JsonArray st)
                    _statusTags = st.OfType<System.Text.Json.Nodes.JsonObject>().Select(v => (string)v["tag"]!).ToList();
    }

    /// <summary>The current screen's renderer (self tests use its TapActions).</summary>
    public ScreenRenderer? Renderer { get; private set; }

    /// <summary>0.4.6 Navigation commands Navigate Backward / Forward (the same history as the header arrows).</summary>
    public void NavigateBack() { if (_history.Back() is string b) Navigate(b, record: false); }
    public void NavigateForward() { if (_history.Forward() is string f) Navigate(f, record: false); }

    /// <summary>0.4.6 Key Press / Key Release events of View Designer style objects on the screen and the open popup.
    /// Owner = the renderer that added the handler; Navigate drops the screen's, ClosePopup the popup's.</summary>
    internal readonly List<(object Owner, Action<Key, bool> Handler)> VdKeyHandlers = [];
    object? _popupRenderer;

    public void Navigate(string id, bool record = true)
    {
        VdKeyHandlers.RemoveAll(h => !ReferenceEquals(h.Owner, _popupRenderer));
        if (!_rt.Project.Screens.TryGetValue(id, out var s) || s.Kind != "screen") return;
        bool changed = !id.Equals(CurrentScreen, StringComparison.OrdinalIgnoreCase);
        CurrentScreen = s.Id;
        if (record && (changed || _history.Current is null)) _history.Visit(s.Id);
        _title.Text = s.Title;
        _content.Children.Clear();
        Hc.SetScreenBackground(s.BackgroundColor);
        _content.Background = TryBrush(s.BackgroundColor);   // 0.4.2: a screen's own Background color (null = the stock panel gray)
        _updaters.Clear();
        var r = new ScreenRenderer(_rt, this);
        Renderer = r;
        _rt.Bind.PropValue = r.PropValue;
        if (s.MinRole > _rt.Role) r.RenderLocked(s, _content, _updaters);
        else r.Render(s, _content, _updaters);
        _rt.Poller.Subscribe(SubscriptionFor(s));
        PaintNav(s.Id);
        if (changed) ReportScreen();
        UpdateHeaderNav(s);
        Refresh();
    }

    /// <summary>Test hook: the same path as a nav-bar tap. Job-follow slots resolve from the job latches (no PLC writes).</summary>
    public void TapNav(string id) => NavigateNav(id);

    /// <summary>Test hook: addresses SubscriptionFor would poll for a screen (current screen if id is null).</summary>
    internal IEnumerable<string> TestSubscription(string? id = null)
    {
        var key = id ?? CurrentScreen;
        return _rt.Project.Screens.TryGetValue(key, out var s) ? SubscriptionFor(s) : [];
    }

    /// <summary>Navigate a nav-bar slot. assembly and sensor follow the loaded job when station.jobNav is set.
    /// Does not write the screen select word or any other PLC tag.</summary>
    void NavigateNav(string id)
    {
        var jn = _rt.Project.Station.JobNav;
        if (jn is not null && jn.IsFollowSlot(id))
        {
            var (target, _) = jn.Resolve(id, _rt.Bit, LastPlcScreen, CurrentScreen);
            if (target is null) return;
            Navigate(target);
            return;
        }
        Navigate(id);
    }

    void PaintNav(string currentId)
    {
        var jn = _rt.Project.Station.JobNav;
        foreach (var (k, b) in _navButtons)
        {
            if (k == "alarms") continue;
            bool sel = k.Equals(currentId, StringComparison.OrdinalIgnoreCase)
                || (jn?.SlotShows(k, currentId) ?? false);
            b.Background = sel ? Hc.TabSel : Hc.TabFill;
            if (jn is null || !jn.IsFollowSlot(k)) continue;
            var (target, reason) = jn.Resolve(k, _rt.Bit, LastPlcScreen, currentId);
            bool ok = target is not null;
            b.Opacity = ok ? 1 : 0.4;
            b.Cursor = new Cursor(ok ? StandardCursorType.Hand : StandardCursorType.Arrow);
            ToolTip.SetTip(b, ok ? null : reason);
        }
    }


    internal Canvas ContentCanvas => _content;
    internal TextBlock StationName => _station;
    internal TextBlock ScreenTitle => _title;
    internal Border? BackButton => _backBtn;
    internal Border? ForwardButton => _fwdBtn;

    static Border MakeHeaderArrow(bool forward, double w, double h)
    {
        var geo = StreamGeometry.Parse(forward ? "M 7,6 L 22,16 L 7,26" : "M 21,6 L 6,16 L 21,26");
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = geo,
            Stroke = Hc.HdrText,
            StrokeThickness = 2.4,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = null,
            Width = 22,
            Height = 24,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var b = new Border
        {
            Width = w, Height = h, Background = Hc.HdrFill,
            CornerRadius = new CornerRadius(Hc.BtnRadius),
            BorderBrush = Hc.HdrBorder, BorderThickness = new Thickness(1),
            Child = path, Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(b, forward ? "Forward" : "Back");
        return b;
    }

    static Border MakeHeaderButton(double w, double h, string text, double font = 13)
    {
        var tb = new TextBlock
        {
            Text = text, FontSize = font, FontWeight = FontWeight.Bold, Foreground = Hc.HdrText,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0)
        };
        return new Border
        {
            Width = w, Height = h, Background = Hc.HdrFill,
            CornerRadius = new CornerRadius(Hc.BtnRadius),
            BorderBrush = Hc.HdrBorder, BorderThickness = new Thickness(1),
            Child = tb, Cursor = new Cursor(StandardCursorType.Hand)
        };
    }

    void UpdateHeaderNav(ScreenDef s)
    {
        if (_backBtn is not null) _backBtn.Opacity = _history.CanBack ? 1 : 0.4;
        if (_fwdBtn is not null) _fwdBtn.Opacity = _history.CanForward ? 1 : 0.4;
        if (_helpBtn is not null) _helpBtn.IsVisible = ScreenHelp.IsEnabled(s);
        bool inNav = _rt.Project.Station.NavBar.Any(n => n.Equals(s.Id, StringComparison.OrdinalIgnoreCase))
            || (_rt.Project.Station.JobNav?.IsFollowScreen(s.Id) ?? false);
        if (_prevBtn is not null) _prevBtn.IsVisible = !inNav;
    }

    IEnumerable<string> SubscriptionFor(ScreenDef s)
    {
        var set = new HashSet<string>(_rt.Project.Alarms.Where(a => Binding.LooksLikeAddress(a.Trigger)).Select(a => a.Trigger));
        foreach (var a in _rt.Project.Alarms) foreach (var x in _rt.Bind.PlcAddresses(a.Trigger)) set.Add(x);
        if (_rt.Project.Station.PlcScreenSelect is { } ps) set.Add(ps.Word);
        if (_rt.Project.Station.JobNav is { } jn)
            foreach (var job in jn.Jobs)
                if (!string.IsNullOrEmpty(job.Latch)) set.Add(job.Latch);
        foreach (var a in ProjectEvents.PlcAddresses(_rt.Project.Events, _rt.Bind)) set.Add(a);
        foreach (var t in _statusTags) set.Add(t);
        if (_rt.Seq is not null) foreach (var a in _rt.Seq.Addresses()) set.Add(a);
        foreach (var o in s.Objects)
        {
            foreach (var a in ScreenTags.Referenced(o).Where(Binding.LooksLikeAddress)) set.Add(a);
            foreach (var slot in ObjectBindings.Slots(o))
                if (slot.Where != "textFromTag" && slot.Read() is string t) foreach (var a in _rt.Bind.PlcAddresses(t)) set.Add(a);
            if ((string?)o["type"] == "ioMonitor" && o["modules"] is System.Text.Json.Nodes.JsonArray mods)
                foreach (var m in mods) set.Add((string)m!["word"]!);
        }
        return set;
    }

    // "Waiting on" auto trigger. A program may have no single cycle-running bit, so: the START input (I:0.0/1) is seen ON and,
    // within 1.2 s, no step bit of the running program turns ON and the prompt word (redRabbit.promptWord) does not change.
    bool _lastStart; DateTime _startSeen; HashSet<string>? _stepsAtStart; object? _promptAtStart; bool _waitShown;
    void WatchStart()
    {
        var sq = _rt.Seq; if (sq is null || _rt.Poller.Quality != Quality.Good) return;
        bool st = _rt.Bit(sq.Start) == true;
        if (st && !_lastStart)
        {
            _startSeen = DateTime.UtcNow; _waitShown = false;
            _stepsAtStart = sq.StepOutputs.Where(a => _rt.Bit(a) == true).ToHashSet();
            _promptAtStart = _rt.Value(sq.PromptWord);
        }
        _lastStart = st;
        if (_stepsAtStart is null || _waitShown || (DateTime.UtcNow - _startSeen).TotalMilliseconds < 1200) return;
        // A prompt change that only comes with a station fault code (sequences.json faultWord != 0) is not progress: a
        // shift reset can raise a sensor latch while the verification is still needed.
        var code = sq.FaultWord is string fw ? _rt.Value(fw) : null; bool faulted = code is not null && Convert.ToInt32(code) != 0;
        bool progressed = sq.StepOutputs.Any(a => _rt.Bit(a) == true && !_stepsAtStart.Contains(a)) || (!Equals(_rt.Value(sq.PromptWord), _promptAtStart) && !faulted);
        _stepsAtStart = null; _waitShown = true;
        // Only pop up when something is really unmet. Not when the list is empty or only says "press START" /
        // "waiting for a PLC timer" (for example a prompt that holds START for a 2 s timer).
        var wl = sq.WaitingOn(a => _rt.Bit(a), out _);
        // An open E-stop always explains a START that does nothing, even if a step bit changed in the same second.
        bool unmet = (!progressed && wl.Any(i => !i.Info)) || wl.Any(i => i.Address == sq.Estop);
        if (unmet && !_overlay.IsVisible) Popups.WaitingOn(_rt, this, auto: true);
    }

    public void ShowPopup(Control body, double w, double h, List<Action>? updaters = null)
    {
        _overlay.Children.Clear();
        _overlayUpdaters.Clear();
        if (updaters is not null) _overlayUpdaters.AddRange(updaters);
        // r27 popups (P_FP_Motor L11-L77): #505050 backdrop, #E4E4E4 panel with a #3C4650 title bar.
        var dim = new Border { Width = _w, Height = _h, Background = Hc.Dim };
        dim.PointerPressed += (_, e) => e.Handled = true;
        _overlay.Children.Add(dim);
        var card = new Border { Width = w, Height = h, Background = Hc.WFill, BorderBrush = Hc.WBorder, BorderThickness = new Thickness(1), Child = body, ClipToBounds = true,
            BoxShadow = BoxShadows.Parse("0 6 24 0 #50000000") };
        Canvas.SetLeft(card, (_w - w) / 2); Canvas.SetTop(card, Math.Max(8, (_h - h) / 2));
        _overlay.Children.Add(card);
        _overlay.IsVisible = true;
        if (Program.CaptureDir is null)
        {
            // Improvement: 140 ms fade. Skipped in --capture so screenshots are deterministic.
            dim.Opacity = 0; card.Opacity = 0;
            foreach (var v in new Control[] { dim, card })
                v.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(140), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
            Dispatcher.UIThread.Post(() => { dim.Opacity = 1; card.Opacity = 1; }, DispatcherPriority.Render);
        }
    }

    /// <summary>r27 popup frame: 58 px #3C4650 title bar, white bold title, optional HELP button; CLOSE 192 x 80 bottom right.</summary>
    public Control PopupFrame(string title, Control content, bool close = true, string? helpFor = null)
    {
        var g = new Grid { RowDefinitions = new RowDefinitions("58,*,Auto") };
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = Hc.Bar };
        bar.Children.Add(new TextBlock { Text = title, FontSize = Hc.Section, FontWeight = FontWeight.Bold, Foreground = Hc.BarText, Margin = new Thickness(14, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        if (helpFor is not null)
        {
            var hb = ScreenRenderer.MakeButtonShell(80, 44, "Help", null, null, false, true);
            hb.Margin = new Thickness(0, 0, 8, 0); hb.VerticalAlignment = VerticalAlignment.Center;
            hb.PointerPressed += (_, _) => Popups.Help(_rt, this, helpFor);
            Grid.SetColumn(hb, 1); bar.Children.Add(hb);
        }
        g.Children.Add(bar);
        Grid.SetRow(content, 1); g.Children.Add(content);
        if (close)
        {
            var cb = ScreenRenderer.MakeButtonShell(192, 80, "CLOSE", null, null, false, true);
            cb.HorizontalAlignment = HorizontalAlignment.Right; cb.Margin = new Thickness(0, 0, 14, 14);
            cb.PointerPressed += (_, _) => ClosePopup();
            Grid.SetRow(cb, 2); g.Children.Add(cb);
        }
        return g;
    }

    /// <summary>0.4.15 / the open ENTER PIN or CONFIRM popup drawn from its project objects (null otherwise).</summary>
    public PopupSession? Session { get; private set; }

    /// <summary>The renderer of the open project popup (self tests tap its objects through TapActions).</summary>
    public ScreenRenderer? PopupRenderer => _popupRenderer as ScreenRenderer;

    /// <summary>Re-runs the open popup's updaters now (a PIN key press shows its * at once, with or without comms).</summary>
    public void RefreshOverlay() { foreach (var u in _overlayUpdaters.ToArray()) u(); }

    public void ClosePopup()
    {
        Session = null;
        _overlay.IsVisible = false; _overlay.Children.Clear(); _overlayUpdaters.Clear();
        if (_popupRenderer is not null) { var pr = _popupRenderer; VdKeyHandlers.RemoveAll(h => ReferenceEquals(h.Owner, pr)); _popupRenderer = null; }
    }
    public bool PopupOpen => _overlay.IsVisible;

    /// <summary>0.3.12.8: render a project Popup at its own Width x Height (no Runtime title strip or nav bar).
    /// 0.4.15: confirm / pin open here too (with a session) when their files have objects; empty ones use the code-built dialogs.</summary>
    public void ShowProjectPopup(ScreenDef s) => ShowProjectPopup(s, null);

    /// <summary>0.4.15: a popup with a session (ENTER PIN / CONFIRM from pin.json / confirm.json): Text Displays fill {PinMask},
    /// {PinMessage} and {Message} from it, and the PIN / Confirm Yes commands act on it.</summary>
    public void ShowProjectPopup(ScreenDef s, PopupSession? session)
    {
        int w = PopupLayout.Width(s), h = PopupLayout.Height(s);
        var up = new List<Action>();
        var canvas = new Canvas { Width = w, Height = h, Background = Brushes.Transparent, ClipToBounds = true };
        var popR = new ScreenRenderer(_rt, this) { PopupValues = session is null ? null : () => session.Values };
        if (_popupRenderer is not null) { var old = _popupRenderer; VdKeyHandlers.RemoveAll(h => ReferenceEquals(h.Owner, old)); }
        _popupRenderer = popR;
        popR.Render(s, canvas, up);

        Control body = canvas;
        if (PopupLayout.ShowTitleBar(s) || PopupLayout.ShowCloseButton(s))
        {
            var g = new Grid { RowDefinitions = new RowDefinitions(PopupLayout.ShowTitleBar(s) ? "40,*" : "*,Auto") };
            if (PopupLayout.ShowTitleBar(s))
            {
                var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = Hc.Bar };
                bar.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(s.Title) ? s.Id : s.Title,
                    FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Hc.BarText,
                    Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (PopupLayout.ShowCloseButton(s))
                {
                    var xb = ScreenRenderer.MakeButtonShell(72, 28, "X", null, null, false, true);
                    xb.Margin = new Thickness(0, 0, 6, 0);
                    xb.VerticalAlignment = VerticalAlignment.Center;
                    xb.PointerPressed += (_, _) => ClosePopup();
                    Grid.SetColumn(xb, 1); bar.Children.Add(xb);
                }
                g.Children.Add(bar);
                Grid.SetRow(canvas, 1);
                // 0.4.15: object y = 0 is just under the 40 px bar (the canvas used to be centred in the shorter row,
                // which moved every object up 20 px under the bar and cut 20 px off the bottom).
                canvas.VerticalAlignment = VerticalAlignment.Top;
            }
            else if (PopupLayout.ShowCloseButton(s))
            {
                var xb = ScreenRenderer.MakeButtonShell(72, 28, "X", null, null, false, true);
                xb.HorizontalAlignment = HorizontalAlignment.Right;
                xb.Margin = new Thickness(0, 4, 6, 4);
                xb.PointerPressed += (_, _) => ClosePopup();
                Grid.SetRow(xb, 1);
                g.Children.Add(xb);
            }
            g.Children.Add(canvas);
            body = g;
        }

        IBrush bg = TryBrush(s.BackgroundColor) ?? Hc.Panel;
        IBrush border = TryBrush(s.BorderColor) ?? Hc.Outline;
        int bt = PopupLayout.BorderThickness(s);

        _overlay.Children.Clear();
        _overlayUpdaters.Clear();
        _overlayUpdaters.AddRange(up);
        if (PopupLayout.Modal(s))
        {
            var dim = new Border { Width = _w, Height = _h, Background = Hc.Dim };
            dim.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                if (PopupLayout.CloseOnOutsideTap(s)) ClosePopup();
            };
            _overlay.Children.Add(dim);
        }
        else if (PopupLayout.CloseOnOutsideTap(s))
        {
            var miss = new Border { Width = _w, Height = _h, Background = Brushes.Transparent };
            miss.PointerPressed += (_, e) => { e.Handled = true; ClosePopup(); };
            _overlay.Children.Add(miss);
        }
        var card = new Border
        {
            Width = w, Height = h, Background = bg, BorderBrush = border,
            BorderThickness = new Thickness(bt), Child = body, ClipToBounds = true,
            BoxShadow = BoxShadows.Parse("0 6 24 0 #50000000")
        };
        double left = PopupLayout.Centered(s) ? (_w - w) / 2 : PopupLayout.X(s);
        double top = PopupLayout.Centered(s) ? Math.Max(8, (_h - h) / 2) : PopupLayout.Y(s);
        Canvas.SetLeft(card, left);
        Canvas.SetTop(card, top);
        _overlay.Children.Add(card);
        _overlay.IsVisible = true;
        Session = session;
        foreach (var a in up) a();
    }

    static IBrush? TryBrush(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return new SolidColorBrush(Color.Parse(hex)); }
        catch { return null; }
    }

    /// <summary>0.3.12.1: Running while polling with good comms, Fault while polling with comms lost, Stopped when not polling.</summary>
    void UpdateRunIndicator()
    {
        var st = RunIndicatorModel.FromComms(_rt.Poller.IsPolling, _rt.Poller.Quality);
        _runInd.SetState(st, RunIndicatorModel.RuntimeTip(st, $"{_rt.Endpoint.Host}:{_rt.Endpoint.Port}"));
        // 0.3.12.3: run-state file (the Designer process owns its own file, so a Test Run window never writes it).
        if (!_testRun) RunStateHost.Set(RunStateModes.ForRuntime(st));
    }

    public void Refresh()
    {
        _tick++;
        UpdateRunIndicator();
        _rt.EvaluateAlarms();
        bool good = _rt.Poller.Quality == Quality.Good;
        var ep = _rt.Endpoint;
        bool emu = System.Net.IPAddress.TryParse(ep.Host, out var ip) && System.Net.IPAddress.IsLoopback(ip);
        // Mode box (S01 L4419-L4561): A project with no AUTO/MANUAL mode tag shows the data source.
        // Normal: white on #3C4650 (like AUTO). Comms lost: red text on white (like E-STOP), never color alone.
        var mi = (Border)_modePill.Child!;
        _modeText.Text = !good ? "NO COMMS" : ep.ReadOnly ? "PLC READ ONLY" : (emu ? "EMULATOR" : "PLC");
        mi.Background = good ? Hc.Bar2 : Hc.Field; _modeText.Foreground = good ? Hc.BarText : Hc.P1;
        _user.Text = _rt.UserName is null ? "Not logged in (View)" : $"{_rt.UserName} ({_rt.RoleName})";
        int nMissing = good ? _rt.Poller.MissingCount : 0;
        _missingBtn.IsVisible = nMissing > 0;
        _missingText.Text = $"TAGS NOT IN PLC ({nMissing})";
        _title.Width = nMissing > 0 ? Math.Max(0, _titleW - 240) : _titleW;
        UpdateClock();

        var job = _statusTags.FirstOrDefault(t => _rt.Bool(t));
        // 0.4.2: WHY NOT RUNNING? and the JOB status show only when the PLC is actually not running (or comms are down).
        var seq = _rt.Seq;
        bool prog = seq is not null && seq.ActiveLadders(_rt.Bit).Count > 0;
        bool unmet = good && seq is not null && seq.WaitingOn(_rt.Bit, out _).Any(i => !i.Info);
        var hdr = RunHeaderModel.Compute(good, seq is not null, prog, unmet, _statusTags.Count > 0, job is null ? null : (_rt.Tag(job)?.Name ?? job));
        if (_whyBtn is not null) _whyBtn.IsVisible = hdr.ShowWhy;
        var al = _rt.Alarms;
        int unack = al.Count(a => !a.Acked);
        if (al.Count == 0)
        {
            _banner.Background = Hc.BannerFill; _banner.BorderBrush = Hc.BannerBorder;   // 0.4.4: themed idle strip
            _status.Foreground = Hc.BannerText;
            _bannerIcon.Content = null; _bannerIcon.Margin = new Thickness(14, 0, 0, 0);
            _bannerText.Text = "No active alarms"; _bannerText.FontWeight = FontWeight.Normal; _bannerText.Foreground = Hc.BannerText;
            _status.Text = hdr.Status;
            _bannerActive.Text = ""; _bannerUnack.Text = ""; _viewBtn.IsVisible = false;
        }
        else
        {
            var top = al[0];
            int p = top.Def.Priority;
            _banner.Background = Hc.Priority(p); _banner.BorderBrush = Hc.Outline;
            _bannerIcon.Content = Icons.Priority(p, 28); _bannerIcon.Margin = new Thickness(12, 0, 10, 0);
            _bannerText.Foreground = Hc.PriorityText(p); _bannerText.FontWeight = FontWeight.Bold;
            _bannerText.Text = $"{top.RaisedLocal:HH:mm:ss}   {top.Message}";
            _status.Text = "";
            _bannerActive.Text = $"Active alarms: {al.Count}"; _bannerUnack.Text = $"Unack: {unack}";
            _bannerActive.Foreground = _bannerUnack.Foreground = Hc.PriorityText(p);
            _viewBtn.IsVisible = true;
        }
        WatchStart();
        FollowPlcScreen();
        _rt.Events.Evaluate();
        // ALARMS nav flashes in the alarm color while any alarm is unacknowledged (std r3 5).
        if (_navButtons.TryGetValue("alarms", out var ab))
        {
            bool flash = unack > 0 && _tick % 2 == 0 && CurrentScreen != "alarms";
            ab.Background = CurrentScreen == "alarms" ? Hc.TabSel : flash ? Hc.Priority(al[0].Def.Priority) : Hc.TabFill;
            _navText["alarms"].Foreground = flash ? Hc.PriorityText(al[0].Def.Priority) : Hc.TabText;
            _navText["alarms"].Text = al.Count > 0 ? $"ALARMS ({al.Count})" : "ALARMS";
        }
        PaintNav(CurrentScreen);
        foreach (var u in _updaters) u();
        foreach (var u in _overlayUpdaters) u();
        WriteState(force: false);
    }
}
