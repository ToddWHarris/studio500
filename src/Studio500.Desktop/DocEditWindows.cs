// Copyright (c) Bartlow Enterprises. All rights reserved.
// Documentation-only dialogs: address symbol/description (the .EAS) and a rung comment
// (_RUNGS.txt). Neither talks to a PLC. Limits match AddressAssist (RSLogix 500 help).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

/// <summary>Edit the symbol and up to five 20-character description lines of one address.</summary>
public sealed class AddressDocWindow : Window
{
    readonly LadderProgram _program;
    readonly string _addr;
    readonly TextBox _sym;
    readonly TextBox[] _lines;
    readonly TextBlock _status;
    readonly Button _ok;
    readonly Button? _copy;
    readonly string _symAtOpen;
    readonly List<string> _descAtOpen;

    public bool Confirmed { get; private set; }
    public string Symbol => _sym.Text ?? "";
    public List<string> Description => AddressAssist.DescriptionLinesOf(string.Join("\n", _lines.Select(b => b.Text ?? "")));

    public AddressDocWindow(LadderProgram program, string addr)
    {
        _program = program;
        _addr = addr;
        var exact = AddressAssist.ExactDocs(program, addr);
        var resolved = AddressAssist.ResolvedDocs(program, addr);
        _symAtOpen = exact.Symbol;
        _descAtOpen = exact.Description.ToList();

        Title = "Edit Description";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;

        var root = new StackPanel { Margin = new Thickness(16), Spacing = 8 };

        root.Children.Add(new TextBlock
        {
            Text = "Documentation only. Save (Ctrl+S) writes the .EAS sidecar. Undo with Ctrl+Z. This does not change the PLC.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioUi.MutedBrush
        });

        root.Children.Add(Labeled("Address", ReadOnlyBox(addr)));

        _sym = FieldBox(exact.Symbol, DocFieldLimits.EditorMaxLength(AddressAssist.SymbolMax, exact.Symbol));
        _sym.TextChanged += (_, _) =>
        {
            var cap = DocFieldLimits.EditorMaxLength(AddressAssist.SymbolMax, _sym.Text);
            if (_sym.MaxLength != cap) _sym.MaxLength = cap;
            Check();
        };
        root.Children.Add(Labeled("Symbol", _sym));
        root.Children.Add(new TextBlock
        {
            Text = $"Up to {AddressAssist.SymbolMax} characters, letters A-Z, numerals and underscore. Shown in capitals.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = StudioUi.MutedBrush
        });

        root.Children.Add(new TextBlock
        {
            Text = $"Description (up to {AddressAssist.DescriptionLines} lines, {AddressAssist.DescriptionLineMax} characters each)",
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioUi.TextBrush
        });
        _lines = new TextBox[AddressAssist.DescriptionLines];
        for (int i = 0; i < _lines.Length; i++)
        {
            var text = i < exact.Description.Count ? exact.Description[i] : "";
            _lines[i] = FieldBox(text, DocFieldLimits.EditorMaxLength(AddressAssist.DescriptionLineMax, text));
            int line = i;
            _lines[i].TextChanged += (_, _) =>
            {
                var cap = DocFieldLimits.EditorMaxLength(AddressAssist.DescriptionLineMax, _lines[line].Text);
                if (_lines[line].MaxLength != cap) _lines[line].MaxLength = cap;
            };
            int n = i + 1;
            _lines[i].TextChanged += (_, _) => Check();
            root.Children.Add(LineRow(n, _lines[i]));
        }

        if (resolved.Inherited && resolved.From is string from)
        {
            var inherited = AddressAssist.ExactDocs(program, from);
            var shown = new List<string>();
            if (inherited.Symbol.Length > 0) shown.Add("<" + inherited.Symbol + ">");
            shown.AddRange(inherited.Description);
            var note = new Border
            {
                Background = StudioUi.InfoBgBrush,
                BorderBrush = StudioUi.LineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8),
                Child = new TextBlock
                {
                    Text = exact.Symbol.Length == 0 && exact.Description.Count == 0
                        ? $"{addr} currently shows the documentation of {from} (inherited). Type a symbol or description here to override it for this bit only."
                        : $"{addr} has its own documentation. {from} still has: " + string.Join(" / ", shown),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = StudioUi.TextBrush
                }
            };
            root.Children.Add(note);
            if (exact.Symbol.Length == 0 && exact.Description.Count == 0)
            {
                _copy = new Button { Content = "Copy from " + from, HorizontalAlignment = HorizontalAlignment.Left };
                var src = from;
                _copy.Click += (_, _) =>
                {
                    var par = AddressAssist.ExactDocs(_program, src);
                    _sym.Text = par.Symbol;
                    for (int i = 0; i < _lines.Length; i++)
                        _lines[i].Text = i < par.Description.Count ? par.Description[i] : "";
                    Check();
                };
                root.Children.Add(_copy);
            }
        }

        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush, MinHeight = 18 };
        root.Children.Add(_status);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var clear = new Button { Content = "Clear" };
        var cancel = new Button { Content = "Cancel" };
        _ok = new Button { Content = "OK", MinWidth = 80 };
        clear.Click += (_, _) =>
        {
            _sym.Text = "";
            foreach (var b in _lines) b.Text = "";
            Check();
        };
        cancel.Click += (_, _) => Close(false);
        _ok.Click += (_, _) =>
        {
            if (!Check()) return;
            Confirmed = true;
            Close(true);
        };
        buttons.Children.Add(clear);
        buttons.Children.Add(cancel);
        buttons.Children.Add(_ok);
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = OK).
        UnsavedGuard.ForForm(this, _ok, "the description of " + _addr);
        root.Children.Add(buttons);

        Content = root;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(false); e.Handled = true; }
        };
        Check();
    }

    bool Unchanged =>
        string.Equals((_sym.Text ?? "").Trim().ToUpperInvariant(), _symAtOpen, StringComparison.Ordinal)
        && Description.SequenceEqual(_descAtOpen);

    bool Check()
    {
        var errs = AddressAssist.ValidateSymbol(_program, _addr, _sym.Text ?? "")
            .Concat(AddressAssist.ValidateDescription(Description))
            .Where(x => x.Severity == Severity.Error)
            .Select(x => x.Message)
            .ToList();
        if (errs.Count > 0 && !Unchanged)
        {
            _status.Text = string.Join("\n", errs);
            _status.Foreground = StudioUi.DangerBrush;
            _ok.IsEnabled = false;
            return false;
        }
        if (errs.Count > 0 && Unchanged)
        {
            _status.Text = string.Join("\n", errs) + "\nImported text is over the documented limit and was kept as-is (not cut). OK leaves it unchanged. To edit it, first shorten it to the limit.";
            _status.Foreground = StudioUi.MutedBrush;
            _ok.IsEnabled = true;
            return true;
        }
        _status.Text = "";
        _status.Foreground = StudioUi.MutedBrush;
        _ok.IsEnabled = true;
        return true;
    }

    static TextBox FieldBox(string text, int max)
    {
        return new TextBox
        {
            Text = text,
            MaxLength = max,
            FontFamily = StudioUi.Mono,
            Width = 260,
            Background = StudioUi.BoxBgBrush,
            Foreground = StudioUi.TextBrush,
            CaretBrush = StudioUi.TextBrush
        };
    }

    static TextBox ReadOnlyBox(string text)
    {
        return new TextBox
        {
            Text = text,
            IsReadOnly = true,
            FontFamily = StudioUi.Mono,
            FontWeight = FontWeight.Bold,
            Width = 260,
            Background = StudioUi.BoxBgBrush,
            Foreground = StudioUi.TextBrush,
            CaretBrush = StudioUi.MutedBrush
        };
    }

    static StackPanel Labeled(string label, Control field)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock
        {
            Text = label,
            Width = 90,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioUi.TextBrush
        });
        row.Children.Add(field);
        return row;
    }

    static StackPanel LineRow(int n, TextBox box)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock
        {
            Text = n.ToString(),
            Width = 24,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = StudioUi.MutedBrush
        });
        row.Children.Add(box);
        return row;
    }
}

