// Copyright (c) Bartlow Enterprises. All rights reserved.
// Shared Studio 500 user file (Logic, Setup, Server). Passwords and recovery
// codes are stored only as salted PBKDF2-SHA256 hashes (600,000 iterations,
// 16-byte salt, 32-byte hash); never in plain text.
// Path: UsersLocation (not under bin). CLI: Studio500.Server --set-user / --reset-password
// / --list-users, with optional --users-file. The server re-reads the file on every login.

using Studio500.Core.Logging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Studio500.Core.Security;

public sealed class UserFile
{
    public string? Notes { get; set; }
    public List<UserEntry> Users { get; set; } = new();
}

public sealed class UserEntry
{
    public string UserName { get; set; } = "";
    /// <summary>Role names. Operator or Engineer may change whitelisted data (still gated). Engineer is required for online edits. Not logged in, Observer, or any other role is monitor only.</summary>
    public List<string> Roles { get; set; } = new();
    /// <summary>pbkdf2-sha256$iterations$saltBase64$hashBase64</summary>
    public string PasswordHash { get; set; } = "";
    /// <summary>Hash of the one-time recovery code, same scheme as PasswordHash. Null or empty when none has been issued.</summary>
    public string? RecoveryHash { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

public static class UserStore
{
    /// <summary>Minimum password length .</summary>
    public const int MinPasswordLength = 8;

    public const string OperatorRole = "Operator";
    public const string EngineerRole = "Engineer";
    public const string ObserverRole = "Observer";
    public static readonly string[] KnownRoles = [OperatorRole, EngineerRole, ObserverRole];

    /// <summary>Operator or Engineer may change data (still subject to the write whitelist, the Engineer login and a confirm). Not logged in is monitor only.</summary>
    public static bool CanChange(IEnumerable<string>? roles) =>
        HasRole(roles, OperatorRole) || HasRole(roles, EngineerRole);

    /// <summary>Engineer is required for online rung edits. Operator is not enough.</summary>
    public static bool CanOnlineEdit(IEnumerable<string>? roles) => HasRole(roles, EngineerRole);

    public static bool HasRole(IEnumerable<string>? roles, string role) =>
        roles is not null && roles.Contains(role, StringComparer.Ordinal);
    private const int Iterations = 600_000;
    private const string Scheme = "pbkdf2-sha256";

    public static UserFile Load(string path)
    {
        if (!File.Exists(path))
        {
            return new UserFile();
        }
        return JsonSerializer.Deserialize<UserFile>(File.ReadAllText(path), Config.ConfigStore.JsonOptions) ?? new UserFile();
    }

    /// <summary>Writes to a temp file and then replaces the target.</summary>
    public static void Save(UserFile file, string path)
    {
        file.Notes ??= "Studio 500 users (shared store). Passwords and recovery codes are salted PBKDF2-SHA256 hashes. Edit with Logic, Setup > Users, or Studio500.Server --set-user / --reset-password / --list-users.";
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string tmp = full + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(file, Config.ConfigStore.JsonOptions));
        File.Move(tmp, full, overwrite: true);
    }

    public static bool IsValidUserName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    public static string HashPassword(ReadOnlySpan<byte> password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"{Scheme}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string stored, ReadOnlySpan<byte> password)
    {
        string[] parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out int iterations) || iterations < 10_000)
        {
            return false;
        }
        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Returns the user's roles when the password matches, otherwise null.</summary>
    public static IReadOnlyList<string>? Authenticate(string path, string userName, ReadOnlySpan<byte> password)
    {
        UserEntry? u = Load(path).Users.FirstOrDefault(x => string.Equals(x.UserName, userName, StringComparison.Ordinal));
        if (u is null)
        {
            // Same work as a real check, so timing does not reveal which names exist.
            VerifyPassword($"{Scheme}${Iterations}$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", password);
            return null;
        }
        return VerifyPassword(u.PasswordHash, password) ? u.Roles : null;
    }

    public static bool HasUsers(string path) => Load(path).Users.Count > 0;

    /// <summary>Create or replace a user. Returns a new recovery code that is shown only once. Logs the action, never the password or code.</summary>
    public static string SetUser(string path, string userName, IEnumerable<string> roles, ReadOnlySpan<byte> password, string action = "set-user")
    {
        if (!IsValidUserName(userName)) throw new ArgumentException("User name may use letters, digits, '_', '-' and '.' (max 64).");
        if (password.Length < MinPasswordLength) throw new ArgumentException($"Password must be at least {MinPasswordLength} characters.");
        UserFile f = Load(path);
        UserEntry? u = f.Users.FirstOrDefault(x => x.UserName == userName);
        bool created = u is null;
        if (u is null)
        {
            u = new UserEntry { UserName = userName };
            f.Users.Add(u);
        }
        u.Roles = roles.Distinct(StringComparer.Ordinal).ToList();
        u.PasswordHash = HashPassword(password);
        string code = NewRecoveryCode();
        u.RecoveryHash = HashPassword(Encoding.UTF8.GetBytes(NormalizeRecovery(code)));
        u.UpdatedUtc = DateTime.UtcNow;
        Save(f, path);
        string act = string.IsNullOrWhiteSpace(action) ? (created ? "created-user" : "set-user") : action;
        UserAccountLog.Record(path, act, userName, "roles=" + string.Join(",", u.Roles) + (created ? " created" : " password-changed"));
        return code;
    }

    /// <summary>First user in an empty store is Engineer. Throws if any user already exists.</summary>
    public static string CreateFirstUser(string path, string userName, ReadOnlySpan<byte> password)
    {
        if (HasUsers(path))
            throw new InvalidOperationException("A user already exists. An Engineer can add more users in Setup or Tools > Manage users.");
        return SetUser(path, userName, [EngineerRole], password, "created-first-user");
    }

    /// <summary>Reset a password with the one-time recovery code. Returns a new recovery code, or null and sets error.</summary>
    public static string? ResetWithRecovery(string path, string userName, string recoveryCode, ReadOnlySpan<byte> newPassword, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(userName)) { error = "Enter a user name."; return null; }
        if (newPassword.Length < MinPasswordLength) { error = $"Password must be at least {MinPasswordLength} characters."; return null; }
        string norm = NormalizeRecovery(recoveryCode);
        if (norm.Length == 0) { error = "Enter the recovery code."; return null; }
        UserFile f = Load(path);
        UserEntry? u = f.Users.FirstOrDefault(x => string.Equals(x.UserName, userName.Trim(), StringComparison.Ordinal));
        var codeBytes = Encoding.UTF8.GetBytes(norm);
        try
        {
            if (u is null || string.IsNullOrWhiteSpace(u.RecoveryHash))
            {
                VerifyPassword($"{Scheme}${Iterations}$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", codeBytes);
                error = "Recovery failed.";
                return null;
            }
            if (!VerifyPassword(u.RecoveryHash, codeBytes))
            {
                error = "Recovery failed.";
                return null;
            }
        }
        finally { CryptographicOperations.ZeroMemory(codeBytes); }
        return SetUser(path, u.UserName, u.Roles, newPassword, "reset-password-recovery");
    }

