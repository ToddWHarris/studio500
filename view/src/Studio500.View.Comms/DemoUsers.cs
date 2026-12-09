namespace Studio500.View.Comms;

/// <summary>
/// Optional example users the New Project wizard can seed. The default is no users.
/// The only example user is one Engineer named admin (example PIN 0000). No station's users are copied.
/// </summary>
public enum NewProjectUserSeed
{
    /// <summary>One Engineer named admin with example PIN 0000.</summary>
    DefaultAdmin,
    /// <summary>No users (same as 0.3.0). Test Run of an Operator button needs a user added later.</summary>
    None
}

public static class DemoUsers
{
    public const string AdminName = "admin";
    public const string AdminPin = "0000";

    public static List<UserDef> DefaultAdmin() =>
    [
        User(AdminName, 3, AdminPin)
    ];

    public static List<UserDef> ForSeed(NewProjectUserSeed seed) => seed switch
    {
        NewProjectUserSeed.DefaultAdmin => DefaultAdmin(),
        _ => []
    };

    static UserDef User(string name, int level, string pin) => new()
    {
        Name = name,
        Level = level,
        PinSha256 = SlcTagImport.HashPin(pin),
        Example = true
    };
}
