// Copyright (c) Bartlow Enterprises. All rights reserved.
// Append-only log of user-account events (create, migrate, password reset).
// Lives next to the shared users.json as user-audit.log. Never writes a
// password, a recovery code, or a hash.

using System.Globalization;
using System.Text;

namespace Studio500.Core.Logging;

public static class UserAccountLog
{
    public const string FileName = "user-audit.log";

    public static string PathFor(string usersFile)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(usersFile));
        if (string.IsNullOrWhiteSpace(dir)) dir = ".";
        return Path.Combine(dir, FileName);
    }

    /// <summary>Append one event. <paramref name="userName"/> and <paramref name="detail"/> must not contain a password or recovery code.</summary>
    public static void Record(string usersFile, string action, string? userName, string? detail = null)
    {
        if (LooksSecret(userName) || LooksSecret(detail) || LooksSecret(action))
            throw new ArgumentException("User account log must not include a password or recovery code.");
        try
        {
            string path = PathFor(usersFile);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            var line = new StringBuilder();
            line.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            line.Append(" ET ");
            line.Append(action);
            if (!string.IsNullOrWhiteSpace(userName)) line.Append(" user=").Append(userName.Trim());
            if (!string.IsNullOrWhiteSpace(detail)) line.Append(' ').Append(detail.Trim().Replace('\n', ' '));
            line.Append(" file=").Append(Path.GetFullPath(usersFile));
            line.Append('\n');
            File.AppendAllText(path, line.ToString());
        }
        catch
        {
            // Account changes still succeed if the log cannot be written.
        }
    }

    public static bool LooksSecret(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        // Recovery codes look like XXXXX-XXXXX-XXXXX-XXXXX (no I, O, 0, 1).
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"\b[A-HJ-NP-Z2-9]{5}(?:-[A-HJ-NP-Z2-9]{5}){3}\b"))
            return true;
        if (text.Contains("pbkdf2-sha256$", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