    /// <summary>Reset a password with shell access on this machine (no recovery code). Keeps roles. Returns a new recovery code.</summary>
    public static string ResetPasswordLocal(string path, string userName, ReadOnlySpan<byte> newPassword)
    {
        if (!IsValidUserName(userName)) throw new ArgumentException("User name may use letters, digits, '_', '-' and '.' (max 64).");
        UserFile f = Load(path);
        UserEntry? u = f.Users.FirstOrDefault(x => string.Equals(x.UserName, userName, StringComparison.Ordinal));
        if (u is null) throw new InvalidOperationException("No user " + userName + " in " + path + ".");
        return SetUser(path, u.UserName, u.Roles, newPassword, "reset-password-cli");
    }

    const string RecoveryAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>One-time recovery code: 20 characters in four groups of five, alphabet without I, O, 0 or 1.</summary>
    public static string NewRecoveryCode()
    {
        var chars = new char[23];
        var raw = new byte[20];
        RandomNumberGenerator.Fill(raw);
        int c = 0;
        for (int i = 0; i < 20; i++)
        {
            if (i > 0 && i % 5 == 0) chars[c++] = '-';
            chars[c++] = RecoveryAlphabet[raw[i] % RecoveryAlphabet.Length];
        }
        return new string(chars);
    }

    public static string NormalizeRecovery(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        var sb = new StringBuilder(code.Length);
        foreach (char ch in code.Trim().ToUpperInvariant())
        {
            if (ch is '-' or ' ' or '	') continue;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    public static bool IsRecoveryCodeFormat(string? code)
    {
        var n = NormalizeRecovery(code);
        return n.Length == 20 && n.All(ch => RecoveryAlphabet.Contains(ch));
    }

    /// <summary>Changes a user's roles and keeps the password hash. False when the user does not exist.</summary>
    public static bool SetRoles(string path, string userName, IEnumerable<string> roles)
    {
        UserFile f = Load(path);
        UserEntry? u = f.Users.FirstOrDefault(x => x.UserName == userName);
        if (u is null) return false;
        u.Roles = roles.Distinct(StringComparer.Ordinal).ToList();
        u.UpdatedUtc = DateTime.UtcNow;
        Save(f, path);
        UserAccountLog.Record(path, "changed-roles", userName, "roles=" + string.Join(",", u.Roles));
        return true;
    }

    public static bool RemoveUser(string path, string userName)
    {
        UserFile f = Load(path);
        int n = f.Users.RemoveAll(x => x.UserName == userName);
        if (n > 0)
        {
            Save(f, path);
            UserAccountLog.Record(path, "removed-user", userName, null);
        }
        return n > 0;
    }

    /// <summary>Shown when there is no terminal and nothing on standard input to read a password from.</summary>
    public const string NoPasswordInputMessage =
        "No terminal for the password prompt and nothing on standard input. Run this from a terminal, "
        + "or pipe the password on standard input (one line per prompt), or use --password-env NAME.";

    /// <summary>
    /// Reads a password from the console without echo. When standard input is redirected (no terminal), reads one line
    /// from it instead, because Console.ReadKey throws InvalidOperationException there (seen on Mint 11/24 with
    /// stdin from /dev/null). At end of input it throws PasswordInputException with NoPasswordInputMessage.
    /// </summary>
    public static byte[] ReadPasswordFromConsole(string prompt) => ReadPassword(prompt, Console.IsInputRedirected, Console.In);

    /// <summary>Testable core of ReadPasswordFromConsole: redirected = read a line from input.</summary>
    public static byte[] ReadPassword(string prompt, bool redirected, TextReader input)
    {
        if (redirected)
        {
            Console.Write(prompt);
            string? line = input.ReadLine();
            Console.WriteLine();
            if (line is null) throw new PasswordInputException(NoPasswordInputMessage);
            return Encoding.UTF8.GetBytes(line.TrimEnd('\r'));
        }
        Console.Write(prompt);
        var sb = new StringBuilder();
        while (true)
        {
            ConsoleKeyInfo k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
            if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
        }
        Console.WriteLine();
        byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
        sb.Clear();
        return bytes;
    }
}

/// <summary>No terminal and no standard input for a password prompt. The message says what to do instead.</summary>
public sealed class PasswordInputException : Exception
{
    public PasswordInputException(string message) : base(message) { }
}
