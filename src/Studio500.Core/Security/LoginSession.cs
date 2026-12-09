// Copyright (c) Bartlow Enterprises. All rights reserved.
// In-memory login for the editor and tools. Passwords are checked against the
// shared Studio 500 users file (salted PBKDF2-SHA256 hashes). This type never
// stores or logs a password. There is no default password.
namespace Studio500.Core.Security;

public sealed class LoginSession
{
    public string UsersFile { get; }
    public string? UserName { get; private set; }
    public IReadOnlyList<string> Roles { get; private set; } = Array.Empty<string>();
    public bool IsLoggedIn => UserName is not null;
    /// <summary>Logic 1.7.8: the engineering tools have no login. A workstation session is the OS user with
    /// the Engineer and Operator roles, set at start, never prompted. Logins stay at the HMI runtime (shop floor).</summary>
    public bool IsWorkstation { get; private set; }
    public bool CanChange => UserStore.CanChange(Roles);
    public bool CanOnlineEdit => UserStore.CanOnlineEdit(Roles);
    public string LevelText =>
        IsWorkstation ? UserName ?? ""
        : !IsLoggedIn ? "Not logged in (monitor only)"
        : CanOnlineEdit ? UserName + " (Engineer)"
        : CanChange ? UserName + " (Operator)"
        : UserName + " (monitor only)";

    public LoginSession(string usersFile) => UsersFile = usersFile;

    /// <summary>Engineering workstation session (no prompt): user = the OS account (Environment.UserName), roles Engineer
    /// and Operator. The PLC write switch, the writable set and the write log still apply to every write.</summary>
    public static LoginSession Workstation(string usersFile, string? osUser = null) => new(usersFile)
    {
        UserName = string.IsNullOrWhiteSpace(osUser) ? WorkstationUser() : osUser.Trim(),
        Roles = [UserStore.EngineerRole, UserStore.OperatorRole],
        IsWorkstation = true,
    };

    public static string WorkstationUser()
    {
        try { var u = Environment.UserName; return string.IsNullOrWhiteSpace(u) ? "workstation" : u; }
        catch { return "workstation"; }
    }

    /// <summary>Shared users store (UsersLocation). Env STUDIO500_USERS_FILE or STUDIO500_USERS_FILE, or --users-file, overrides the default.</summary>
    public static string ResolveUsersFile(string? configPath = null, string? usersFileOverride = null)
        => UsersLocation.Resolve(usersFileOverride, configPath);

    /// <summary>Returns null on success, or a reason that does not reveal whether the user name exists.</summary>
    public string? LogIn(string userName, ReadOnlySpan<byte> password)
    {
        if (string.IsNullOrWhiteSpace(userName)) return "Enter a user name.";
        if (!UserStore.HasUsers(UsersFile))
            return "No users yet. Use Create first user.";
        var roles = UserStore.Authenticate(UsersFile, userName.Trim(), password);
        if (roles is null) return "Login failed.";
        UserName = userName.Trim();
        Roles = roles.ToArray();
        return null;
    }

    public void LogOut()
    {
        UserName = null;
        Roles = Array.Empty<string>();
    }
}
