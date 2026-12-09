// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic / Setup login, first-user, recovery, and user-management dialogs.
// Short text, StudioUi theme colors (dark and light). Never logs a password or recovery code.

using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Security;

namespace Studio500.Desktop;

static class UsersWindows
{
    public static async Task ShowLogin(Window owner, LoginSession session)
    {
        var w = BuildLogin(session, owner);
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    internal static Window BuildLogin(LoginSession session, Window? owner = null)
    {
        var user = new TextBox { Width = 240 };
        var pass = new TextBox { Width = 240, PasswordChar = '•' };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap };
        var note = new TextBlock
        {
            Text = UserStore.HasUsers(session.UsersFile)
                ? "Shared users file. There is no default password."
                : "No users yet. Create the first user (Engineer) to continue.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioUi.MutedBrush,
        };
        var pathNote = new TextBlock
        {
            Text = session.UsersFile,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = StudioUi.MutedBrush,
        };

        var ok = new Button { Content = "Log in", MinWidth = 90, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var create = new Button { Content = "Create first user...", MinWidth = 140, IsVisible = !UserStore.HasUsers(session.UsersFile) };
        var forgot = new Button { Content = "Forgot password?", MinWidth = 130, IsVisible = UserStore.HasUsers(session.UsersFile) };

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        bar.Children.Add(ok);
        bar.Children.Add(create);
        bar.Children.Add(forgot);
        bar.Children.Add(cancel);

        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(note);
        body.Children.Add(pathNote);
        body.Children.Add(Ui.LabeledRow("User", user));
        body.Children.Add(Ui.LabeledRow("Password", pass));
        body.Children.Add(err);
        body.Children.Add(bar);

        var w = Themed("Log in", body, 420);
        cancel.Click += (_, _) => w.Close();
        ok.Click += (_, _) =>
        {
            if (!UserStore.HasUsers(session.UsersFile))
            {
                err.Text = "No users yet. Use Create first user.";
                return;
            }
            var bytes = Encoding.UTF8.GetBytes(pass.Text ?? "");
            try
            {
                var error = session.LogIn(user.Text ?? "", bytes);
                if (error is null) w.Close();
                else err.Text = error;
            }
            finally { Clear(bytes); pass.Text = ""; }
        };
        create.Click += async (_, _) =>
        {
            if (await ShowCreateFirst(w, session))
            {
                create.IsVisible = false;
                forgot.IsVisible = true;
                note.Text = "Shared users file. There is no default password.";
                w.Close();
            }
        };
        forgot.Click += async (_, _) =>
        {
            await ShowForgotPassword(w, session);
        };
        return w;
    }

    public static async Task<bool> ShowCreateFirst(Window owner, LoginSession session)
    {
        if (UserStore.HasUsers(session.UsersFile))
        {
            await Message(owner, "Create first user", "A user already exists. An Engineer can add more users from Tools > Manage users.");
            return false;
        }
        var w = BuildCreateFirst(session, owner, out var created);
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
        return created();
    }

    internal static Window BuildCreateFirst(LoginSession session, Window? owner, out Func<bool> createdFlag)
    {
        var name = new TextBox { Width = 240 };
        var p1 = new TextBox { Width = 240, PasswordChar = '•' };
        var p2 = new TextBox { Width = 240, PasswordChar = '•' };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "Create", MinWidth = 90, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        bar.Children.Add(ok); bar.Children.Add(cancel);
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock
        {
            Text = "This first user is an Engineer and can manage users later. Password must be at least " + Studio500.Core.Security.UserStore.MinPasswordLength + " characters.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioUi.MutedBrush,
        });
        body.Children.Add(Ui.LabeledRow("User", name));
        body.Children.Add(Ui.LabeledRow("Password", p1));
        body.Children.Add(Ui.LabeledRow("Repeat", p2));
        body.Children.Add(err);
        body.Children.Add(bar);
        var w = Themed("Create first user", body, 440);
        var created = false;
        createdFlag = () => created;
        cancel.Click += (_, _) => w.Close();
        ok.Click += async (_, _) =>
        {
            err.Text = "";
            var userName = (name.Text ?? "").Trim();
            var a = Encoding.UTF8.GetBytes(p1.Text ?? "");
            var b = Encoding.UTF8.GetBytes(p2.Text ?? "");
            try
            {
                if (!UserStore.IsValidUserName(userName)) { err.Text = "User name may use letters, digits, '_', '-' and '.' (max 64)."; return; }
                if (a.Length < Studio500.Core.Security.UserStore.MinPasswordLength) { err.Text = "Password must be at least " + Studio500.Core.Security.UserStore.MinPasswordLength + " characters."; return; }
                if (!a.AsSpan().SequenceEqual(b)) { err.Text = "Passwords do not match."; return; }
                string code = UserStore.CreateFirstUser(session.UsersFile, userName, a);
                var loginErr = session.LogIn(userName, a);
                created = loginErr is null;
                w.Close();
                await ShowRecoveryCode(owner, "Recovery code for " + userName, code);
            }
            catch (Exception ex) { err.Text = ex.Message; }
            finally { Clear(a); Clear(b); p1.Text = ""; p2.Text = ""; }
        };
        return w;
    }

