// Copyright (c) Bartlow Enterprises. All rights reserved.
// Admin Settings, opened from the Launcher. Replaces Studio 500 Setup (retired). Three tabs:
//   Server  the OPC UA project name, endpoint, listen address and the master write switch
//   Users   the shop-floor accounts (one place; the Operator and Engineer roles)
//   Topics  what OUTSIDE OPC clients can see. The Server can reach every address of a PLC (RSLinx style, N7:0); a Topic
//           lists the addresses it publishes. Outside clients are read-only; a Topic grants write one address at a time.
// The PLC list is in Logic > Comms > PLC List and shares this window's config file.
// Everything is done with clicks and typed addresses. No bot and no JSON editing needed.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Security;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

public sealed class AdminSettingsWindow : Window
{
    public const string WindowTitle = "Admin Settings";
    public const string TabServer = "Server";
    public const string TabUsers = "Users";
    public const string TabTopics = "Topics";
    public const string TopicsIntro = "Studio 500 reads every address of your PLCs. Outside OPC clients see only what a Topic lists, "
        + "and they can only read it. To let outside clients change one value, tick Write on that address.";
    public const string WriteHonestNote = "Write is a request. The Server still refuses a write unless its write policy allows that address, the master switch (Server tab) is on, and the user is an Operator.";

    readonly ServerConfigDoc _doc;
    bool _loading;

    // Server tab
    readonly TextBox _project = new() { Width = 260 };
    readonly TextBox _endpoint = new() { Width = 360 };
    readonly TextBox _listen = new() { Width = 160, PlaceholderText = "127.0.0.1" };
    readonly CheckBox _writesOn = new() { Content = "Allow outside clients to write (master switch)" };

    // Users tab
    readonly ListBox _users = new() { MinHeight = 200 };
    readonly TextBlock _usersFile = new() { FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };

    // Topics tab
    readonly ListBox _topicList = new() { Width = 240, MinHeight = 260 };
    readonly TextBox _tName = new() { Width = 220 };
    readonly ComboBox _tMachine = new() { Width = 220 };
    readonly TextBox _tDesc = new() { Width = 360 };
    readonly StackPanel _itemRows = new() { Spacing = 2 };
    readonly TextBox _filter = new() { Width = 260, PlaceholderText = "Type N7:0, B3, T4 ... to search or add" };
    readonly ListBox _suggest = new() { MaxHeight = 150, MinHeight = 60 };
    readonly TextBlock _source = new() { FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _topicStatus = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _noTopicNote = new() { FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
    readonly Button _newTopic = new() { Content = "New Topic", MinWidth = 100 };
    readonly Button _delTopic = new() { Content = "Delete Topic", MinWidth = 100 };
    readonly Button _addItem = new() { Content = "Add address", MinWidth = 100 };
    List<DataFileSpec> _files = new();
    string? _sourcePath;
    TextBlock? _statusLine;

    public ServerConfigDoc Doc => _doc;
    public UnsavedGuard Guard { get; }

    /// <summary>True when what is on screen differs from the last open or save.</summary>
    public bool IsDirty { get { ApplyServerFields(); return _doc.IsDirty; } }
    public TabControl Tabs { get; } = new();

    TopicConfig? ShownTopic => _topicList.SelectedIndex >= 0 && _topicList.SelectedIndex < _doc.Config.Topics.Count ? _doc.Config.Topics[_topicList.SelectedIndex] : null;

    public AdminSettingsWindow(ServerConfigDoc? doc = null)
    {
        _doc = doc ?? ServerConfigDoc.OpenDefaultOrNew();
        Title = WindowTitle + " - " + Studio500.Core.StudioProduct.Name;
        Width = 980; Height = 700; MinWidth = 820; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        StudioUi.Changed += () => { Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F1) { HelpWindows.ShowContents(this, HelpText()); e.Handled = true; }
            else if (e.Key == Key.Escape && !_filter.IsFocused) { Close(); e.Handled = true; }
        };

        Tabs.Items.Add(new TabItem { FontSize = 14, Header = TabServer, Content = BuildServerTab() });
        Tabs.Items.Add(new TabItem { FontSize = 14, Header = TabUsers, Content = BuildUsersTab() });
        Tabs.Items.Add(new TabItem { FontSize = 14, Header = TabTopics, Content = BuildTopicsTab() });

        _statusLine = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.MutedBrush };
        var save = new Button { Content = "Save", MinWidth = 90, IsDefault = true };
        var plc = new Button { Content = "PLC List...", MinWidth = 100 };
        var help = new Button { Content = "Help (F1)", MinWidth = 90 };
        var close = new Button { Content = "Close", MinWidth = 90 };
        save.Click += async (_, _) => await SaveAsync();
        plc.Click += (_, _) => OpenPlcList();
        help.Click += (_, _) => HelpWindows.ShowContents(this, HelpText());
        close.Click += (_, _) => Close();
        var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { plc, help, save, close } };
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(_statusLine);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(Tabs);
        Content = root;

