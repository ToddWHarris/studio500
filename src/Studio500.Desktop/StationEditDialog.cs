// Copyright (c) Bartlow Enterprises. All rights reserved.
// Add / Edit a station on an EtherNet/IP driver (RSLinx-style station/IP entry).
// Does not invent devices. New stations are read-only.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Plc;

namespace Studio500.Desktop;

public static class StationEditDialog
{
    public static async Task<PlcStation?> Show(Window owner, PlcStation? existing, IEnumerable<PlcStation> siblings, string ipLabel = "IP address")
    {
        var draft = existing is null
            ? new PlcStation { Id = PlcConnectionStore.NewStationId(), Port = 44818, ProcessorType = "ML1100" }
            : new PlcStation
            {
                Id = existing.Id,
                Name = existing.Name,
                Ip = existing.Ip,
                Port = existing.Port,
                ProcessorType = existing.ProcessorType,
                TagMapFile = existing.TagMapFile,
                Notes = existing.Notes,
                Comms = existing.Comms,
                RsLinxTopic = existing.RsLinxTopic
            };

        var name = new TextBox { Text = draft.Name, Width = 280 };
        var ip = new TextBox { Text = draft.Ip, Width = 280 };
        // Retest #35 (25 Nov 2026): the old spin box was 120 px including its two arrow buttons, so only four digits
        // showed and 44838 looked like it would not fit. A plain 5-digit field, wide enough for 65535.
        var port = PortBox(draft.Port <= 0 ? 44818 : draft.Port);
        var proc = new ComboBox { Width = 180, ItemsSource = PlcConnectionStore.ProcessorTypes, SelectedItem = draft.ProcessorType };
        if (proc.SelectedIndex < 0) proc.SelectedIndex = 0;
        var map = new TextBox { Text = draft.TagMapFile ?? "", Width = 280, PlaceholderText = "optional, e.g. bench-mint.json" };
        var notes = new TextBox { Text = draft.Notes ?? "", Width = 280, AcceptsReturn = true, Height = 60, TextWrapping = TextWrapping.Wrap };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap };
        CommsPathPicker? commsRef = null;
        var comms = new CommsPathPicker(draft.Comms, draft.RsLinxTopic, () => { ip.IsEnabled = port.IsEnabled = !(commsRef?.IsRsLinx ?? false); });
        commsRef = comms;
        ip.IsEnabled = port.IsEnabled = !comms.IsRsLinx;
        var note = new TextBlock
        {
            Text = "Enter a known IP. You can type the port in Port, or as host:port in " + ipLabel + " (for example 127.0.0.1:44838). This dialog does not browse the network or invent devices. New stations are read-only. Writes are allowed only to addresses on the PLC write allowlist (allowedWriteIps in plc-access.json) and loopback.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioUi.MutedBrush,
            Margin = new Thickness(0, 0, 0, 8)
        };

        var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        bar.Children.Add(ok); bar.Children.Add(cancel);
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(note);
        body.Children.Add(Ui.LabeledRow("Name", name));
        body.Children.Add(Ui.LabeledRow(ipLabel, ip));
        body.Children.Add(Ui.LabeledRow("Port", port));
        foreach (var row in comms.Rows()) body.Children.Add(row);
        body.Children.Add(Ui.LabeledRow("Processor", proc));
        body.Children.Add(Ui.LabeledRow("Tag map file", map));
        body.Children.Add(Ui.LabeledRow("Notes", notes));
        body.Children.Add(err);
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(bar, Dock.Bottom);
        panel.Children.Add(bar);
        panel.Children.Add(body);

        var w = new Window
        {
            Title = existing is null ? "Add Station" : "Edit Station",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = panel
        };
        PlcStation? result = null;
        cancel.Click += (_, _) => w.Close();
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = OK).
        UnsavedGuard.ForForm(w, ok, existing is null ? "the new station" : "station " + existing.Name);
        ok.Click += (_, _) =>
        {
            draft.Name = name.Text?.Trim() ?? "";
            if (comms.IsRsLinx)
            {
                if (comms.Problem() is string rsl) { err.Text = rsl; return; }
                var tp = comms.SelectedTopic!;
                draft.Comms = Studio500.Core.Plc.CommsPath.RsLinxOpcDa;
                draft.RsLinxTopic = tp.Name;
                draft.Ip = tp.Ip!;      // from the topic's own RSLinx path, so the Exclude List and write rules see the real PLC address
                draft.Port = 44818;
                draft.ProcessorType = proc.SelectedItem as string ?? "ML1100";
                draft.TagMapFile = string.IsNullOrWhiteSpace(map.Text) ? null : map.Text.Trim();
                draft.Notes = string.IsNullOrWhiteSpace(notes.Text) ? null : notes.Text.Trim();
                var whyRsl = PlcConnectionStore.ValidateStation(draft, siblings);
                if (whyRsl is not null) { err.Text = whyRsl; return; }
                result = draft;
                w.Close();
                return;
            }
            draft.Comms = null; draft.RsLinxTopic = null;
            var hp = PlcConnectionStore.SplitHostPort(ip.Text);
            if (hp.Error is string hpErr) { err.Text = hpErr; return; }
            draft.Ip = hp.Host;
            if (hp.Port is int typed) { draft.Port = typed; port.Text = typed.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            else if (ParsePort(port.Text) is int p) draft.Port = p;
            else { err.Text = "Port must be 1 to 65535 (default 44818; the station A emulator is 44838)."; return; }
            draft.ProcessorType = proc.SelectedItem as string ?? "ML1100";
            draft.TagMapFile = string.IsNullOrWhiteSpace(map.Text) ? null : map.Text.Trim();
            draft.Notes = string.IsNullOrWhiteSpace(notes.Text) ? null : notes.Text.Trim();
            var why = PlcConnectionStore.ValidateStation(draft, siblings);
            if (why is not null) { err.Text = why; return; }
            result = draft;
            w.Close();
        };
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
        return result;
    }

    public const int PortBoxWidth = 110;
    public const int PortMaxDigits = 5;

    /// <summary>Port entry: digits only, up to 5 (1 to 65535), wide enough to show all five.</summary>
    public static TextBox PortBox(int value)
    {
        var box = new TextBox { Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture), Width = PortBoxWidth, MaxLength = PortMaxDigits };
        box.TextChanged += (_, _) =>
        {
            var t = box.Text ?? "";
            var digits = new string(t.Where(char.IsAsciiDigit).ToArray());
            if (digits != t) box.Text = digits;
        };
        return box;
    }

    public static int? ParsePort(string? text)
        => int.TryParse((text ?? "").Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int p) && p is >= 1 and <= 65535 ? p : null;
}