    public static async Task ShowForgotPassword(Window owner, LoginSession session)
    {
        var name = new TextBox { Width = 240 };
        var codeBox = new TextBox { Width = 240 };
        var p1 = new TextBox { Width = 240, PasswordChar = '•' };
        var p2 = new TextBox { Width = 240, PasswordChar = '•' };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "Set new password", MinWidth = 130, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        bar.Children.Add(ok); bar.Children.Add(cancel);
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock
        {
            Text = "Enter your user name, the recovery code shown when the account was created, and a new password (at least " + Studio500.Core.Security.UserStore.MinPasswordLength + " characters). A new recovery code will be shown once.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioUi.MutedBrush,
        });
        body.Children.Add(Ui.LabeledRow("User", name));
        body.Children.Add(Ui.LabeledRow("Recovery code", codeBox, 120));
        body.Children.Add(Ui.LabeledRow("New password", p1, 120));
        body.Children.Add(Ui.LabeledRow("Repeat", p2, 120));
        body.Children.Add(err);
        body.Children.Add(bar);
        var w = Themed("Forgot password", body, 460);
        cancel.Click += (_, _) => w.Close();
        ok.Click += async (_, _) =>
        {
            err.Text = "";
            var a = Encoding.UTF8.GetBytes(p1.Text ?? "");
            var b = Encoding.UTF8.GetBytes(p2.Text ?? "");
            try
            {
                if (!a.AsSpan().SequenceEqual(b)) { err.Text = "Passwords do not match."; return; }
                var newCode = UserStore.ResetWithRecovery(session.UsersFile, name.Text ?? "", codeBox.Text ?? "", a, out var error);
                if (newCode is null) { err.Text = error ?? "Recovery failed."; return; }
                w.Close();
                await ShowRecoveryCode(owner, "New recovery code", newCode);
            }
            finally { Clear(a); Clear(b); p1.Text = ""; p2.Text = ""; codeBox.Text = ""; }
        };
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    public static async Task ShowRecoveryCode(Window owner, string title, string code)
    {
        var box = new TextBox { Text = code, IsReadOnly = true, FontSize = 18, FontFamily = new FontFamily("Cascadia Mono, DejaVu Sans Mono, Consolas, monospace") };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = "Write this recovery code down. It is shown only once. It is not stored in plain text and will not appear in the log.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioUi.TextBrush,
        });
        body.Children.Add(box);
        var ok = new Button { Content = "I have saved this code", MinWidth = 160, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(ok);
        var w = Themed(title, body, 460);
        ok.Click += (_, _) => w.Close();
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    public static async Task ShowManageUsers(Window owner, LoginSession session)
    {
        if (!UserStore.HasUsers(session.UsersFile))
        {
            await ShowCreateFirst(owner, session);
            return;
        }
        if (!session.CanOnlineEdit)
        {
            await Message(owner, "Manage users", "Sign in as an Engineer to add or manage users. Use Forgot password if you cannot sign in, or the local CLI reset documented in Help.");
            await ShowLogin(owner, session);
            if (!session.CanOnlineEdit) return;
        }

        var list = new ListBox { MinHeight = 180 };
        void Refresh()
        {
            list.ItemsSource = UserStore.Load(session.UsersFile).Users
                .OrderBy(u => u.UserName, StringComparer.OrdinalIgnoreCase)
                .Select(u => u.UserName + "  [" + string.Join(", ", u.Roles) + "]")
                .ToList();
        }
        Refresh();
        string? Selected()
        {
            var s = list.SelectedItem as string;
            if (s is null) return null;
            int i = s.IndexOf("  [", StringComparison.Ordinal);
            return i > 0 ? s[..i] : s;
        }

        var path = new TextBlock { Text = session.UsersFile, TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = StudioUi.MutedBrush };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap };
        var add = new Button { Content = "Add user...", MinWidth = 100 };
        var reset = new Button { Content = "Reset password...", MinWidth = 130 };
        var role = new Button { Content = "Change role...", MinWidth = 120 };
        var remove = new Button { Content = "Remove", MinWidth = 80 };
        var close = new Button { Content = "Close", MinWidth = 80, IsCancel = true };
        var bar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var b in new[] { add, reset, role, remove, close })
        {
            b.Margin = new Thickness(0, 0, 8, 8);
            bar.Children.Add(b);
        }
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock { Text = "Engineers can add and manage users. A new recovery code is shown once when a password is set.", TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush });
        body.Children.Add(path);
        body.Children.Add(list);
        body.Children.Add(err);
        body.Children.Add(bar);
        var w = Themed("Manage users", body, 520);
        close.Click += (_, _) => w.Close();
        add.Click += async (_, _) => { err.Text = ""; await AddUser(w, session); Refresh(); };
        reset.Click += async (_, _) =>
        {
            err.Text = "";
            var n = Selected();
            if (n is null) { err.Text = "Select a user first."; return; }
            await ResetPassword(w, session, n);
            Refresh();
        };
        role.Click += async (_, _) =>
        {
            err.Text = "";
            var n = Selected();
            if (n is null) { err.Text = "Select a user first."; return; }
            await ChangeRole(w, session, n);
            Refresh();
        };
        remove.Click += async (_, _) =>
        {
            err.Text = "";
            var n = Selected();
            if (n is null) { err.Text = "Select a user first."; return; }
            if (await Ui.Ask(w, "Remove user", "Remove user " + n + "? Their next login will fail.", "Remove", "Cancel") != "Remove")
                return;
            UserStore.RemoveUser(session.UsersFile, n);
            if (session.UserName == n) session.LogOut();
            Refresh();
        };
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    static async Task AddUser(Window owner, LoginSession session)
    {
        var name = new TextBox { Width = 240 };
        var role = new ComboBox { Width = 240, ItemsSource = UserStore.KnownRoles.ToList(), SelectedItem = UserStore.OperatorRole };
        var p1 = new TextBox { Width = 240, PasswordChar = '•' };
        var p2 = new TextBox { Width = 240, PasswordChar = '•' };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "Add", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        bar.Children.Add(ok); bar.Children.Add(cancel);
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(Ui.LabeledRow("User", name));
        body.Children.Add(Ui.LabeledRow("Role", role));
        body.Children.Add(Ui.LabeledRow("Password", p1));
        body.Children.Add(Ui.LabeledRow("Repeat", p2));
        body.Children.Add(err);
        body.Children.Add(bar);
        var w = Themed("Add user", body, 440);
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = Add).
        UnsavedGuard.ForForm(w, ok, "the new user");
        cancel.Click += (_, _) => w.Close();
        ok.Click += async (_, _) =>
        {
            var userName = (name.Text ?? "").Trim();
            var chosen = role.SelectedItem as string ?? UserStore.OperatorRole;
            var a = Encoding.UTF8.GetBytes(p1.Text ?? "");
            var b = Encoding.UTF8.GetBytes(p2.Text ?? "");
            try
            {
                if (UserStore.Load(session.UsersFile).Users.Any(u => u.UserName == userName))
                { err.Text = "That user already exists."; return; }
                if (!a.AsSpan().SequenceEqual(b)) { err.Text = "Passwords do not match."; return; }
                string code = UserStore.SetUser(session.UsersFile, userName, [chosen], a, "created-user");
                w.Close();
                await ShowRecoveryCode(owner, "Recovery code for " + userName, code);
            }
            catch (Exception ex) { err.Text = ex.Message; }
            finally { Clear(a); Clear(b); p1.Text = ""; p2.Text = ""; }
        };
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    static async Task ResetPassword(Window owner, LoginSession session, string userName)
    {
        var p1 = new TextBox { Width = 240, PasswordChar = '•' };
        var p2 = new TextBox { Width = 240, PasswordChar = '•' };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "Reset", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        bar.Children.Add(ok); bar.Children.Add(cancel);
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock { Text = "New password for " + userName + " (at least " + Studio500.Core.Security.UserStore.MinPasswordLength + " characters). A new recovery code will be shown once.", TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush });
        body.Children.Add(Ui.LabeledRow("Password", p1));
        body.Children.Add(Ui.LabeledRow("Repeat", p2));
        body.Children.Add(err);
        body.Children.Add(bar);
        var w = Themed("Reset password", body, 440);
        cancel.Click += (_, _) => w.Close();
        ok.Click += async (_, _) =>
        {
            var a = Encoding.UTF8.GetBytes(p1.Text ?? "");
            var b = Encoding.UTF8.GetBytes(p2.Text ?? "");
            try
            {
                if (!a.AsSpan().SequenceEqual(b)) { err.Text = "Passwords do not match."; return; }
                string code = UserStore.ResetPasswordLocal(session.UsersFile, userName, a);
                w.Close();
                await ShowRecoveryCode(owner, "New recovery code for " + userName, code);
            }
            catch (Exception ex) { err.Text = ex.Message; }
            finally { Clear(a); Clear(b); p1.Text = ""; p2.Text = ""; }
        };
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    static async Task ChangeRole(Window owner, LoginSession session, string userName)
    {
        var u = UserStore.Load(session.UsersFile).Users.FirstOrDefault(x => x.UserName == userName);
        if (u is null) return;
        var role = new ComboBox { Width = 240, ItemsSource = UserStore.KnownRoles.ToList(), SelectedItem = u.Roles.FirstOrDefault() ?? UserStore.ObserverRole };
        var ok = new Button { Content = "Save", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        bar.Children.Add(ok); bar.Children.Add(cancel);
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(Ui.LabeledRow("Role", role));
        body.Children.Add(bar);
        var w = Themed("Change role: " + userName, body, 400);
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = Save).
        UnsavedGuard.ForForm(w, ok, "the role of " + userName);
        cancel.Click += (_, _) => w.Close();
        ok.Click += (_, _) =>
        {
            var chosen = role.SelectedItem as string ?? UserStore.ObserverRole;
            UserStore.SetRoles(session.UsersFile, userName, [chosen]);
            w.Close();
        };
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    static Window Themed(string title, Control content, int width)
    {
        var panel = new Border { Padding = new Thickness(16), Background = StudioUi.RegionBrush, Child = content };
        return new Window
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Background = StudioUi.RegionBrush,
            Foreground = StudioUi.TextBrush,
            Content = panel,
        };
    }

    static async Task Message(Window owner, string title, string text)
    {
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, Margin = new Thickness(0, 12, 0, 0) };
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.TextBrush });
        body.Children.Add(ok);
        var w = Themed(title, body, 440);
        ok.Click += (_, _) => w.Close();
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    static void Clear(byte[] bytes)
    {
        if (bytes.Length == 0) return;
        try { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        catch { Array.Clear(bytes); }
    }
}
