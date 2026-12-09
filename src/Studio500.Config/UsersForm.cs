// Copyright (c) Bartlow Enterprises. All rights reserved.
// Users page of Studio 500 OPC Setup: list, add, reset password, change role and remove
// OPC UA users in the server's users file (server.usersFile, resolved next to
// the config). Uses the same UserStore as the server and the CLI, so passwords
// are stored only as salted PBKDF2-SHA256 hashes. Passwords are never shown,
// logged or kept after the dialog that asked for them closes.

using Studio500.Core.Security;
using Studio500.Core;

namespace Studio500.Config;

public sealed class UsersForm : Form
{
    private readonly string _usersFile;
    private readonly Action<string> _log;
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };

    public UsersForm(string usersFile, Action<string> log)
    {
        _usersFile = usersFile;
        _log = log;
        Text = Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppSetup) + " - Users";
        Width = 640;
        Height = 420;
        StartPosition = FormStartPosition.CenterParent;
        _list.Columns.Add("User", 160);
        _list.Columns.Add("Roles", 160);
        _list.Columns.Add("Updated (local)", 180);

        var path = new Label { Dock = DockStyle.Top, Height = 40, Padding = new Padding(6), Text = $"Users file: {usersFile}\r\nOperator may write whitelisted tags. Observer and anonymous are read-only. The server re-reads this file at each login." };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(6) };
        buttons.Controls.AddRange(new Control[]
        {
            Btn("Add user...", AddUser), Btn("Reset password...", ResetPassword), Btn("Change role...", ChangeRole), Btn("Remove user", RemoveUser), Btn("Close", Close),
        });
        Controls.Add(_list);
        Controls.Add(buttons);
        Controls.Add(path);
        RefreshList();
    }

    private Button Btn(string text, Action a)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += (_, _) => { try { a(); } catch (Exception ex) { Error(ex.Message); } };
        return b;
    }

    private void RefreshList()
    {
        _list.Items.Clear();
        try
        {
            foreach (UserEntry u in UserStore.Load(_usersFile).Users.OrderBy(x => x.UserName, StringComparer.OrdinalIgnoreCase))
            {
                var item = new ListViewItem(u.UserName) { Tag = u.UserName };
                item.SubItems.Add(string.Join(", ", u.Roles));
                item.SubItems.Add(u.UpdatedUtc == default ? "" : u.UpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                _list.Items.Add(item);
            }
        }
        catch (Exception ex)
        {
            Error("Could not read the users file: " + ex.Message);
        }
    }

    private string? Selected()
    {
        if (_list.SelectedItems.Count == 1) return (string)_list.SelectedItems[0].Tag!;
        MessageBox.Show(this, "Select a user first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return null;
    }

    private void AddUser()
    {
        using var dlg = new UserDialog("Add user", null, UserStore.OperatorRole, askPassword: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string name = dlg.UserName;
        if (UserStore.Load(_usersFile).Users.Any(u => u.UserName == name))
        {
            dlg.ClearPassword();
            Error($"User {name} already exists. Use Reset password or Change role.");
            return;
        }
        Apply(() => SetPassword(name, [dlg.Role], dlg), $"Added user {name} with role {dlg.Role}.");
    }

    private void ResetPassword()
    {
        if (Selected() is not string name) return;
        UserEntry? u = UserStore.Load(_usersFile).Users.FirstOrDefault(x => x.UserName == name);
        if (u is null) { RefreshList(); return; }
        using var dlg = new UserDialog("Reset password", name, u.Roles.FirstOrDefault() ?? "Observer", askPassword: true, roleFixed: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Apply(() => SetPassword(name, u.Roles, dlg), $"Reset password for {name}.");
    }

    private void ChangeRole()
    {
        if (Selected() is not string name) return;
        UserEntry? u = UserStore.Load(_usersFile).Users.FirstOrDefault(x => x.UserName == name);
        if (u is null) { RefreshList(); return; }
        using var dlg = new UserDialog("Change role", name, u.Roles.FirstOrDefault() ?? "Observer", askPassword: false);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Apply(() => UserStore.SetRoles(_usersFile, name, [dlg.Role]), $"Changed role of {name} to {dlg.Role}.");
    }

    private void RemoveUser()
    {
        if (Selected() is not string name) return;
        if (MessageBox.Show(this, $"Remove user {name}? Their next login fails; open sessions end at disconnect.", Text,
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        Apply(() => UserStore.RemoveUser(_usersFile, name), $"Removed user {name}.");
    }

    private void SetPassword(string name, IEnumerable<string> roles, UserDialog dlg)
    {
        byte[] password = dlg.TakePassword();
        try
        {
            string code = UserStore.SetUser(_usersFile, name, roles, password);
            MessageBox.Show(this, "Recovery code (shown once; store it now):\n" + code, "Recovery code", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(password); }
    }

    private void Apply(Action a, string done)
    {
        try
        {
            a();
            _log($"Users: {done} File {_usersFile}.");
        }
        catch (Exception ex)
        {
            Error(ex.Message);
        }
        RefreshList();
    }

    private void Error(string msg) => MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
}

/// <summary>Name, role, and masked password plus confirm. Validates before closing with OK.</summary>
internal sealed class UserDialog : Form
{
    private readonly TextBox _name = new() { Width = 220 };
    private readonly ComboBox _role = new() { Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _pw = new() { Width = 220, UseSystemPasswordChar = true };
    private readonly TextBox _pw2 = new() { Width = 220, UseSystemPasswordChar = true };
    private readonly bool _askPassword;

    public string UserName => _name.Text.Trim();
    public string Role => (string)_role.SelectedItem!;

    public UserDialog(string title, string? fixedName, string role, bool askPassword, bool roleFixed = false)
    {
        _askPassword = askPassword;
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _role.Items.AddRange(UserStore.KnownRoles);
        _role.SelectedItem = UserStore.KnownRoles.Contains(role) ? role : "Observer";
        _role.Enabled = !roleFixed;
        if (fixedName != null) { _name.Text = fixedName; _name.ReadOnly = true; }

        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(10), Dock = DockStyle.Fill };
        void Row(string label, Control c) { t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) }); t.Controls.Add(c); }
        Row("User name", _name);
        Row("Role", _role);
        if (askPassword)
        {
            Row("Password", _pw);
            Row("Confirm password", _pw2);
            t.Controls.Add(new Label());
            t.Controls.Add(new Label { Text = "At least 8 characters. Stored only as a salted hash.", AutoSize = true });
        }
        var ok = new Button { Text = "OK", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => { if (Check() is string err) MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); else DialogResult = DialogResult.OK; };
        var b = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        b.Controls.AddRange(new Control[] { cancel, ok });
        t.Controls.Add(new Label());
        t.Controls.Add(b);
        Controls.Add(t);
        AcceptButton = ok;
        CancelButton = cancel;
        FormClosed += (_, _) => { if (DialogResult != DialogResult.OK) ClearPassword(); };
    }

    private string? Check()
    {
        if (!UserStore.IsValidUserName(UserName)) return "User name may use letters, digits, '_', '-' and '.' (max 64).";
        if (_role.SelectedItem is null) return "Pick a role.";
        if (!_askPassword) return null;
        if (_pw.TextLength < 8) return "Password must be at least 8 characters.";
        if (_pw.Text != _pw2.Text) return "The two passwords do not match.";
        return null;
    }

    /// <summary>Returns the password as UTF-8 bytes and clears both boxes.</summary>
    public byte[] TakePassword()
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(_pw.Text);
        ClearPassword();
        return bytes;
    }

    public void ClearPassword() { _pw.Clear(); _pw2.Clear(); }
}
