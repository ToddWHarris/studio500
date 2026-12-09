using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>
/// 0.4.15 / (about, voice call): the ENTER PIN and CONFIRM popups are real, editable
/// objects in popups/pin.json (560 x 520) and popups/confirm.json (560 x 320) instead of being built in code, so the Designer
/// shows them and the runtime draws them from the file. Modeled on View Designer (standing rule, ET):
/// the keys and buttons are CommonControls Buttons whose Touch Release events run Security commands (VD Help 11.01 "Event
/// commands": Security Logon / Logoff; here PIN Key, PIN Clear and PIN Enter feed the logon), and the changing texts are Text
/// Displays whose text names a popup property in braces, the way a View Designer popup's user-defined property is filled
/// by the Popup Open command (VD Help "Property Definition tab"): {PinMask} (one * per digit, never the digits), {PinMessage}
/// ("Enter PIN" / "PIN not recognized") and, on CONFIRM, {Message} (the caller's confirmText).
/// Unchanged: the PIN is checked against users.json SHA-256 hashes (Runtime.Login), roles and the write guard are the same,
/// and the caller's then-actions run only on Yes. A pin.json / confirm.json with no objects keeps the code-built popup.
/// </summary>
public static class SecurityPopups
{
    public const string PinId = "pin", ConfirmId = "confirm";
    public const int PinW = 560, PinH = 520, ConfirmW = 560, ConfirmH = 320;
    public const string PinMask = "PinMask", PinMessage = "PinMessage", Message = "Message";
    public const int MaxPinDigits = 8;

    /// <summary>The PIN commands (Events tab, Security category) and the CONFIRM Yes command (Navigation category).</summary>
    public const string PinKeyAction = "pinKey", PinClearAction = "pinClear", PinEnterAction = "pinEnter", ConfirmYesAction = "confirmYes";

    public static bool HasObjects(ScreenDef? s) => s is not null && s.Objects.Count > 0;

