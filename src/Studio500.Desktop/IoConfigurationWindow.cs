// Copyright (c) Bartlow Enterprises. All rights reserved.
// Controller > I/O Configuration. Current Cards Available from the team's cited
// 1762 catalog. No "Other - Requires I/O Card Type ID". No invented currents.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Expansion;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class IoConfigurationWindow : Window
{
    readonly LadderDocument _doc;
    readonly IoConfiguration _cfg;
    /// <summary>A slot was added, removed or replaced since the window opened (not applied yet).</summary>
    bool _changed;
    ListBox _slots = null!;
    ListBox _cards = null!;
    TextBlock _power = null!;
    TextBlock _conflict = null!;
    TextBlock _status = null!;
    Border _conflictBox = null!;
    Button _add = null!;
    Button _remove = null!;
    Button _replace = null!;

    public IoConfigurationWindow(LadderDocument doc, IoConfiguration? cfg = null)
    {
        _doc = doc;
        _cfg = cfg ?? IoConfiguration.FromProgram(doc.Program);
        Title = "I/O Configuration";
        Width = 980;
        Height = 820;
        MinWidth = 800;
        MinHeight = 640;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        FontFamily = StudioUi.Sans;

        var intro = new TextBlock
        {
            Text = $"{_cfg.FamilyName} (bulletin {_cfg.Bulletin}): up to {_cfg.MaxModules} expansion modules in slots 1 to {_cfg.MaxModules}. "
                 + "Embedded I/O is slot 0. The same 18 Bulletin 1762 cards are listed for MicroLogix 1100 and MicroLogix 1400. "
                 + "There are no slot-type rules; the limits are the module count, power budget, and heat (system loading).",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 10, 12, 6),
            FontSize = 12,
            Foreground = StudioUi.TextBrush,
        };

        var slotHeader = HeaderRow(false, "Slot", "Catalog", "Description", "In", "Out", "Config");
        _slots = new ListBox
        {
            MinHeight = 160,
            Background = StudioUi.CardBrush,
            Foreground = StudioUi.TextBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
        };
        _slots.ItemTemplate = new FuncDataTemplate<SlotRow>((r, _) => r.View, true);
        _slots.SelectionChanged += (_, _) => UpdateButtons();

        var slotLabel = StudioUi.SectionLabel("Slots");
        var slotHint = new TextBlock
        {
            Text = "Expansion slots stay contiguous (1, 2, 3, ...), like RSLogix 500. Removing a card shifts the cards after it down.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 0, 12, 6),
            FontSize = 11,
            Foreground = StudioUi.MutedBrush,
        };

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 6, 12, 8), Spacing = 8 };
        _add = ActionButton("Add");
        _remove = ActionButton("Remove");
        _replace = ActionButton("Replace");
        _add.Click += (_, _) => DoAdd();
        _remove.Click += (_, _) => DoRemove();
        _replace.Click += (_, _) => DoReplace();
        btns.Children.Add(_add);
        btns.Children.Add(_remove);
        btns.Children.Add(_replace);
        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            FontSize = 12,
            Foreground = StudioUi.MutedBrush,
        };
        btns.Children.Add(_status);

        var cardLabel = StudioUi.SectionLabel("Current Cards Available");
        var cardHint = new TextBlock
        {
            Text = "Catalog number, description, and input/output word counts. This list does not include Other - Requires I/O Card Type ID.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 0, 12, 6),
            FontSize = 11,
            Foreground = StudioUi.MutedBrush,
        };
        var cardHeader = HeaderRow(true, "Catalog", "Description", "In", "Out", "Config");
        _cards = new ListBox
        {
            MinHeight = 180,
            Background = StudioUi.CardBrush,
            Foreground = StudioUi.TextBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
        };
        _cards.ItemTemplate = new FuncDataTemplate<CardRow>((r, _) => r.View, true);
        _cards.SelectionChanged += (_, _) => UpdateButtons();
        _cards.DoubleTapped += (_, _) => { if (_cfg.CanAdd) DoAdd(); else DoReplace(); };

        _power = new TextBlock
        {
            Text = _cfg.PowerBudgetNote(),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = StudioUi.MutedBrush,
            Margin = new Thickness(10),
        };
        var powerBox = new Border
        {
            Background = StudioUi.InfoBgBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 8, 12, 6),
            Child = _power,
        };

        _conflict = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = StudioUi.AmberTextBrush,
            Margin = new Thickness(10),
        };
        _conflictBox = new Border
        {
            Background = StudioUi.AmberBgBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(12, 0, 12, 6),
            IsVisible = false,
            Child = _conflict,
        };

        var apply = new Button { Content = "Apply", MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
        apply.Click += (_, _) => { Apply(); Close(); };
        var close = new Button { Content = "Close", MinWidth = 88 };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 8),
        };
        buttons.Children.Add(apply);
        buttons.Children.Add(close);
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = Apply).
        UnsavedGuard.ForForm(this, apply, "I/O Configuration", () => _changed);

        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 0 intro
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 1 slot labels
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 2 slot header
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 3 slots (fixed height so all 1100 slots show)
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 4 buttons
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 5 card labels
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 6 card header
        main.RowDefinitions.Add(new RowDefinition(new GridLength(1.15, GridUnitType.Star)) { MinHeight = 180 }); // 7 cards
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 8 power
        main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));              // 9 conflict

        var slotHeadBlock = new StackPanel();
        slotHeadBlock.Children.Add(slotLabel);
        slotHeadBlock.Children.Add(slotHint);
        var cardHeadBlock = new StackPanel();
        cardHeadBlock.Children.Add(cardLabel);
        cardHeadBlock.Children.Add(cardHint);
        slotHeader.Margin = new Thickness(12, 0, 12, 0);
        _slots.Margin = new Thickness(12, 0, 12, 0);
        _slots.Height = 216; // slot 0 plus four expansion rows, no clipping
        cardHeader.Margin = new Thickness(12, 0, 12, 0);
        _cards.Margin = new Thickness(12, 0, 12, 0);
        Control[] placed = { intro, slotHeadBlock, slotHeader, _slots, btns, cardHeadBlock, cardHeader, _cards, powerBox, _conflictBox };
        for (int i = 0; i < placed.Length; i++)
        {
            Grid.SetRow(placed[i], i);
            main.Children.Add(placed[i]);
        }

        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(main);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };

        FillSlots();
        FillCards();
        RefreshNotes();
        UpdateButtons();
    }

    static Button ActionButton(string text) => new()
    {
        Content = text,
        MinWidth = 88,
        Padding = new Thickness(12, 4),
    };

    static Control HeaderRow(bool cards, params string[] titles)
    {
        var g = cards ? CardCols() : SlotCols();
        for (int i = 0; i < titles.Length; i++)
            g.Children.Add(Head(titles[i], i));
        return new Border
        {
            Background = StudioUi.BoxHeaderBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1, 1, 1, 0),
            Padding = new Thickness(0, 2, 0, 2),
            Child = g,
        };
    }

    static Grid SlotCols()
    {
        var g = new Grid { Margin = new Thickness(8, 0), MinHeight = 22 };
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(80)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(130)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(56)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(56)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(72)));
        return g;
    }

    static Grid CardCols()
    {
        var g = new Grid { Margin = new Thickness(8, 0), MinHeight = 22 };
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(130)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(56)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(56)));
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(72)));
        return g;
    }

    static TextBlock Head(string text, int col)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioUi.MutedBrush,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(t, col);
        return t;
    }

    static TextBlock Cell(string text, int col, bool muted = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = muted ? StudioUi.MutedBrush : StudioUi.TextBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(t, col);
        return t;
    }

    void FillSlots()
    {
        int keep = (_slots.SelectedItem as SlotRow)?.Slot.Number ?? 0;
        var items = new List<SlotRow>();
        foreach (var s in _cfg.Slots.OrderBy(s => s.Number))
            items.Add(new SlotRow(s, RowForSlot(s)));
        _slots.ItemsSource = items;
        _slots.SelectedItem = items.FirstOrDefault(r => r.Slot.Number == keep) ?? items.FirstOrDefault();
    }

    Control RowForSlot(IoSlot s)
    {
        var g = SlotCols();
        string cfg = s.ConfigWords is int n ? n.ToString() : (s.IsEmbedded ? "" : "-");
        if (s.ConfigConflict) cfg = cfg + " *";
        g.Children.Add(Cell(s.IsEmbedded ? "0 (base)" : s.Number.ToString(), 0));
        g.Children.Add(Cell(s.Catalog, 1));
        g.Children.Add(Cell(s.Description, 2));
        g.Children.Add(Cell(s.InWords.ToString(), 3));
        g.Children.Add(Cell(s.OutWords.ToString(), 4));
        g.Children.Add(Cell(cfg, 5, s.ConfigConflict));
        return g;
    }

    void FillCards()
    {
        var items = new List<CardRow>();
        foreach (var m in _cfg.CardsAvailable())
        {
            if (ExpansionCatalog.IsOtherOption(m.Catalog)) continue;
            var g = CardCols();
            string cfg = m.ConfigWords is int n ? n.ToString() : "-";
            g.Children.Add(Cell(m.Catalog, 0));
            g.Children.Add(Cell(m.Description, 1));
            g.Children.Add(Cell(m.InWords.ToString(), 2));
            g.Children.Add(Cell(m.OutWords.ToString(), 3));
            g.Children.Add(Cell(cfg, 4));
            items.Add(new CardRow(m, g));
        }
        _cards.ItemsSource = items;
        if (items.Count > 0) _cards.SelectedIndex = 0;
    }

    void RefreshNotes()
    {
        _power.Text = _cfg.PowerBudgetNote();
        var conflict = _cfg.It4ConflictNote();
        _conflictBox.IsVisible = conflict is not null;
        _conflict.Text = conflict ?? "";
    }

    void UpdateButtons()
    {
        var slot = (_slots.SelectedItem as SlotRow)?.Slot;
        var card = (_cards.SelectedItem as CardRow)?.Module;
        _add.IsEnabled = _cfg.CanAdd && card is not null;
        _remove.IsEnabled = slot is { IsEmbedded: false };
        _replace.IsEnabled = slot is { IsEmbedded: false } && card is not null;
        if (slot is { IsEmbedded: true })
            _status.Text = "Slot 0 is the embedded I/O of the controller. Choose an expansion slot to remove or replace a card.";
        else if (!_cfg.CanAdd)
            _status.Text = $"All {_cfg.MaxModules} expansion slots are filled. Replace a card, or remove one to add another.";
        else
            _status.Text = card is null ? "Select a card in Current Cards Available, then Add or Replace." : "";
    }

    void DoAdd()
    {
        if (_cards.SelectedItem is not CardRow card) { SetError("Select a card in Current Cards Available first."); return; }
        var err = _cfg.Add(card.Module.Catalog);
        if (err is not null) { SetError(err); return; }
        _changed = true;
        FillSlots();
        _slots.SelectedItem = (_slots.ItemsSource as IEnumerable<SlotRow>)?.LastOrDefault(r => !r.Slot.IsEmbedded);
        RefreshNotes();
        UpdateButtons();
        _status.Text = $"Added {card.Module.Catalog} in slot {_cfg.ExpansionCount}.";
        _status.Foreground = StudioUi.TextBrush;
    }

    void DoRemove()
    {
        if (_slots.SelectedItem is not SlotRow row || row.Slot.IsEmbedded)
        { SetError("Select an expansion slot to remove."); return; }
        int n = row.Slot.Number;
        var err = _cfg.Remove(n);
        if (err is not null) { SetError(err); return; }
        _changed = true;
        FillSlots();
        RefreshNotes();
        UpdateButtons();
        _status.Text = $"Removed the card from slot {n}. Remaining cards were shifted down.";
        _status.Foreground = StudioUi.TextBrush;
    }

    void DoReplace()
    {
        if (_slots.SelectedItem is not SlotRow row || row.Slot.IsEmbedded)
        { SetError("Select an expansion slot to replace."); return; }
        if (_cards.SelectedItem is not CardRow card)
        { SetError("Select a card in Current Cards Available first."); return; }
        var err = _cfg.Replace(row.Slot.Number, card.Module.Catalog);
        if (err is not null) { SetError(err); return; }
        _changed = true;
        int keep = row.Slot.Number;
        FillSlots();
        _slots.SelectedItem = (_slots.ItemsSource as IEnumerable<SlotRow>)?.FirstOrDefault(r => r.Slot.Number == keep);
        RefreshNotes();
        UpdateButtons();
        _status.Text = $"Slot {keep} is now {card.Module.Catalog}.";
        _status.Foreground = StudioUi.TextBrush;
    }

    void SetError(string msg)
    {
        _status.Text = msg;
        _status.Foreground = StudioUi.DangerBrush;
    }

    void Apply()
    {
        _doc.Edit("I/O Configuration", p => _cfg.ApplyTo(p));
    }

    sealed record SlotRow(IoSlot Slot, Control View)
    {
        public override string ToString() => Slot.Catalog;
    }

    sealed record CardRow(ExpansionModule Module, Control View)
    {
        public override string ToString() => Module.Catalog;
    }
}
