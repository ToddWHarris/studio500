// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// (Logic 1.10.0): the UI half of the local automation port. Generic commands work in every Avalonia Studio 500
// window of this process (Logic, Machine Sim, Operator Station, Setup, the Emulator window): list windows, press a real
// button, type into a text box, tick a check box, run a menu item by its path, take a screenshot. Apps add their own.
// Off by default; 127.0.0.1 only (Studio500.Core.Automation.AutomationServer).
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.Core.Automation;
using static Studio500.Core.Automation.AutomationServer;

namespace Studio500.Desktop;

static class AutomationUi
{
    public static AutomationServer? Server { get; private set; }
    /// <summary>When it returns a reason, commands that change anything are refused (Logic: online to a real PLC).</summary>
    public static Func<string?>? ReadOnlyReason { get; set; }

    /// <param name="extra">App commands (Logic adds its own; the Emulator window adds state). Shared by Studio500.Desktop and
    /// the Emulator window (linked source), so this file references nothing app-specific.</param>
    public static AutomationServer? Start(IClassicDesktopStyleApplicationLifetime desktop, string app, int port, Action<AutomationServer>? extra = null)
    {
        var s = new AutomationServer(app, port, f => Dispatcher.UIThread.InvokeAsync(f));
        AddGeneric(s, desktop);
        extra?.Invoke(s);
        try { s.Start(); }
        catch (Exception ex) { Console.Error.WriteLine("Automation port " + port + " not started: " + ex.Message); return null; }
        Server = s;
        Console.WriteLine("Automation port on: " + s.Url + " (127.0.0.1 only). GET " + s.Url + "help");
        return s;
    }

    public static JsonObject? Refused()
        => ReadOnlyReason?.Invoke() is string why ? Fail("read-only now: " + why) : null;

    static IEnumerable<Window> Windows(IClassicDesktopStyleApplicationLifetime d) => d.Windows.Where(w => w.IsVisible);

