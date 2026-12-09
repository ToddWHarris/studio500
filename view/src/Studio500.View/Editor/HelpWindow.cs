using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>
/// 0.4.16 the Designer's offline Help window. A topic list grouped by category with a search box on the left, the
/// topic on the right, See also links, and Back / Forward. The text is HelpLibrary (embedded in the app), so nothing is
/// fetched. One window is reused: the Designer calls Navigate when Help is asked for again.
/// </summary>
sealed class HelpWindow : Window
{
    readonly TextBox _search = new() { PlaceholderText = "Search Help", Margin = new Thickness(8, 8, 8, 4) };
    readonly ListBox _list = new() { Background = Brushes.Transparent };
    readonly StackPanel _content = new() { Margin = new Thickness(20, 12, 20, 24), Spacing = 6 };
    readonly ScrollViewer _view;
    readonly Button _back, _fwd;
    readonly List<string> _history = [];
    int _pos = -1;
    bool _suppress;

    public string? CurrentTopicId { get; private set; }

    /// <summary>The whole topic as one visual (captures render it in full, not only the part that fits the window).</summary>
    public Control TopicVisual => _content;

    internal static void SetOpen(HelpWindow w) => Open = w;

    /// <summary>The window that is open now (null when none), for the Designer and the self tests.</summary>
    public static HelpWindow? Open { get; private set; }

