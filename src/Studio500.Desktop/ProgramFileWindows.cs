// Copyright (c) Bartlow Enterprises. All rights reserved.
// Program file Rename (RSLogix help 215096) and Program File Properties (208629), offline only (item 13).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

sealed class ProgramFilePropertiesWindow : Window
{
    /// <summary>renameOnly: the right-click Rename prompt (215096), just the name box.</summary>
    public ProgramFilePropertiesWindow(LadderDocument doc, int file, bool online, bool renameOnly = false)
    {
        var p = doc.Program;
        Title = renameOnly ? $"Rename Program File {file}" : $"Program File Properties: LAD {file}";
        Width = 520; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        bool system = file is 0 or 1;
        bool edit = !online && !system;
        var a = ProgramFileProperties.Get(p, file);
        var name = new TextBox { Text = ProgramFileProperties.Name(p, file) ?? "", Width = 160, MaxLength = DataFileProperties.NameMax, IsReadOnly = !edit };
        var desc = new TextBox { Text = a.Description ?? "", Width = 360, MaxLength = DataFileProperties.DescriptionMax, IsReadOnly = !edit };
        var debug = new CheckBox { Content = "Debug", IsChecked = a.Debug == true, IsEnabled = edit };
        bool aoeApplies = ProgramFileProperties.AllowOnlineEditsApplies(p);
        // Default shown when the project has never set it: allowed (UNCONFIRMED RSLogix default; bench online edits worked on LAD files).
        var aoe = new CheckBox { Content = "Allow Online Edits", IsChecked = a.AllowOnlineEdits != false, IsEnabled = edit && aoeApplies };
        if (!aoeApplies) ToolTip.SetTip(aoe, "MicroLogix 1100 and 1400 only (help 208629).");
        var viewDis = new CheckBox { Content = "View Disable", IsChecked = false, IsEnabled = false };
        ToolTip.SetTip(viewDis, ProgramFileProperties.ViewDisableNote);
        var form = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
        form.Children.Add(Ui.LabeledRow("Name:", name));
        if (renameOnly)
            form.Children.Add(new TextBlock { Text = "Up to 10 alphanumeric characters (help 215096).", Foreground = StudioUi.MutedBrush });
        else
        {
            form.Children.Add(Ui.LabeledRow("Type:", new TextBox { Text = system ? "System" : "Ladder Logic", Width = 120, IsReadOnly = true }));
            form.Children.Add(Ui.LabeledRow("Description:", desc));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            row.Children.Add(debug); row.Children.Add(aoe);
            if (ProgramFileProperties.ViewDisableApplies(p)) row.Children.Add(viewDis);
            form.Children.Add(row);
            if (ProgramFileProperties.ViewDisableApplies(p))
                form.Children.Add(new TextBlock { Text = ProgramFileProperties.ViewDisableNote, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        }
        if (online || system)
            form.Children.Add(new TextBlock
            {
                Text = online ? ProgramFileProperties.OnlineRefused : "Program files 0 and 1 are system files and cannot be renamed.",
                Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap
            });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        form.Children.Add(buttons);
        Content = form;
        cancel.Click += (_, _) => Close();
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = OK).
        UnsavedGuard.ForForm(this, ok, "the program file properties");
        ok.Click += async (_, _) =>
        {
            if (!edit) { Close(); return; }
            var nm = (name.Text ?? "").Trim();
            var want = renameOnly ? a : new ProgramFileAttributes(
                Description: (desc.Text ?? "") == (a.Description ?? "") ? a.Description : desc.Text ?? "",
                Debug: (debug.IsChecked == true) == (a.Debug == true) ? a.Debug : debug.IsChecked == true,
                AllowOnlineEdits: !aoeApplies ? null : (aoe.IsChecked == true) == (a.AllowOnlineEdits != false) ? a.AllowOnlineEdits : aoe.IsChecked == true);
            var trial = p.Clone();
            if (ProgramFileProperties.Apply(trial, file, nm, want) is { } err) { await Ui.Message(this, Title!, err); return; }
            bool changed = ProgramFileProperties.Name(trial, file) != ProgramFileProperties.Name(p, file)
                || !Equals(trial.ProgramFileAttributes.GetValueOrDefault(file), p.ProgramFileAttributes.GetValueOrDefault(file));
            if (changed)
                doc.Edit(renameOnly ? $"Rename LAD {file}" : $"Program File Properties LAD {file}",
                    q => { if (ProgramFileProperties.Apply(q, file, nm, want) is { } e) throw new InvalidOperationException(e); });
            Close();
        };
    }
}

/// <summary>Create Program File (help 209022): Number, Name (10), Description (50). Offline only; one file at a time.</summary>
sealed class CreateProgramFileWindow : Window
{
    public CreateProgramFileWindow(LadderDocument doc)
    {
        var p = doc.Program;
        Title = "Create Program File";
        Width = 480; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        int next = Enumerable.Range(3, 253).FirstOrDefault(n => p.FindFile(n) is null, 0);
        var num = new TextBox { Text = next.ToString(), Width = 60 };
        var name = new TextBox { Width = 160, MaxLength = DataFileProperties.NameMax };
        var desc = new TextBox { Width = 330, MaxLength = DataFileProperties.DescriptionMax };
        var form = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
        form.Children.Add(Ui.LabeledRow("Number:", num));
        form.Children.Add(Ui.LabeledRow("Name:", name));
        form.Children.Add(Ui.LabeledRow("Description:", desc));
        form.Children.Add(new TextBlock { Text = "Help 209022. Debug, Allow Online Edits and View Disable are set afterwards in Properties. Number ranges (5-9) are not built.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        form.Children.Add(buttons);
        Content = form;
        cancel.Click += (_, _) => Close();
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = OK).
        UnsavedGuard.ForForm(this, ok, "the new program file");
        ok.Click += async (_, _) =>
        {
            if (!int.TryParse((num.Text ?? "").Trim(), out int n)) { await Ui.Message(this, Title!, "Number: a whole number."); return; }
            string nm = name.Text ?? "", ds = desc.Text ?? "";
            if (ProgramFileProperties.Create(p.Clone(), n, nm, ds) is { } err) { await Ui.Message(this, Title!, err); return; }
            doc.Edit($"Create LAD {n}", q => { if (ProgramFileProperties.Create(q, n, nm, ds) is { } e) throw new InvalidOperationException(e); });
            Close();
        };
    }
}