/// <summary>Edit the page title and rung comment of one rung (RSLogix 500 Rung Comment/Page Title).
/// Page title: 80 ASCII characters (help 199387, 208599, 209167). Rung comment: up to 64K characters
/// (help 208599, 209167); the edit cap is DocFieldLimits.RungCommentMaxChars.</summary>
public sealed class RungCommentWindow : Window
{
    readonly TextBox _title;
    readonly TextBox _text;
    readonly string _titleAtOpen;
    readonly string _commentAtOpen;

    public bool Confirmed { get; private set; }
    public string Value => _text.Text ?? "";
    public string PageTitle => _title.Text ?? "";

    public RungCommentWindow(int rung, string? comment, string? title = null)
    {
        _titleAtOpen = title ?? "";
        _commentAtOpen = comment ?? "";
        Title = $"Rung {rung:0000} comment / page title";
        Width = 640;
        Height = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = true;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;

        var root = new DockPanel { Margin = new Thickness(16) };
        var prompt = new TextBlock
        {
            Text = "Page title (up to 80 characters, help 199387) and rung comment (up to 64K characters, help 208599; a different limit than the other documentation fields). Documentation only. Save (Ctrl+S) writes the comment and title with the program. Undo with Ctrl+Z. This does not change the PLC.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioUi.MutedBrush,
            Margin = new Thickness(0, 0, 0, 8)
        };
        DockPanel.SetDock(prompt, Dock.Top);

        _title = new TextBox
        {
            Text = _titleAtOpen,
            MaxLength = DocFieldLimits.EditorMaxLength(DocFieldLimits.PageTitleMax, _titleAtOpen),
            FontFamily = StudioUi.Mono,
            Background = StudioUi.BoxBgBrush,
            Foreground = StudioUi.TextBrush,
            CaretBrush = StudioUi.TextBrush,
            Margin = new Thickness(0, 0, 0, 8)
        };
        _title.TextChanged += (_, _) =>
        {
            var cap = DocFieldLimits.EditorMaxLength(DocFieldLimits.PageTitleMax, _title.Text);
            if (_title.MaxLength != cap) _title.MaxLength = cap;
        };

        var titleRow = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        titleRow.Children.Add(new TextBlock { Text = "Page title", FontWeight = FontWeight.SemiBold, Foreground = StudioUi.TextBrush, Margin = new Thickness(0, 0, 0, 4) });
        titleRow.Children.Add(_title);
        DockPanel.SetDock(titleRow, Dock.Top);

        _text = new TextBox
        {
            Text = _commentAtOpen,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxLength = DocFieldLimits.EditorMaxLength(DocFieldLimits.RungCommentMaxChars, _commentAtOpen),
            FontFamily = StudioUi.Mono,
            Background = StudioUi.BoxBgBrush,
            Foreground = StudioUi.TextBrush,
            CaretBrush = StudioUi.TextBrush
        };
        _text.TextChanged += (_, _) =>
        {
            var cap = DocFieldLimits.EditorMaxLength(DocFieldLimits.RungCommentMaxChars, _text.Text);
            if (_text.MaxLength != cap) _text.MaxLength = cap;
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var clear = new Button { Content = "Clear" };
        var cancel = new Button { Content = "Cancel" };
        var ok = new Button { Content = "OK", MinWidth = 80 };
        clear.Click += (_, _) => { _title.Text = ""; _text.Text = ""; };
        cancel.Click += (_, _) => Close(false);
        ok.Click += (_, _) =>
        {
            // Unchanged over-limit imported text is not rewritten (OK just closes).
            bool titleOk = (_title.Text ?? "").Length <= DocFieldLimits.PageTitleMax
                || string.Equals(_title.Text ?? "", _titleAtOpen, StringComparison.Ordinal);
            bool commentOk = (_text.Text ?? "").Length <= DocFieldLimits.RungCommentMaxChars
                || string.Equals(_text.Text ?? "", _commentAtOpen, StringComparison.Ordinal);
            if (!titleOk || !commentOk) return;
            Confirmed = true;
            Close(true);
        };
        buttons.Children.Add(clear);
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = OK).
        UnsavedGuard.ForForm(this, ok, "the rung comment");
        DockPanel.SetDock(buttons, Dock.Bottom);

        root.Children.Add(prompt);
        root.Children.Add(titleRow);
        root.Children.Add(buttons);
        root.Children.Add(_text);
        Content = root;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(false); e.Handled = true; }
        };
    }
}