        Guard = UnsavedGuard.Attach(this, () => { ApplyServerFields(); return _doc.IsDirty; }, SaveAsync, () => "the admin settings");
        _doc.Changed += () => { if (!_loading) UpdateTitle(); };
        _project.TextChanged += (_, _) => { if (!_loading) { ApplyServerFields(); UpdateTitle(); } };
        _endpoint.TextChanged += (_, _) => { if (!_loading) { ApplyServerFields(); UpdateTitle(); } };
        _listen.TextChanged += (_, _) => { if (!_loading) { ApplyServerFields(); UpdateTitle(); } };
        _writesOn.IsCheckedChanged += (_, _) => { if (!_loading) { ApplyServerFields(); UpdateTitle(); } };
        Reload();
    }

    // ---------------- Server tab ----------------

    Control BuildServerTab()
    {
        var col = new StackPanel { Margin = new Thickness(12), Spacing = 8 };
        col.Children.Add(Heading("OPC UA Server"));
        col.Children.Add(Note("How outside OPC UA clients reach Studio 500. The project name is the top folder they see."));
        col.Children.Add(Ui.LabeledRow("Project name", _project, 130));
        col.Children.Add(Ui.LabeledRow("Endpoint", _endpoint, 130));
        col.Children.Add(Ui.LabeledRow("Listen address", _listen, 130));
        col.Children.Add(Note("Use 127.0.0.1 for this computer only. A plant address lets other computers connect. 0.0.0.0 is not accepted."));
        col.Children.Add(Heading("Writes"));
        col.Children.Add(_writesOn);
        col.Children.Add(Note("Off by default. Leave it off unless an outside client must change values. " + WriteHonestNote));
        return new ScrollViewer { Content = col };
    }

    void ApplyServerFields()
    {
        _doc.Config.ProjectName = _project.Text?.Trim() ?? "";
        _doc.Config.Server.EndpointUrl = _endpoint.Text?.Trim() ?? "";
        _doc.Config.Server.ListenAddress = string.IsNullOrWhiteSpace(_listen.Text) ? null : _listen.Text.Trim();
        _doc.Config.Server.WritesEnabled = _writesOn.IsChecked == true;
    }

    // ---------------- Users tab ----------------

    Control BuildUsersTab()
    {
        var manage = new Button { Content = "Manage users...", MinWidth = 140 };
        manage.Click += async (_, _) =>
        {
            await UsersWindows.ShowManageUsers(this, LoginSession.Workstation(UsersFilePath()));
            RefillUsers();
        };
        var col = new StackPanel { Margin = new Thickness(12), Spacing = 8 };
        col.Children.Add(Heading("Users"));
        col.Children.Add(Note("Shop-floor accounts for the View runtime and for Operator writes. Engineer can change settings, Operator can write the addresses a Topic grants. Passwords are never shown."));
        col.Children.Add(_users);
        col.Children.Add(manage);
        col.Children.Add(_usersFile);
        return new ScrollViewer { Content = col };
    }

    string UsersFilePath() => LoginSession.ResolveUsersFile(_doc.Path);

    void RefillUsers()
    {
        string f = UsersFilePath();
        _usersFile.Text = "Users file: " + f;
        try
        {
            if (!UserStore.HasUsers(f)) { _users.ItemsSource = new[] { "(no users yet: choose Manage users to create the first one)" }; return; }
            _users.ItemsSource = UserStore.Load(f).Users.OrderBy(u => u.UserName, StringComparer.OrdinalIgnoreCase)
                .Select(u => u.UserName + "   [" + string.Join(", ", u.Roles) + "]").ToList();
        }
        catch (Exception ex) { _users.ItemsSource = new[] { "Could not read the users file: " + ex.Message }; }
    }

    // ---------------- Topics tab ----------------

    Control BuildTopicsTab()
    {
        var left = new DockPanel { Margin = new Thickness(0, 0, 12, 0) };
        var lb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { _newTopic, _delTopic } };
        DockPanel.SetDock(lb, Dock.Bottom);
        left.Children.Add(lb);
        left.Children.Add(_topicList);

        var openProj = new Button { Content = "Choose Logic project for the address list...", MinWidth = 220 };
        openProj.Click += async (_, _) => await ChooseSourceAsync();

        var addRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _filter, _addItem } };
        var detail = new StackPanel { Spacing = 6 };
        detail.Children.Add(Note(TopicsIntro));
        detail.Children.Add(Ui.LabeledRow("Topic name", _tName, 110));
        detail.Children.Add(Ui.LabeledRow("PLC", _tMachine, 110));
        detail.Children.Add(Ui.LabeledRow("Description", _tDesc, 110));
        detail.Children.Add(Heading("Addresses in this Topic"));
        detail.Children.Add(new ScrollViewer { Content = _itemRows, MinHeight = 120, MaxHeight = 220 });
        detail.Children.Add(Heading("Add an address"));
        detail.Children.Add(addRow);
        detail.Children.Add(_suggest);
        detail.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { openProj } });
        detail.Children.Add(_source);
        detail.Children.Add(_topicStatus);
        detail.Children.Add(Note(WriteHonestNote));
        detail.Children.Add(_noTopicNote);

        var body = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(left, Dock.Left);
        body.Children.Add(left);
        body.Children.Add(new ScrollViewer { Content = detail });

        _topicList.SelectionChanged += (_, _) => ShowTopic();
        _newTopic.Click += (_, _) => NewTopic();
        _delTopic.Click += async (_, _) => await DeleteTopicAsync();
        _addItem.Click += (_, _) => AddTyped();
        _filter.TextChanged += (_, _) => FillSuggestions();
        _filter.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddTyped(); e.Handled = true; } };
        _suggest.DoubleTapped += (_, _) => AddPicked();
        _tName.LostFocus += (_, _) => ApplyTopicFields();
        _tDesc.LostFocus += (_, _) => ApplyTopicFields();
        _tMachine.SelectionChanged += (_, _) => ApplyTopicFields();
        return body;
    }

    static string TopicLabel(TopicConfig t) => t.Machine + " / " + t.Name + "  (" + t.Items.Count + ")";

    void RefillTopics(int select)
    {
        _loading = true;
        _topicList.Items.Clear();
        foreach (var t in _doc.Config.Topics) _topicList.Items.Add(TopicLabel(t));
        _tMachine.ItemsSource = _doc.Config.Machines.Select(m => m.Name).ToList();
        if (_doc.Config.Topics.Count > 0) _topicList.SelectedIndex = Math.Clamp(select, 0, _doc.Config.Topics.Count - 1);
        _loading = false;
        ShowTopic();
        var without = _doc.Config.Machines.Where(m => !TopicPolicy.UsesTopics(_doc.Config, m.Name)).Select(m => m.Name).ToList();
        _noTopicNote.Text = _doc.Config.Machines.Count == 0
            ? "No PLCs yet. Choose PLC List... below (or Logic > Comms > PLC List) to add one, then create a Topic for it."
            : without.Count == 0 ? ""
            : "PLCs with no Topic: " + string.Join(", ", without) + ". Outside clients see the tag list saved for that PLC (as before) until you create a Topic for it.";
    }

    void ShowTopic()
    {
        _loading = true;
        var t = ShownTopic;
        _tName.Text = t?.Name ?? ""; _tDesc.Text = t?.Description ?? "";
        _tMachine.SelectedItem = t is null ? null : _doc.Config.Machines.FirstOrDefault(m => string.Equals(m.Name, t.Machine, StringComparison.OrdinalIgnoreCase))?.Name;
        bool any = t is not null;
        foreach (Control c in new Control[] { _tName, _tMachine, _tDesc, _filter, _addItem, _delTopic, _suggest }) c.IsEnabled = any;
        _newTopic.IsEnabled = _doc.Config.Machines.Count > 0;
        _loading = false;
        FillItems();
        FillSuggestions();
        _topicStatus.Text = any ? "" : (_doc.Config.Machines.Count == 0 ? "" : "Choose New Topic to publish addresses to outside OPC clients.");
    }

    void ApplyTopicFields()
    {
        if (_loading) return;
        var t = ShownTopic;
        if (t is null) return;
        t.Name = _tName.Text?.Trim() ?? "";
        t.Description = string.IsNullOrWhiteSpace(_tDesc.Text) ? null : _tDesc.Text.Trim();
        if (_tMachine.SelectedItem is string mn) t.Machine = mn;
        int i = _topicList.SelectedIndex;
        if (i >= 0 && i < _topicList.Items.Count) _topicList.Items[i] = TopicLabel(t);
        UpdateTitle();
    }

    void NewTopic()
    {
        if (_doc.Config.Machines.Count == 0) { _topicStatus.Text = "Add a PLC first (PLC List...)."; return; }
        string machine = (_tMachine.SelectedItem as string) ?? _doc.Config.Machines[0].Name;
        _doc.AddTopic(machine);
        RefillTopics(_doc.Config.Topics.Count - 1);
        UpdateTitle();
        _tName.Focus();
        _tName.SelectAll();
    }

    async Task DeleteTopicAsync()
    {
        var t = ShownTopic;
        if (t is null) return;
        string? a = await Ui.Ask(this, "Delete Topic", "Delete the Topic " + t.Name + " (" + t.Items.Count + " address(es))?\nOutside clients stop seeing those addresses once you save.", "Delete", "Cancel");
        if (a != "Delete") return;
        int i = _topicList.SelectedIndex;
        _doc.RemoveTopic(t);
        RefillTopics(i);
        UpdateTitle();
    }

    void FillItems()
    {
        _itemRows.Children.Clear();
        var t = ShownTopic;
        if (t is null) return;
        if (t.Items.Count == 0)
        {
            _itemRows.Children.Add(Note("No addresses yet. Type one below, or pick from the list."));
            return;
        }
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("130,180,90,120,*,80") };
        string[] hs = { "Address", "Name outside clients see", "Type", "Outside clients", "", "" };
        for (int c = 0; c < hs.Length; c++) { var h = new TextBlock { Text = hs[c], FontWeight = FontWeight.SemiBold, FontSize = 11, Foreground = StudioUi.MutedBrush }; Grid.SetColumn(h, c); head.Children.Add(h); }
        _itemRows.Children.Add(head);
        foreach (TopicItem item in t.Items.ToList())
        {
            TopicItem it = item;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("130,180,90,120,*,80"), Margin = new Thickness(0, 2) };
            var addr = new TextBlock { Text = it.Address, FontFamily = StudioUi.Mono, VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBox { Text = TopicPolicy.ItemName(it), Width = 170, FontSize = 12 };
            name.LostFocus += (_, _) =>
            {
                string n = (name.Text ?? "").Trim();
                it.Name = n.Length == 0 || n == TopicPolicy.ItemName(new TopicItem { Address = it.Address }) ? null : n;
                UpdateTitle();
            };
            var type = new TextBlock { Text = (TopicPolicy.InferType(it.Address, it.Count) ?? TagDataType.INT16).ToString(), VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.MutedBrush, FontSize = 11 };
            var write = new CheckBox { Content = "Allow write", IsChecked = it.Write };
            var note = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
            void Note2() => note.Text = it.Write ? (TopicPolicy.WriteNote(it.Address, it.Count) is string n ? "Read and write granted, but the Server refuses it today: " + Short(n) : "Read and write granted.") : "Read only";
            Note2();
            write.IsCheckedChanged += (_, _) =>
            {
                if (_loading) return;
                bool want = write.IsChecked == true;
                string? why = _doc.SetWrite(t, it, want);
                if (why is not null)
                {
                    _loading = true; write.IsChecked = false; _loading = false;
                    _topicStatus.Text = "Write cannot be granted on " + it.Address + ": " + why;
                    _topicStatus.Foreground = StudioUi.DangerBrush;
                    return;
                }
                Note2();
                _topicStatus.Text = "";
                UpdateTitle();
            };
            var rm = new Button { Content = "Remove", MinWidth = 70 };
            rm.Click += (_, _) => { _doc.RemoveItem(t, it); FillItems(); RefreshTopicLabel(); UpdateTitle(); };
            foreach (var (c, col) in new (Control, int)[] { (addr, 0), (name, 1), (type, 2), (write, 3), (note, 4), (rm, 5) }) { Grid.SetColumn(c, col); g.Children.Add(c); }
            _itemRows.Children.Add(g);
        }
    }

    static string Short(string s) => s.Length <= 140 ? s : s[..137] + "...";

    void RefreshTopicLabel()
    {
        var t = ShownTopic;
        int i = _topicList.SelectedIndex;
        if (t is not null && i >= 0 && i < _topicList.Items.Count) _topicList.Items[i] = TopicLabel(t);
    }

    void FillSuggestions()
    {
        var found = _files.Count == 0 ? new List<AddressChoice>() : PlcAddressCatalog.Search(_files, _filter.Text, 120);
        _suggest.ItemsSource = found.Select(c => c.Address + "   " + c.DataType + "   " + c.Detail).ToList();
        _source.Text = _files.Count == 0
            ? "No Logic project chosen for the address list. You can still type any address, for example N7:0, B3:0/5, T4:0.PRE, F8:0 or I:0/3."
            : "Address list from " + Path.GetFileName(_sourcePath) + ": " + string.Join(", ", _files.Where(f => PlcAddressCatalog.IsSupported(f.Type)).Select(PlcAddressCatalog.FileName)) + ". I and O addresses are typed (I:0/3, O:0.0/1).";
    }

    void AddTyped()
    {
        var t = ShownTopic;
        if (t is null) return;
        string text = (_filter.Text ?? "").Trim();
        if (text.Length == 0 && _suggest.SelectedItem is not null) { AddPicked(); return; }
        AddAddress(t, text);
    }

    void AddPicked()
    {
        var t = ShownTopic;
        if (t is null || _suggest.SelectedItem is not string row) return;
        AddAddress(t, row.Split(' ', 2)[0]);
    }

    void AddAddress(TopicConfig t, string address)
    {
        string? err = _doc.AddItem(t, address);
        if (err is not null)
        {
            _topicStatus.Text = err;
            _topicStatus.Foreground = StudioUi.DangerBrush;
            return;
        }
        string warn = _files.Count > 0 && !PlcAddressCatalog.InFiles(_files, address)
            ? " Note: " + address.ToUpperInvariant() + " is not in the data files of " + Path.GetFileName(_sourcePath) + "."
            : "";
        _topicStatus.Text = "Added " + address.Trim().ToUpperInvariant() + ". Outside clients read it only." + warn;
        _topicStatus.Foreground = warn.Length > 0 ? StudioUi.AmberTextBrush : StudioUi.OkBrush;
        _filter.Text = "";
        FillItems();
        RefreshTopicLabel();
        UpdateTitle();
        _filter.Focus();
    }

    async Task ChooseSourceAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the Logic project whose data files make the address list",
            AllowMultiple = false,
            SuggestedStartLocation = await ProjectsFolderUi.Start(StorageProvider),
            FileTypeFilter = new[] { new FilePickerFileType("Logic project (.s5l)") { Patterns = new[] { "*.s5l" } } }
        });
        if (files.Count == 0) return;
        LoadSource(files[0].Path.LocalPath);
    }

    /// <summary>Reads the data files of a Logic project (read only) for the address list.</summary>
    public bool LoadSource(string s5lPath)
    {
        try
        {
            var (_, program) = Studio500.Ladder.LogicProject.Open(s5lPath);
            _files = program.Data.Values.Select(d => new DataFileSpec(d.TypeName, d.FileNumber, d.ElementCount)).ToList();
            _sourcePath = s5lPath;
            FillSuggestions();
            return true;
        }
        catch (Exception ex)
        {
            _topicStatus.Text = "Could not read that project: " + ex.Message;
            _topicStatus.Foreground = StudioUi.DangerBrush;
            return false;
        }
    }

    // ---------------- shared ----------------

    void OpenPlcList()
    {
        ApplyServerFields();
        var w = new PlcListWindow(_doc);
        w.Closed += (_, _) => { RefillTopics(_topicList.SelectedIndex); UpdateTitle(); };
        w.Show(this);
    }

    void Reload()
    {
        _loading = true;
        _project.Text = _doc.Config.ProjectName;
        _endpoint.Text = _doc.Config.Server.EndpointUrl;
        _listen.Text = _doc.Config.Server.ListenAddress ?? "";
        _writesOn.IsChecked = _doc.Config.Server.WritesEnabled;
        _loading = false;
        RefillUsers();
        RefillTopics(0);
        UpdateTitle();
    }

    void UpdateTitle()
    {
        Title = WindowTitle + " - " + Studio500.Core.StudioProduct.Name + (_doc.Path is null ? " - unsaved" : " - " + Path.GetFileName(_doc.Path)) + (_doc.IsDirty ? " *" : "");
    }

    async Task<bool> SaveAsync()
    {
        ApplyServerFields();
        ApplyTopicFields();
        if (!_doc.Save(out var errs))
        {
            await Ui.Message(this, "Cannot save yet", string.Join("\n", errs.Take(12)) + (errs.Count > 12 ? "\n... and " + (errs.Count - 12) + " more." : ""));
            return false;
        }
        UpdateTitle();
        RefillUsers();
        if (_statusLine is not null) _statusLine.Text = "Saved " + _doc.Path + ". A running Server picks the change up by itself.";
        return true;
    }

    static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 14, Margin = new Thickness(0, 8, 0, 0) };
    static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = StudioUi.MutedBrush };

    public static string HelpText() =>
        "Studio 500 Admin Settings\n\n" +
        "Server: the project name outside OPC UA clients see, the endpoint, the listen address and the master write switch.\n\n" +
        "Users: the shop-floor accounts. Manage users adds, removes and changes users. Passwords are never shown.\n\n" +
        "Topics: Studio 500 can read every address of a PLC. A Topic is a named list of addresses that outside OPC clients can see. " +
        "Outside clients can only read. Tick Write on one address to let them change that one value. " +
        "The Server still refuses a write unless its write policy allows the address, the master switch is on and the user is an Operator.\n" +
        "To add an address: choose a Topic, type the address (N7:0, B3:0/5, T4:0.PRE, F8:0, I:0/3) and press Enter. " +
        "Choose a Logic project to search the addresses that program really has.\n" +
        "A PLC with no Topic shows its saved tag list to outside clients, as before.\n\n" +
        "The PLC list is in Logic: Comms > PLC List. Save writes one config file shared by both windows.";
}