    public HelpWindow()
    {
        Title = "Studio 500 HMI Designer Help";
        Width = 980; Height = 700; MinWidth = 640; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        DesignerUi.StyleWindow(this);
        Name = "helpWindow";

        _back = DesignerUi.Btn("Back", (_, _) => Step(-1), 70); _back.Name = "helpBack";
        _fwd = DesignerUi.Btn("Forward", (_, _) => Step(1), 80); _fwd.Name = "helpForward";
        var contents = DesignerUi.Btn("Contents", (_, _) => { _search.Text = ""; Fill(); }, 80);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 6), Children = { _back, _fwd, contents } };
        var barBorder = new Border { Background = DesignerUi.Bar, BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };

        _search.Name = "helpSearch";
        _list.Name = "helpTopicList";
        _search.TextChanged += (_, _) => Fill();
        _list.SelectionChanged += (_, _) =>
        {
            if (_suppress) return;
            if (_list.SelectedItem is ListBoxItem { Tag: string id }) Navigate(id);
        };
        var left = new DockPanel { Width = 270, Background = DesignerUi.Panel };
        DockPanel.SetDock(_search, Dock.Top);
        left.Children.Add(_search);
        left.Children.Add(_list);
        var leftBorder = new Border { BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(0, 0, 1, 0), Child = left };

        _view = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = _content, Background = DesignerUi.Surface };
        var root = new DockPanel();
        DockPanel.SetDock(barBorder, Dock.Top);
        DockPanel.SetDock(leftBorder, Dock.Left);
        root.Children.Add(barBorder);
        root.Children.Add(leftBorder);
        root.Children.Add(_view);
        Content = root;

        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Opened += (_, _) => Open = this;
        Closed += (_, _) => { if (ReferenceEquals(Open, this)) Open = null; };
        Fill();
        UpdateNav();
    }

    /// <summary>Show a topic and put it in the Back history. An unknown id shows the first topic.</summary>
    public void Navigate(string? topicId, bool record = true)
    {
        var t = HelpLibrary.Find(topicId) ?? HelpLibrary.All[0];
        if (record)
        {
            if (_pos >= 0 && _pos < _history.Count && _history[_pos] == t.Id) { Show(t); return; }
            if (_pos < _history.Count - 1) _history.RemoveRange(_pos + 1, _history.Count - _pos - 1);
            _history.Add(t.Id); _pos = _history.Count - 1;
        }
        Show(t);
    }

    void Step(int dir)
    {
        int n = _pos + dir;
        if (n < 0 || n >= _history.Count) return;
        _pos = n;
        Navigate(_history[_pos], record: false);
    }

    void UpdateNav() { _back.IsEnabled = _pos > 0; _fwd.IsEnabled = _pos >= 0 && _pos < _history.Count - 1; }

    void Fill()
    {
        var words = (_search.Text ?? "").Trim();
        var hits = HelpLibrary.Search(words);
        _suppress = true;
        _list.Items.Clear();
        foreach (var cat in HelpLibrary.Categories)
        {
            var inCat = hits.Where(t => t.Category == cat).ToList();
            if (inCat.Count == 0) continue;
            _list.Items.Add(new ListBoxItem { Content = cat, IsEnabled = false, FontWeight = FontWeight.Bold, Foreground = DesignerUi.Text, Margin = new Thickness(0, 6, 0, 0) });
            foreach (var t in inCat)
                _list.Items.Add(new ListBoxItem { Content = t.Title, Tag = t.Id, Margin = new Thickness(10, 0, 0, 0), Foreground = DesignerUi.Text });
        }
        SelectCurrent();
        _suppress = false;
    }

    void SelectCurrent()
    {
        foreach (var o in _list.Items)
            if (o is ListBoxItem { Tag: string id } li && id == CurrentTopicId) { _list.SelectedItem = li; return; }
        _list.SelectedItem = null;
    }

    void Show(HelpTopic t)
    {
        CurrentTopicId = t.Id;
        Title = "Help: " + t.Title;
        _suppress = true; SelectCurrent(); _suppress = false;
        _content.Children.Clear();
        _content.Children.Add(new TextBlock { Text = t.Category, FontSize = 12, Foreground = DesignerUi.Muted });
        _content.Children.Add(new TextBlock { Name = "helpTitle", Text = t.Title, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = DesignerUi.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        Grid? table = null;
        foreach (var b in t.Blocks)
        {
            if (b.Kind != HelpBlockKind.TableRow) table = null;
            switch (b.Kind)
            {
                case HelpBlockKind.Heading:
                    _content.Children.Add(new TextBlock { Text = b.Text, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text, Margin = new Thickness(0, 12, 0, 2), TextWrapping = TextWrapping.Wrap });
                    break;
                case HelpBlockKind.SubHeading:
                    _content.Children.Add(new TextBlock { Text = b.Text, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Muted, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap });
                    break;
                case HelpBlockKind.Paragraph:
                    _content.Children.Add(Body(b.Text));
                    break;
                case HelpBlockKind.Bullet:
                    _content.Children.Add(Row("\u2022", b.Text));
                    break;
                case HelpBlockKind.Step:
                    _content.Children.Add(Row(b.Number + ".", b.Text));
                    break;
                case HelpBlockKind.Note:
                    _content.Children.Add(new Border
                    {
                        BorderBrush = new SolidColorBrush(Color.Parse(Dc.AccentHex)), BorderThickness = new Thickness(3, 0, 0, 0),
                        Background = DesignerUi.Panel, Padding = new Thickness(10, 6), Margin = new Thickness(0, 4),
                        Child = Body(b.Text)
                    });
                    break;
                case HelpBlockKind.TableRow:
                    if (table is null)
                    {
                        table = new Grid { Margin = new Thickness(0, 2) };
                        table.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto) { MaxWidth = 260 });
                        table.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                        _content.Children.Add(table);
                    }
                    AddRow(table, b.Cells ?? [b.Text]);
                    break;
            }
        }
        var see = t.See.Select(HelpLibrary.Find).Where(x => x is not null).Select(x => x!).ToList();
        if (see.Count > 0)
        {
            _content.Children.Add(new TextBlock { Text = "See also", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text, Margin = new Thickness(0, 16, 0, 2) });
            var wrap = new WrapPanel();
            foreach (var s in see)
            {
                var id = s.Id;
                var link = new Button
                {
                    Content = s.Title, Name = "see_" + id, Padding = new Thickness(6, 2), Margin = new Thickness(0, 0, 8, 4), Background = Brushes.Transparent,
                    Foreground = new SolidColorBrush(Color.Parse("#7FB2FF")), Cursor = new Cursor(StandardCursorType.Hand)
                };
                link.Click += (_, _) => Navigate(id);
                wrap.Children.Add(link);
            }
            _content.Children.Add(wrap);
        }
        _view.Offset = default;
        UpdateNav();
    }

    static TextBlock Body(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Text, FontSize = 14, LineHeight = 20 };

    static Control Row(string mark, string text)
    {
        var g = new Grid { Margin = new Thickness(8, 1, 0, 1) };
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(26)));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        g.Children.Add(new TextBlock { Text = mark, Foreground = DesignerUi.Muted, FontSize = 14 });
        var tb = Body(text); Grid.SetColumn(tb, 1); g.Children.Add(tb);
        return g;
    }

    static void AddRow(Grid g, string[] cells)
    {
        int r = g.RowDefinitions.Count;
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var first = new TextBlock { Text = cells[0], FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 14, 3) };
        Grid.SetRow(first, r); g.Children.Add(first);
        var second = Body(string.Join("  ", cells.Skip(1)));
        second.Margin = new Thickness(0, 3);
        Grid.SetRow(second, r); Grid.SetColumn(second, 1); g.Children.Add(second);
    }

    /// <summary>Every piece of text on the topic now shown (self tests and the checklist capture).</summary>
    public string RenderedText()
    {
        var sb = new System.Text.StringBuilder();
        void Walk(Control c)
        {
            if (c is TextBlock tb && !string.IsNullOrEmpty(tb.Text)) sb.AppendLine(tb.Text);
            else if (c is Button { Content: string s }) sb.AppendLine(s);
            else if (c is Border { Child: Control bc }) Walk(bc);
            else if (c is Panel p) foreach (var ch in p.Children.OfType<Control>()) Walk(ch);
        }
        Walk(_content);
        return sb.ToString();
    }

    /// <summary>Titles of the topics listed on the left now (tests).</summary>
    public IReadOnlyList<string> ListedIds => _list.Items.OfType<ListBoxItem>().Where(i => i.Tag is string).Select(i => (string)i.Tag!).ToList();

    public void SetSearch(string text) => _search.Text = text;
    public void GoBack() => Step(-1);
    public void GoForward() => Step(1);
    public void ClickSeeAlso(string id)
    {
        foreach (var b in AllButtons(_content)) if (b.Name == "see_" + id) { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); return; }
        throw new InvalidOperationException("no See also link " + id);
    }
    static IEnumerable<Button> AllButtons(Control c)
    {
        if (c is Button b) yield return b;
        if (c is Panel p) foreach (var ch in p.Children.OfType<Control>()) foreach (var x in AllButtons(ch)) yield return x;
        if (c is Border { Child: Control bc }) foreach (var x in AllButtons(bc)) yield return x;
    }
}