    static Window? FindWindow(IClassicDesktopStyleApplicationLifetime d, string? title)
    {
        var all = Windows(d).ToList();
        if (string.IsNullOrWhiteSpace(title)) return all.LastOrDefault(w => w.IsActive) ?? all.LastOrDefault();
        return all.LastOrDefault(w => string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase))
            ?? all.LastOrDefault(w => (w.Title ?? "").Contains(title, StringComparison.OrdinalIgnoreCase));
    }

    static string Caption(object? content) => content switch
    {
        string s => s,
        TextBlock t => t.Text ?? "",
        ContentControl c => Caption(c.Content),
        Panel p => string.Join(" ", p.Children.Select(Caption).Where(x => x.Length > 0)),
        _ => content?.ToString() ?? "",
    };

    // Clickable panels that are not Buttons (Launcher tiles and OPEN/CREATE rows): the app registers the same action
    // its PointerPressed handler runs, so window/press clicks them like a person would.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Tuple<string, Action>> Clickables = new();

    /// <summary>Let window/press click a non-Button control (a tile or text row) by its caption.</summary>
    public static void Clickable(Control c, string text, Action click) => Clickables.AddOrUpdate(c, Tuple.Create(text, click));

    /// <summary>Everything window/press can click in a window: buttons and registered clickables, with their text.</summary>
    static List<(Control Control, string Text, Action Press)> Pressables(Window w)
    {
        var list = new List<(Control, string, Action)>();
        foreach (var c in w.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
        {
            if (c is Button b && b.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>() is null) list.Add((b, ButtonText(b), () => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
            else if (Clickables.TryGetValue(c, out var t)) list.Add((c, t.Item1, t.Item2));
        }
        return list;
    }

    public static JsonObject Describe(Window w)
    {
        var buttons = new JsonArray();
        foreach (var p in Pressables(w))
            buttons.Add(new JsonObject { ["text"] = p.Text, ["enabled"] = p.Control.IsEffectivelyEnabled });
        var boxes = new JsonArray();
        foreach (var t in w.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsEffectivelyVisible)) boxes.Add(t.Text ?? "");
        var checks = new JsonArray();
        foreach (var c in w.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsEffectivelyVisible))
            checks.Add(new JsonObject { ["text"] = Caption(c.Content), ["checked"] = c.IsChecked == true });
        var radios = new JsonArray();
        foreach (var r in w.GetVisualDescendants().OfType<RadioButton>().Where(r => r.IsEffectivelyVisible))
            radios.Add(new JsonObject { ["text"] = Caption(r.Content), ["checked"] = r.IsChecked == true });
        var combos = new JsonArray();
        foreach (var c in w.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible))
            combos.Add(new JsonObject { ["name"] = c.Name ?? "", ["selected"] = c.SelectedItem is null ? "" : Caption(c.SelectedItem), ["items"] = (c.ItemsSource ?? c.Items) is System.Collections.IEnumerable e ? e.Cast<object>().Count() : 0 });
        return new JsonObject { ["title"] = w.Title ?? "", ["type"] = w.GetType().Name, ["active"] = w.IsActive, ["buttons"] = buttons, ["textBoxes"] = boxes, ["checkBoxes"] = checks, ["radios"] = radios, ["combos"] = combos };
    }

    static void AddGeneric(AutomationServer s, IClassicDesktopStyleApplicationLifetime d)
    {
        s.Add("windows", "Open windows with their buttons, text boxes and check boxes.", _ =>
        {
            var list = new JsonArray();
            foreach (var w in Windows(d)) list.Add(Describe(w));
            return Task.FromResult(Ok(new JsonObject { ["windows"] = list }));
        });
        s.Add("window/press", "Click a button by its text in a window. {\"window\":\"title or part\" (default: active), \"button\":\"Run\", \"index\":n when the text repeats}", a =>
        {
            if (Refused() is { } no) return Task.FromResult(no);
            var w = FindWindow(d, Str(a, "window"));
            if (w is null) return Task.FromResult(Fail("no such window"));
            string? text = Str(a, "button");
            if (text is null) return Task.FromResult(Fail("give \"button\""));
            var all = Pressables(w);
            var hits = all.Where(p => string.Equals(p.Text, text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0) hits = all.Where(p => p.Text.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
            int k = Int(a, "index") ?? 0;
            if (k < 0 || k >= hits.Count) return Task.FromResult(Fail("no button '" + text + "' in '" + w.Title + "'"));
            var hit = hits[k];
            if (!hit.Control.IsEffectivelyEnabled) return Task.FromResult(Fail("'" + text + "' is greyed"));
            hit.Press();
            return Task.FromResult(Ok(new JsonObject { ["window"] = w.Title ?? "", ["pressed"] = hit.Text }));
        });
        s.Add("window/type", "Set the text of the n-th text box (0-based, or the one with Name) in a window. {\"window\":\"...\", \"index\":0 or \"name\":\"...\", \"text\":\"B3:0/1\"}", a =>
        {
            if (Refused() is { } no) return Task.FromResult(no);
            var w = FindWindow(d, Str(a, "window"));
            if (w is null) return Task.FromResult(Fail("no such window"));
            var boxes = w.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsEffectivelyVisible).ToList();
            int k = Int(a, "index") ?? 0;
            if (Str(a, "name") is { Length: > 0 } nm) { k = boxes.FindIndex(t => string.Equals(t.Name, nm, StringComparison.Ordinal)); if (k < 0) return Task.FromResult(Fail("no text box named '" + nm + "'")); }
            if (k < 0 || k >= boxes.Count) return Task.FromResult(Fail("'" + w.Title + "' has " + boxes.Count + " text box(es)"));
            boxes[k].Text = Str(a, "text") ?? "";
            return Task.FromResult(Ok(new JsonObject { ["window"] = w.Title ?? "", ["index"] = k, ["text"] = boxes[k].Text }));
        });
        s.Add("window/check", "Tick or clear a check box by its text. {\"window\":\"...\", \"text\":\"...\", \"checked\":true}", a =>
        {
            if (Refused() is { } no) return Task.FromResult(no);
            var w = FindWindow(d, Str(a, "window"));
            var cb = w?.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => Caption(c.Content).Contains(Str(a, "text") ?? "\u0001", StringComparison.OrdinalIgnoreCase));
            if (cb is null) return Task.FromResult(Fail("no such check box"));
            cb.IsChecked = Bool(a, "checked", true);
            return Task.FromResult(Ok(new JsonObject { ["text"] = Caption(cb.Content), ["checked"] = cb.IsChecked == true }));
        });
        s.Add("window/radio", "Pick a radio button by its text. {\"window\":\"...\", \"text\":\"...\"}", a =>
        {
            if (Refused() is { } no) return Task.FromResult(no);
            var w = FindWindow(d, Str(a, "window"));
            var rb = w?.GetVisualDescendants().OfType<RadioButton>().FirstOrDefault(r => Caption(r.Content).Contains(Str(a, "text") ?? "\u0001", StringComparison.OrdinalIgnoreCase));
            if (rb is null) return Task.FromResult(Fail("no such radio button"));
            rb.IsChecked = true;
            return Task.FromResult(Ok(new JsonObject { ["text"] = Caption(rb.Content), ["checked"] = rb.IsChecked == true }));
        });
        s.Add("window/choose", "Pick an item in a drop-down list. {\"window\":\"...\", \"combo\":\"name or 0-based index\", \"item\":\"part of the item text\"}", a =>
        {
            if (Refused() is { } no) return Task.FromResult(no);
            var w = FindWindow(d, Str(a, "window"));
            if (w is null) return Task.FromResult(Fail("no such window"));
            var combos = w.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible).ToList();
            string key = Str(a, "combo") ?? "0";
            var cb = combos.FirstOrDefault(c => string.Equals(c.Name, key, StringComparison.Ordinal)) ?? (int.TryParse(key, out int ci) && ci >= 0 && ci < combos.Count ? combos[ci] : null);
            if (cb is null) return Task.FromResult(Fail("no such drop-down; there are " + combos.Count + " (names: " + string.Join(", ", combos.Select(c => c.Name)) + ")"));
            string part = Str(a, "item") ?? "";
            var items = ((cb.ItemsSource ?? cb.Items) as System.Collections.IEnumerable)?.Cast<object>().ToList() ?? new();
            var hit = items.FirstOrDefault(i => Caption(i).Contains(part, StringComparison.OrdinalIgnoreCase) && (i is not Control ctl || ctl.IsEnabled));
            if (hit is null) return Task.FromResult(Fail("no enabled item containing '" + part + "' (" + items.Count + " items)"));
            cb.SelectedItem = hit;
            return Task.FromResult(Ok(new JsonObject { ["combo"] = cb.Name ?? "", ["selected"] = Caption(hit) }));
        });
        s.Add("menu", "Run a menu item by its path, as shown. {\"path\":\"File > Save\", \"window\":\"...\"}", a =>
        {
            if (Refused() is { } no) return Task.FromResult(no);
            var w = FindWindow(d, Str(a, "window"));
            var path = (Str(a, "path") ?? "").Split('>', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (w is null || path.Length == 0) return Task.FromResult(Fail("give \"path\" like \"File > Save\""));
            IEnumerable<MenuItem> level = w.GetVisualDescendants().OfType<Menu>().SelectMany(m => m.Items.OfType<MenuItem>());
            MenuItem? hit = null;
            foreach (var part in path)
            {
                hit = level.FirstOrDefault(m => Norm(m.Header) == Norm(part)) ?? level.FirstOrDefault(m => Norm(m.Header).StartsWith(Norm(part), StringComparison.Ordinal));
                if (hit is null) return Task.FromResult(Fail("no menu item '" + part + "'; items: " + string.Join(", ", level.Select(m => Norm(m.Header)))));
                hit.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, hit));
                level = hit.Items.OfType<MenuItem>();
            }
            if (!hit!.IsEnabled) return Task.FromResult(Fail("'" + string.Join(" > ", path) + "' is greyed"));
            hit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            return Task.FromResult(Ok(new JsonObject { ["ran"] = string.Join(" > ", path) }));
        });
        s.Add("screenshot", "Save a PNG of a window. {\"path\":\"/tmp/x.png\", \"window\":\"...\"}", async a =>
        {
            var w = FindWindow(d, Str(a, "window"));
            var path = Str(a, "path");
            if (w is null || string.IsNullOrWhiteSpace(path)) return Fail("give \"path\" (and optionally \"window\")");
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            var scale = Math.Max(1.0, w.RenderScaling);
            var bmp = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)Math.Ceiling(w.Bounds.Width * scale)), Math.Max(1, (int)Math.Ceiling(w.Bounds.Height * scale))), new Vector(96 * scale, 96 * scale));
            bmp.Render(w);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            bmp.Save(path);
            await Task.Delay(30);
            return Ok(new JsonObject { ["path"] = path, ["window"] = w.Title ?? "" });
        });
    }

    /// <summary>A button's visible text, or its tooltip / automation name for icon-only buttons.</summary>
    public static string ButtonText(Button b)
    {
        var c = Caption(b.Content).Trim();
        if (c.Length == 0 || c.StartsWith("Avalonia.", StringComparison.Ordinal))
            c = ToolTip.GetTip(b) as string ?? Avalonia.Automation.AutomationProperties.GetName(b) ?? b.Name ?? "";
        return c;
    }

    static string Norm(object? header) => Caption(header).Replace("_", "").Trim();
}