    /// <summary>Replaces {Name} with the popup property value; unknown names stay as typed.</summary>
    public static string Fill(string text, IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0 || text.IndexOf('{') < 0) return text;
        foreach (var kv in values) text = text.Replace("{" + kv.Key + "}", kv.Value, StringComparison.Ordinal);
        return text;
    }

    public static string Mask(string pin) => pin.Length == 0 ? " " : new string('*', pin.Length);

    static JsonObject Cmd(string action, string? key = null)
    {
        var c = new JsonObject { ["action"] = action };
        if (key is not null) c["key"] = key;
        return c;
    }

    static JsonObject Button(string id, string text, int x, int y, int w, int h, params JsonObject[] commands)
    {
        var o = VdObjects.Create(VdObjects.Find("Button")!, [], x, y);
        o["id"] = id; o["text"] = text; o["w"] = w; o["h"] = h;
        o["fontSize"] = 22; o["cornerRadius"] = 6; o["minRole"] = 0;
        var ev = new VdObjects.VdEvent("Touch Release", null, commands.ToList());
        VdObjects.WriteEvents(o, [ev]);
        return o;
    }

    static JsonObject Text(string id, string text, int x, int y, int w, int h, int fontSize, string color, bool bold, string? fill = null, bool border = false)
    {
        var o = VdObjects.Create(VdObjects.Find("TextDisplay")!, [], x, y);
        o["id"] = id; o["text"] = text; o["w"] = w; o["h"] = h;
        o["fontSize"] = fontSize; o["fontColor"] = color; o["bold"] = bold; o["textAlignment"] = "Center,Middle"; o["minRole"] = 0;
        if (fill is not null) o["fillColor"] = fill;
        if (border) { o["borderStyle"] = "Solid"; o["borderWidth"] = 2; o["borderColor"] = "#738596"; o["cornerRadius"] = 8; }
        return o;
    }

    /// <summary>The standard ENTER PIN objects: PIN field, prompt, 3 x 4 keypad (1..9, CLR, 0, OK) and CANCEL. 560 x 520.</summary>
    /// <summary>The dark panel behind the standard objects (the code-built LOG ON / ARE YOU SURE? panel colour).</summary>
    public const string PanelColor = "#282F47";

    public static JsonArray PinObjects()
    {
        var a = new JsonArray
        {
            Text("PinField", "{" + PinMask + "}", 80, 20, 400, 56, 30, "#ffffff", true, "#1e2e3e", border: true),
            Text("PinPrompt", "{" + PinMessage + "}", 80, 82, 400, 26, 15, "#c9d1d9", false),
        };
        string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "CLR", "0", "OK"];
        for (int i = 0; i < keys.Length; i++)
        {
            int col = i % 3, row = i / 3;
            int x = 61 + col * 148, y = 118 + row * 70;
            var k = keys[i];
            JsonObject cmd = k switch { "CLR" => Cmd(PinClearAction), "OK" => Cmd(PinEnterAction), _ => Cmd(PinKeyAction, k) };
            a.Add(Button(k switch { "CLR" => "PinClear", "OK" => "PinOk", _ => "PinKey_" + k }, k, x, y, 140, 62, cmd));
        }
        a.Add(Button("PinCancel", "CANCEL", 200, 410, 160, 52, Cmd("closePopup")));
        return a;
    }

    /// <summary>The standard CONFIRM objects: the message (the caller's confirmText) and CANCEL / YES. 560 x 320.</summary>
    public static JsonArray ConfirmObjects() =>
    [
        Text("ConfirmMessage", "{" + Message + "}", 28, 24, 504, 130, 20, "#ffffff", false),
        Button("ConfirmNo", "CANCEL", 196, 200, 160, 64, Cmd("closePopup")),
        Button("ConfirmYes", "YES", 372, 200, 160, 64, Cmd(ConfirmYesAction)),
    ];

    /// <summary>Fills an empty pin / confirm popup with the standard objects (Designer, when a project opens). Returns true
    /// when it changed the popup.</summary>
    public static bool FillDefaults(ScreenDef s)
    {
        if (s.Objects.Count > 0) return false;
        if (s.Id is PinId or ConfirmId && string.IsNullOrWhiteSpace(s.BackgroundColor)) s.BackgroundColor = PanelColor;
        if (s.Id == PinId) { foreach (var o in PinObjects()) s.Objects.Add((JsonObject)o!.DeepClone()); return true; }
        if (s.Id == ConfirmId) { foreach (var o in ConfirmObjects()) s.Objects.Add((JsonObject)o!.DeepClone()); return true; }
        return false;
    }

    /// <summary>Validate: a pin popup with objects must still be usable (an OK / PIN Enter and a way out), and the PIN
    /// commands only belong on the pin popup, Confirm Yes only on the confirm popup.</summary>
    public static IEnumerable<string> Problems(ScreenDef s)
    {
        var acts = s.Objects.SelectMany(o => VdObjects.ReadEvents(o).SelectMany(e => e.Commands)).Select(c => (string?)c["action"] ?? "").ToList();
        if (s.Id == PinId && s.Objects.Count > 0)
        {
            if (!acts.Contains(PinEnterAction)) yield return "popup pin: no button runs PIN Enter, so nobody can log on from it";
            if (!acts.Contains(PinKeyAction)) yield return "popup pin: no PIN Key buttons";
        }
        if (s.Id == ConfirmId && s.Objects.Count > 0 && !acts.Contains(ConfirmYesAction))
            yield return "popup confirm: no button runs Confirm Yes, so the caller's actions can never run";
        if (s.Id != PinId && acts.Any(a => a is PinKeyAction or PinClearAction or PinEnterAction))
            yield return $"{(s.Kind == "popup" ? "popup" : "screen")} {s.Id}: PIN commands work only on the pin popup";
        if (s.Id != ConfirmId && acts.Contains(ConfirmYesAction))
            yield return $"{(s.Kind == "popup" ? "popup" : "screen")} {s.Id}: Confirm Yes works only on the confirm popup";
        foreach (var o in s.Objects)
            foreach (var c in VdObjects.ReadEvents(o).SelectMany(e => e.Commands))
                if ((string?)c["action"] == PinKeyAction && !((string?)c["key"] is { Length: 1 } k && char.IsDigit(k[0])))
                    yield return $"popup {s.Id}: object {(string?)o["id"]}: PIN Key needs a digit 0 to 9";
    }
}
