using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>bindings: Phase 1 (expressions, binding kinds, storage, resolve, read, write checks, Convert to tag round trip,
/// validation). No PLC: PLC values come from a dictionary. Usage: Studio500.View.Tests bindings [projectFolder]</summary>
static class BindingTests
{
    sealed class Src(Dictionary<string, object?> v) : IRefSource
    {
        public bool TryGet(RefToken r, out object? value) { value = v.GetValueOrDefault(r.Text); return value is not null; }
    }

    sealed class FakeSys : ISystemTagSource
    {
        public Dictionary<string, object?> V = new(StringComparer.Ordinal) { ["Display.CurrentScreenName"] = "Overview", ["DateTime.CurrentValue"] = "2026-11-25 16:00:00" };
        public bool Has(string path) => V.ContainsKey(path);
        public bool TryGet(string path, out object? value) => V.TryGetValue(path, out value);
        public string? Write(string path, object? value, int role) { V[path] = value; return null; }
        public bool IsWritable(string path) => path == "Display.CurrentScreenName";
    }

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        Exprs(Check);
        Kinds(Check);
        Storage(Check);
        Context(Check, projectFolder);
        Refactor(Check, projectFolder);
    }

    static object? Ev(string text, Dictionary<string, object?>? v = null) => Expr.TryEvaluate(Expr.Parse(text), new Src(v ?? []));
    static bool SyntaxErr(string text) => !Expr.TryParse(text, out _, out _);

    static void Exprs(Action<bool, string> Check)
    {
        bool N(string t, double want) { var r = Ev(t); var ok = r is not null && Math.Abs(Expr.Num(r) - want) < 1e-9; Check(ok, $"expr {t} = {want} (got {(r is null ? "no data" : Expr.Text(r))})"); return ok; }
        N("1 + 2 * 3", 7); N("(1 + 2) * 3", 9); N("10 % 3", 1); N("-2 + 5", 3); N("7 / 2", 3.5); N("2 - -3", 5);
        N("1.5e2", 150); N(".5 + .5", 1);
        N("5 & 3", 1); N("5 | 3", 7); N("5 ^ 3", 6); N("1 << 3", 8); N("256 >> 4", 16); N("~0", -1);
        N("1 + 2 == 3", 1); N("2 < 1", 0); N("3 >= 3", 1); N("1 != 1", 0);
        N("1 == 1 && 0 || 0", 0); N("0 || 1 && 1", 1); N("!0", 1); N("!5", 0);
        N("iif(1, 10, 20)", 10); N("IIF(0, 10, 20)", 20); N("Iif(2 > 1, 3, 4)", 3);
        N("0 ? 1 : 2", 2); N("0 ? 1 : 1 ? 2 : 3", 2); N("1 ? 0 ? 5 : 6 : 7", 6);
        N("ABS(-3)", 3); N("abs(-3.5)", 3.5); N("SQRT(16)", 4); N("POW(2, 10)", 1024); N("pow(3,2)", 9);
        N("TRUNC(2.7)", 2); N("trunc(-2.7)", -2); N("LOG10(1000)", 3); N("Log(1)", 0); N("COS(0)", 1); N("SIN(0)", 0); N("TAN(0)", 0);
        N("ACOS(1)", 0); N("ARCSIN(0)", 0); N("arctan(0)", 0);
        Check(Ev("TOUPPER(\"ab\")") as string == "AB", "expr TOUPPER(\"ab\") = AB");
        Check(Ev("tolower(\"AB\")") as string == "ab", "expr tolower(\"AB\") = ab");
        Check(Ev("\"a\" + 1") as string == "a1", "expr \"a\" + 1 = \"a1\" (+ concatenates with a string)");
        Check(Ev("1 + \"a\"") as string == "1a", "expr 1 + \"a\" = \"1a\"");
        Check(Ev("\"A\" == \"a\"") is { } r1 && !Expr.Truth(r1), "expr string compare is case-sensitive (\"A\" == \"a\" false)");
        Check(Ev("\"abc\" == \"abc\"") is { } r2 && Expr.Truth(r2), "expr \"abc\" == \"abc\" true");
        Check(Ev("1 / 0") is null, "expr 1 / 0 is no data (VD: divide by zero is a runtime error)");
        Check(Ev("5 % 0") is null, "expr 5 % 0 is no data");
        // Not VD: these must be syntax errors so a project never depends on something VD would refuse.
        foreach (var bad in new[] { "MIN(1, 2)", "MAX(1, 2)", "ROUND(1.5)", "UPPER(\"a\")", "LOWER(\"a\")", "1 AND 0", "NOT 1", "1 OR 0",
                     "01", "\"unclosed", "(1 + 2", "1 +", "iif(1, 2)", "POW(2)", "Pow(2, 3)", "1 ? 2", "::", "::Tags.", "::PLC.Z9:0", "::Tags.X.@Colour", "#" })
            Check(SyntaxErr(bad), $"expr syntax error: {bad}");
        // References
        var v = new Dictionary<string, object?> { ["::PLC.N7:0"] = (short)12, ["::Tags.Speed"] = 2.5, ["::PLC.B3:0/2"] = true, ["Lamp1.Visible"] = true };
        Check(Ev("::PLC.N7:0", v) is short s12 && s12 == 12, "a lone reference returns its raw value (short 12)");
        Check(Ev("::PLC.N7:0 * 2", v) is { } m && Expr.Num(m) == 24, "::PLC.N7:0 * 2 = 24");
        Check(Ev("::PLC.N7:0 + ::Tags.Speed", v) is { } m2 && Expr.Num(m2) == 14.5, "PLC + tag = 14.5");
        Check(Ev("::PLC.B3:0/2 && Lamp1.Visible", v) is { } m3 && Expr.Truth(m3), "bool PLC bit && element property");
        Check(Ev("::PLC.N7:1 + 1", v) is null, "missing reference makes the whole expression no data");
        Check(Ev("::PLC.N7:0 / 4", v) is { } m4 && Expr.Num(m4) == 3, "division after a PLC word needs a space: ::PLC.N7:0 / 4 = 3");
        Check(Expr.Refs(Expr.Parse("::PLC.N7:0 + ::Tags.Speed * Lamp1.Visible")).Count() == 3, "Refs finds 3 references");
        var rr = Expr.Refs(Expr.Parse("::PLC.b3:0/2")).Single();
        Check(rr.Kind == RefKind.Plc && rr.Path == "B3:0/2", "PLC address is canonicalized (b3:0/2 -> B3:0/2)");
        var sy = Expr.Refs(Expr.Parse("::Local:HMIDevice.DateTime.CurrentValue")).Single();
        Check(sy.Kind == RefKind.Sys && sy.Path == "DateTime.CurrentValue", "system tag ::Local:HMIDevice.DateTime.CurrentValue");
        var ex = Expr.Refs(Expr.Parse("::Tags.Speed.@Description")).Single();
        Check(ex.Kind == RefKind.Tag && ex.Path == "Speed" && ex.Extended == "Description", "extended property ::Tags.Speed.@Description");
        var pr = Expr.Refs(Expr.Parse("Lamp1.Visible")).Single();
        Check(pr.Kind == RefKind.Prop && pr.Element == "Lamp1" && pr.Property == "Visible", "element property Lamp1.Visible");
        Check(Expr.Text(3.0) == "3" && Expr.Text(2.5) == "2.5" && Expr.Text(true) == "1", "Expr.Text: 3, 2.5, true -> 1");
        Check(Expr.Truth(0.0) == false && Expr.Truth((short)2) && Expr.Truth(true) && !Expr.Truth(false), "Expr.Truth: 0 false, nonzero true");
        Check(Expr.TryParse("1 +", out _, out var err) == false && !string.IsNullOrEmpty(err), $"TryParse gives a message: {err}");
    }

    static void Kinds(Action<bool, string> Check)
    {
        var cases = new (string Text, BindingKind Kind)[]
        {
            ("", BindingKind.None), ("B3:0/2", BindingKind.Plc), ("::PLC.B3:0/2", BindingKind.Plc), ("::Tags.Speed", BindingKind.Tag),
            ("::Local:HMIDevice.Display.CurrentScreenName", BindingKind.Sys), ("Lamp1.Visible", BindingKind.Prop),
            ("::PLC.N7:0 > 5", BindingKind.Expression), ("1 + 1", BindingKind.Expression), ("1 +", BindingKind.Invalid),
            ("::Tags.Speed.@Units", BindingKind.Tag), ("N7:0", BindingKind.Plc), ("F8:3", BindingKind.Plc), ("T4:1.ACC", BindingKind.Plc),
        };
        foreach (var (t, k) in cases)
        {
            var b = Binding.Analyze(t);
            Check(b.Kind == k, $"Analyze \"{t}\" = {k} (got {b.Kind}{(b.Error is null ? "" : ", " + b.Error)})");
        }
        Check(Binding.Analyze("B3:0/2").Bare && !Binding.Analyze("::PLC.B3:0/2").Bare, "bare address is marked Bare (0.3.x form)");
        Check(Binding.Analyze("::Other.B3:0/2").Kind == BindingKind.Plc, "any reference name parses as a PLC reference (resolve decides)");
        Check(Binding.Normalize("b3:0/2") == "::PLC.B3:0/2", "Normalize bare b3:0/2 -> ::PLC.B3:0/2");
        Check(Binding.Normalize("  ::Tags.Speed ") == "::Tags.Speed", "Normalize trims");
        Check(Binding.Normalize("N7:0 > 5") == "N7:0 > 5" || Binding.Normalize("N7:0 > 5").Contains("N7:0"), "Normalize leaves non-address text alone");
        Check(Binding.Chip(BindingKind.Plc) == "PLC" && Binding.Chip(BindingKind.Tag) == "TAG" && Binding.Chip(BindingKind.Sys) == "SYS" && Binding.Chip(BindingKind.Expression) == "fx",
            "chips PLC / TAG / SYS / fx");
        Check(Binding.LooksLikeAddress("B3:0/2") && Binding.LooksLikeAddress("I:0.0/1") && Binding.LooksLikeAddress("T4:1.ACC") && !Binding.LooksLikeAddress("::PLC.B3:0/2") && !Binding.LooksLikeAddress("1 + 1"),
            "LooksLikeAddress");
        var refs = Binding.FindRefs("::PLC.N7:0 + \"::Tags.Fake\" + ::Tags.Speed");
        Check(refs.Count == 2 && refs[1].Ref.Path == "Speed", "FindRefs skips references inside string literals");
        var rep = Binding.ReplaceRefs("::PLC.N7:0 * 2 + ::PLC.N7:0", r => r.Path == "N7:0" ? "::Tags.Count" : null);
        Check(rep == "::Tags.Count * 2 + ::Tags.Count", "ReplaceRefs replaces every occurrence and keeps the rest: " + rep);
    }

    static void Storage(Action<bool, string> Check)
    {
        foreach (var t in new[] { "text", "panel", "indicator", "numeric", "state", "button", "image" })
        {
            var props = BindableProperties.For(t);
            Check(props.Any(p => p.Name == "Visible") && props.Any(p => p.Name == "X") && props.Any(p => p.Name == "Opacity"), $"{t}: Visible, X, Opacity are bindable");
            Check(!props.Any(p => BindableProperties.NotBindable.Contains(p.Name)), $"{t}: Border and TextAlignment are not bindable (VD)");
        }
        Check(BindableProperties.Find("text", "Text") is not null, "text box Text is bindable");
        Check(BindableProperties.Find("button", "Enabled")?.LegacyKey == "enableTag", "button Enabled is stored in 0.3.x enableTag");
        Check(BindableProperties.Find("panel", "Enabled")?.LegacyKey is null, "panel Enabled is stored under bindings");
        var o = new JsonObject { ["id"] = "n1", ["type"] = "numeric", ["tag"] = "N7:0" };
        var before = o.ToJsonString();
        var value = BindableProperties.Find("numeric", "Value")!;
        Check(ObjectBindings.Get(o, value) == "N7:0", "Value binding reads the 0.3.x tag key");
        ObjectBindings.Set(o, value, "::Tags.Count");
        Check((string?)o["tag"] == "::Tags.Count" && o["bindings"] is null, "a 0.3.x property keeps its key when bound to a tag");
        ObjectBindings.Set(o, value, "N7:0");
        Check(o.ToJsonString() == before, "setting the bare address back restores the identical object");
        var vis = BindableProperties.Find("numeric", "X")!;
        ObjectBindings.Set(o, vis, "::PLC.N7:3 * 10");
        Check((string?)o["bindings"]?["X"] == "::PLC.N7:3 * 10", "new properties are stored under bindings: {X: ...}");
        Check(ObjectBindings.List(o).Count == 2, "List shows Value and X");
        ObjectBindings.Set(o, vis, null);
        Check(o.ToJsonString() == before, "removing the last binding removes the bindings object");
        var b = new JsonObject
        {
            ["id"] = "b1", ["type"] = "button", ["enableTag"] = "B3:0/1", ["indicatorTag"] = "B3:0/2", ["textFromTag"] = "B3:0/2",
            ["enableWhen"] = new JsonArray(new JsonArray("B3:0/3", "B3:0/4")),
            ["events"] = new JsonObject { ["press"] = new JsonArray(new JsonObject { ["do"] = "set", ["tag"] = "B3:70/0", ["then"] = new JsonArray(new JsonObject { ["do"] = "set", ["tag"] = "B3:70/1" }) }) },
            ["bindings"] = new JsonObject { ["FillColor"] = "iif(::PLC.B3:0/2, \"#00FF00\", \"#404040\")" },
        };
        var slots = ObjectBindings.Slots(b);
        var where = slots.Select(s => s.Where).ToList();
        Check(where.Contains("enableTag") && where.Contains("indicatorTag") && where.Contains("textFromTag") && where.Contains("bindings.FillColor"), "Slots: legacy keys and bindings.*");
        Check(where.Count(w => w.StartsWith("enableWhen")) == 2, "Slots: enableWhen entries");
        Check(slots.Count(s => s.Write) == 2, "Slots: event tags (including a nested then) are write slots");
        int n = ObjectBindings.Rewrite(b, t => t == "B3:70/1" ? "::Tags.Lamp" : t);
        Check(n == 1 && (string?)b["events"]!["press"]![0]!["then"]![0]!["tag"] == "::Tags.Lamp", "Rewrite reaches nested then actions");
    }

    static string CopySample(string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-bind-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var src = Path.GetFullPath(projectFolder);
        CopyDir(src, Path.Combine(root, Path.GetFileName(src)));
        var man = src + ".hmi.json";
        if (File.Exists(man)) File.Copy(man, Path.Combine(root, Path.GetFileName(man)));
        return Path.Combine(root, Path.GetFileName(src));
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static TagDatabase SampleDb() => new()
    {
        Folders = ["Cell", "HMI"],
        Tags =
        [
            new() { Name = "RUN_VER", PlcAddress = "B3:0/2", DataType = "BOOL", Access = "ReadWrite", MinRole = 1, Description = "Run verification" },
            new() { Name = "REMOTE_RESET", PlcAddress = "B3:70/0", DataType = "BOOL", Access = "ReadWrite", MinRole = 1 },
            new() { Name = "RESET_RO", PlcAddress = "B3:70/0", DataType = "BOOL", Access = "ReadOnly" },
            new() { Name = "RESET_ENG", PlcAddress = "B3:70/0", DataType = "BOOL", Access = "ReadWrite", MinRole = 3 },
            new() { Name = "SAFETY5", PlcAddress = "B3:0/5", DataType = "BOOL", Access = "ReadOnly" },
            new() { Name = "SAFETY5_RW", PlcAddress = "B3:0/5", DataType = "BOOL", Access = "ReadWrite" },
            new() { Name = "MAINT11", PlcAddress = "B3:0/11", DataType = "BOOL", Access = "ReadWrite" },
            new() { Name = "MAINT12", PlcAddress = "B3:0/12", DataType = "BOOL", Access = "ReadWrite" },
            new() { Name = "INPUT1", PlcAddress = "I:0.0/1", DataType = "BOOL", Access = "ReadWrite" },
            new() { Name = "PART_COUNT", PlcAddress = "N7:0", DataType = "INT", Access = "ReadOnly", Units = "parts", Min = 0, Max = 9999 },
            new() { Name = "SETPOINT", Folder = "HMI", DataType = "INT", Access = "ReadWrite", InitialValue = JsonValue.Create(5), Min = 0, Max = 100 },
            new() { Name = "HMI_FLAG", Folder = "HMI", DataType = "BOOL", Access = "ReadWrite", InitialValue = JsonValue.Create(false) },
            new() { Name = "HMI_LOCKED", Folder = "HMI", DataType = "INT", Access = "ReadOnly", InitialValue = JsonValue.Create(1) },
        ],
    };

    static void Context(Action<bool, string> Check, string projectFolder)
    {
        var folder = CopySample(projectFolder);
        try
        {
            var ep = EditableProject.Load(folder);
            ep.TagDb = SampleDb();
            var p = ep.ToStationProject();
            var ctx = new BindingContext(p);
            var plc = new Dictionary<string, object> { ["B3:0/2"] = true, ["N7:0"] = (short)42, ["B3:70/0"] = false };
            var q = Quality.Good;
            ctx.PlcValue = a => plc.GetValueOrDefault(a);
            ctx.PlcQuality = () => q;
            var sys = new FakeSys();
            ctx.Sys = sys;
            ctx.PropValue = (el, prop) => el == "Lamp1" && prop == "Visible" ? (true, true) : (false, null);

            Check(ctx.Read("B3:0/2") is true, "read bare B3:0/2 = true");
            Check(ctx.Read("::PLC.B3:0/2") is true, "read ::PLC.B3:0/2 = true");
            Check(ctx.Read("::Tags.RUN_VER") is true, "read ::Tags.RUN_VER (PLC tag) = true");
            Check(ctx.Read("::Tags.PART_COUNT * 2") is { } pc && Expr.Num(pc) == 84, "read ::Tags.PART_COUNT * 2 = 84");
            Check(ctx.Read("::Tags.SETPOINT") is { } sp && Expr.Num(sp) == 5, "HMI tag starts at its initial value 5");
            Check(ctx.Read("::Tags.PART_COUNT.@Units") as string == "parts", "extended property .@Units from the Tag Database");
            Check(ctx.Read("::Tags.RUN_VER.@Description") as string == "Run verification", ".@Description");
            Check(ctx.Read("::Local:HMIDevice.Display.CurrentScreenName") as string == "Overview", "system tag read");
            Check(ctx.Read("Lamp1.Visible") is true, "element property read");
            Check(ctx.Read("::Tags.NOPE") is null, "unknown tag reads as no data");
            Check(ctx.Read("::Other.B3:0/2") is null, "a PLC reference name other than the station's reads as no data");
            q = Quality.Bad;
            Check(ctx.Read("::Tags.RUN_VER") is null && ctx.Read("B3:0/2") is null, "comms Bad: PLC values (direct and through tags) are no data");
            Check(ctx.Read("::Tags.SETPOINT") is not null, "comms Bad: HMI tags still read");
            Check(ctx.Read("::Tags.PART_COUNT.@Units") as string == "parts", "comms Bad: .@ extended properties still read");
            q = Quality.Good;
            Check(ctx.PlcAddresses("::Tags.RUN_VER && ::PLC.N7:0 > ::Tags.PART_COUNT").OrderBy(x => x).SequenceEqual(new[] { "B3:0/2", "N7:0" }), "PlcAddresses collects PLC addresses through tags (deduplicated)");
            Check(!ctx.PlcAddresses("::Tags.SETPOINT + 1").Any(), "HMI tags have no PLC address to poll");
            Check(ctx.SingleAddress("::Tags.RUN_VER") == "B3:0/2" && ctx.SingleAddress("::PLC.N7:0 + 1") is null, "SingleAddress only for a single PLC reference");

            // ---- writes: every path ends in the existing write check ----
            var pol = new WritePolicy(p);
            string? W(string t, int role = 1) => ctx.CheckWrite(ctx.ResolveWrite(t), role, pol);
            Check(W("::Tags.REMOTE_RESET") is null, "write ::Tags.REMOTE_RESET (B3:70/0, ReadWrite) allowed for Operator");
            Check(W("::PLC.B3:70/0") is null, "write ::PLC.B3:70/0 allowed for Operator (same as bare)");
            Check(W("::Tags.REMOTE_RESET", 0) is not null, "write through a tag still refused for View (not logged in): " + W("::Tags.REMOTE_RESET", 0));
            Check(W("::Tags.RESET_RO") is string ro && ro.Contains("Read only"), "tag Access ReadOnly refuses even though tags.json allows B3:70/0: " + W("::Tags.RESET_RO"));
            Check(W("::Tags.RESET_ENG", 1) is not null && W("::Tags.RESET_ENG", 3) is null, "tag Min role 3 tightens B3:70/0 (Operator refused, Engineer allowed)");
            foreach (var t in new[] { "::Tags.SAFETY5", "::Tags.SAFETY5_RW", "::Tags.MAINT11", "::Tags.MAINT12", "::PLC.B3:0/5", "::PLC.B3:0/11", "::PLC.B3:0/12", "B3:0/5" })
                Check(W(t, 3) is not null, $"write {t} refused even for Engineer: {W(t, 3)}");
            foreach (var t in new[] { "::Tags.INPUT1", "::PLC.I:0.0/1", "::PLC.O:2.0/14", "::PLC.S:1", "::PLC.T4:0.ACC", "::PLC.C5:3.ACC", "::PLC.F8:0" })
                Check(W(t, 3) is not null, $"write {t} refused (I/O/S/T/C/F): {W(t, 3)}");
            Check(W("::PLC.B3:0/9", 1) is not null, "B3:0/9 still needs Maintenance through ::PLC");
            Check(W("::Tags.RUN_VER", 1) is null, "::Tags.RUN_VER (B3:0/2) allowed for Operator, as bare B3:0/2 is");
            var ro2 = new WritePolicy(p, readOnly: true);
            Check(ctx.CheckWrite(ctx.ResolveWrite("::Tags.REMOTE_RESET"), 3, ro2) is not null, "readOnly endpoint refuses a PLC tag write");
            Check(ctx.CheckWrite(ctx.ResolveWrite("::Tags.SETPOINT"), 1, ro2) is null, "readOnly endpoint does not block an HMI tag (it never reaches the PLC)");
            var hmiT = ctx.ResolveWrite("::Tags.SETPOINT");
            Check(hmiT.IsHmiTag && hmiT.PlcAddress is null, "HMI tag write target has no PLC address (never writes the PLC)");
            Check(W("::Tags.HMI_LOCKED") is not null, "HMI tag with Access ReadOnly refuses");
            Check(W("::PLC.N7:0 + 1") is string e1 && e1.Contains("expression"), "an expression cannot be written");
            Check(W("::Tags.PART_COUNT.@Units") is not null, ".@ extended properties are read-only");
            Check(W("::Tags.NOPE") is not null, "unknown tag write refused");
            Check(W("::Local:HMIDevice.Display.CurrentScreenName") is null, "writable system tag allowed");
            Check(W("::Local:HMIDevice.DateTime.CurrentValue") is not null, "read-only system tag refused");
            Check(W("::Local:HMIDevice.Nope") is not null, "unknown system tag refused");
            Check(W("Lamp1.Visible") is not null, "element property write refused (not writable yet)");
            Check(ctx.Hmi.Set("SETPOINT", 500) is string mx && ctx.Read("::Tags.SETPOINT") is { } c1 && Expr.Num(c1) == 5, "HMI tag refuses a value above Max 100 and keeps 5: " + ctx.Hmi.Set("SETPOINT", 500));
            Check(ctx.Hmi.Set("SETPOINT", -4) is string && ctx.Read("::Tags.SETPOINT") is { } c2 && Expr.Num(c2) == 5, "HMI tag refuses a value below Min 0");
            Check(ctx.Hmi.Set("SETPOINT", 42.9) is null && ctx.Read("::Tags.SETPOINT") is short c3 && c3 == 42, "INT HMI tag takes 42.9 as 42");
            Check(ctx.Hmi.Set("RUN_VER", true) is not null, "HmiTagStore refuses a PLC tag (it never holds PLC values)");
            ctx.Hmi.Set("HMI_FLAG", 1);
            Check(ctx.Read("::Tags.HMI_FLAG") is true, "BOOL HMI tag coerces 1 to true");

            // ---- StoredText: bare stays bare; a typed::PLC. form keeps the prefix (#44 option A) ----
            var pVal = BindableProperties.For("numeric").First(x => x.LegacyKey == "tag" || x.Name == "Value");
            Check(ObjectBindings.StoredText(pVal, "N7:250") == "N7:250", "StoredText keeps a typed bare address bare");
            Check(ObjectBindings.StoredText(pVal, "::PLC.N7:250") == "::PLC.N7:250", "StoredText keeps a typed ::PLC. address prefixed");
            Check(ObjectBindings.SamePlcAddress("N7:250", "::PLC.N7:250"), "SamePlcAddress treats bare and ::PLC. as the same address");

            // ---- validation ----
            var scr = ep.Screens.First(s => !s.IsPopup);
            var objs = scr.Def.Objects;
            var add = new JsonObject[]
            {
                new() { ["id"] = "v_bad", ["type"] = "text", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["bindings"] = new JsonObject { ["Text"] = "1 +" } },
                new() { ["id"] = "v_unres", ["type"] = "numeric", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["tag"] = "::Tags.MISSING" },
                new() { ["id"] = "v_plc_read", ["type"] = "numeric", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["tag"] = "::PLC.N7:250" },
                new() { ["id"] = "v_bare_read", ["type"] = "numeric", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["tag"] = "N7:250" },
                new() { ["id"] = "v_wr5", ["type"] = "button", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["text"] = "x", ["events"] = new JsonObject { ["press"] = new JsonArray(new JsonObject { ["do"] = "set", ["tag"] = "::Tags.SAFETY5_RW", ["value"] = 1 }) } },
                new() { ["id"] = "v_wrex", ["type"] = "button", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["text"] = "x", ["events"] = new JsonObject { ["press"] = new JsonArray(new JsonObject { ["do"] = "set", ["tag"] = "::PLC.N7:0 + 1", ["value"] = 1 }) } },
                new() { ["id"] = "v_prop", ["type"] = "text", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["bindings"] = new JsonObject { ["Visible"] = "Ghost.Visible" } },
                new() { ["id"] = "v_ok", ["type"] = "text", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["bindings"] = new JsonObject { ["Text"] = "\"Run \" + iif(::Tags.RUN_VER, \"ON\", \"OFF\")" } },
                new() { ["id"] = "v_hmi", ["type"] = "button", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["text"] = "x", ["events"] = new JsonObject { ["press"] = new JsonArray(new JsonObject { ["do"] = "set", ["tag"] = "::Tags.SETPOINT", ["value"] = 7 }) } },
            };
            foreach (var a in add) objs.Add(a);
            var rep = ep.Validate();
            bool E(string id) => rep.Errors.Any(e => e.Contains($"object {id} "));
            bool Wn(string id) => rep.Warnings.Any(e => e.Contains($"object {id} "));
            Check(E("v_bad"), "validate: bad expression is an error");
            Check(!E("v_unres") && Wn("v_unres"), "validate: unresolved read reference is a warning, not an error");
            Check(!E("v_plc_read") && Wn("v_plc_read"), "validate: a ::PLC.-prefixed read not in tags.json is a warning, not an error");
            Check(rep.Errors.Any(e => e.Contains("v_bare_read") && e.Contains("not in tags.json")) && !Wn("v_bare_read"), "validate: a bare address not in tags.json stays an error");
            Check(E("v_wr5"), "validate: write to a tag on B3:0/5 is an error");
            Check(E("v_wrex"), "validate: write to an expression is an error");
            Check(!E("v_prop") && Wn("v_prop"), "validate: missing element in an element reference is a warning");
            foreach (var w in rep.Warnings.Where(w => w.Contains("object v_ok "))) Console.WriteLine("  warn: " + w);
            Check(!E("v_ok") && !Wn("v_ok"), "validate: a good text binding has no error or warning");
            Check(!E("v_hmi"), "validate: write to an HMI tag is allowed");
            Check(rep.Errors.Any(e => e.Contains("SAFETY5_RW") && e.Contains("never-write list")), "validate: a ReadWrite tag on B3:0/5 is an error in the Tag Database");
            Check(rep.Errors.Any(e => e.Contains("MAINT11")) && rep.Errors.Any(e => e.Contains("MAINT12")), "validate: ReadWrite tags on B3:0/11 and B3:0/12 are errors");
            foreach (var a in add) objs.Remove(a);
            ep.TagDb.Tags.RemoveAll(t => t.Name is "SAFETY5_RW" or "MAINT11" or "MAINT12" or "INPUT1");
            var rep2 = ep.Validate();
            foreach (var e in rep2.Errors) Console.WriteLine("  err: " + e);
            Check(!rep2.HasErrors, "validate: Sample-Station copy with a clean Tag Database has 0 errors");
            Check(TagDatabase.Load(folder) is null, "the test did not write a tagdb.json into the copy");
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(folder)!, true); } catch { } }
    }

    static Dictionary<string, string> Hashes(string folder)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        var parent = Path.GetDirectoryName(folder)!;
        foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Append(folder + ".hmi.json"))
            if (File.Exists(f)) d[Path.GetRelativePath(parent, f)] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
        return d;
    }

    static bool Same(Dictionary<string, string> a, Dictionary<string, string> b, out string diff)
    {
        var ks = a.Keys.Union(b.Keys).Where(k => a.GetValueOrDefault(k) != b.GetValueOrDefault(k)).ToList();
        diff = string.Join(", ", ks);
        return ks.Count == 0;
    }

    static void Refactor(Action<bool, string> Check, string projectFolder)
    {
        var folder = CopySample(projectFolder);
        try
        {
            // Save once so the baseline is the writer's own output.
            var ep = EditableProject.Load(folder);
            ProjectWriter.Save(ep, folder, backupPrev: false);
            var h0 = Hashes(folder);
            ep = EditableProject.Load(folder);
            Check(ep.Manifest.Format == "jachmi-project/2" && ep.TagDb is null, "Sample-Station saved is format 2 (0.3.12.4: numbered screens) with no Tag Database");
            ProjectWriter.Save(ep, folder, backupPrev: false);
            Check(Same(h0, Hashes(folder), out var d0), "load and save Sample-Station is byte-identical " + d0);

            // Pick the most used address in screens.
            var counts = new Dictionary<string, int>();
            foreach (var s in ep.Screens) foreach (var o in s.Def.Objects) foreach (var sl in ObjectBindings.Slots(o))
                        if (sl.Read() is string t && Binding.LooksLikeAddress(t)) { var c = SlcAddress.Parse(t).Canonical; counts[c] = counts.GetValueOrDefault(c) + 1; }
            var addr = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
            int uses = TagRefactor.CountAddressUses(ep, addr, new ScopeTarget(RefScope.Project));
            Check(uses == counts[addr] && uses > 1, $"CountAddressUses {addr} = {uses} in the project");
            var name = TagRefactor.SuggestName(ep, addr);
            Check(ep.TagDb is null, "SuggestName does not create a Tag Database");
            Check(new TagDatabase().CheckName(name) is null, $"suggested tag name {name} is valid");

            // Convert (whole project), save, validate.
            var snap = new ProjectSnapshot(ep);
            var rep = TagRefactor.ConvertToTag(ep, addr, name, new ScopeTarget(RefScope.Project));
            Check(rep.CreatedTag && rep.Count == uses, $"Convert to tag {name}: {rep.Summary}");
            Check(TagRefactor.CountAddressUses(ep, addr, new ScopeTarget(RefScope.Project)) == 0, "no direct uses left after a project-wide Convert");
            Check(TagRefactor.CountTagUses(ep, name) == uses, "CountTagUses = converted uses");
            var tag = ep.TagDb!.Find(name)!;
            var row = ep.Tags.First(t => SlcAddress.Parse(t.Address).Canonical == addr);
            var expectRw = !HardWriteGuard.IsNeverWrite(ep.Station, addr) && (row.Writable || PlcLinkOptions.DefaultTagWritable(SlcAddress.Parse(addr)));
            Check(tag.PlcAddress == addr && tag.IsReadWrite == expectRw && tag.MinRole == WidgetSecurity.NewItemMinRole,
                $"new tag Access is {tag.Access} (from tags.json writable or a .PRE default) and Min role is 0 (got {tag.MinRole})");
            var vr = ep.Validate();
            foreach (var e in vr.Errors) Console.WriteLine("  err: " + e);
            Check(!vr.HasErrors, "converted project validates with 0 errors");
            ProjectWriter.Save(ep, folder, backupPrev: false);
            Check(File.Exists(Path.Combine(folder, TagDatabase.FileName)), "tagdb.json written");
            var man = JsonNode.Parse(File.ReadAllText(folder + ".hmi.json"))!;
            Check((string?)man["format"] == "jachmi-project/2", "manifest format is jachmi-project/2 after Convert");
            var sp = StationProject.Open(folder);
            Check(sp.TagDb?.Find(name)?.PlcAddress == addr, "reopened project resolves the tag");
            Check(sp.Validate().Count == 0, "reopened converted project validates");

            // Undo (snapshot) restores the identical files.
            snap.Restore();
            ProjectWriter.Save(ep, folder, backupPrev: false);
            Check(!File.Exists(Path.Combine(folder, TagDatabase.FileName)), "Undo of Convert removes tagdb.json on save");
            Check(Same(h0, Hashes(folder), out var d1), "Undo of Convert restores byte-identical files " + d1);

            // Convert then Use direct address (remove unused tag) restores the identical files.
            ep = EditableProject.Load(folder);
            TagRefactor.ConvertToTag(ep, addr, name, new ScopeTarget(RefScope.Project));
            ProjectWriter.Save(ep, folder, backupPrev: false);
            ep = EditableProject.Load(folder);
            var back = TagRefactor.UseDirectAddress(ep, name, new ScopeTarget(RefScope.Project), removeTagIfUnused: true);
            Check(back.Count == uses && back.RemovedTag && ep.TagDb is null, $"Use direct address: {back.Summary}, tag removed, no Tag Database left");
            ProjectWriter.Save(ep, folder, backupPrev: false);
            Check(Same(h0, Hashes(folder), out var d2), "Convert, save, reopen, Use direct address, save = byte-identical to the original " + d2);

            // Narrow scope: one property only.
            ep = EditableProject.Load(folder);
            var (scr, obj, slot) = ep.Screens.SelectMany(s => s.Def.Objects.SelectMany(o => ObjectBindings.Slots(o).Select(sl => (s, o, sl))))
                .First(x => x.sl.Read() is string t && Binding.LooksLikeAddress(t) && SlcAddress.Parse(t).Canonical == addr);
            var one = TagRefactor.ConvertToTag(ep, addr, name, new ScopeTarget(RefScope.Property, scr.Def.Id, (string?)obj["id"], slot.Where));
            Check(one.Count == 1 && TagRefactor.CountAddressUses(ep, addr, new ScopeTarget(RefScope.Project)) == uses - 1, "Convert with Property scope changes exactly one reference");
            var keep = TagRefactor.UseDirectAddress(ep, name, new ScopeTarget(RefScope.Project));
            Check(keep.Count == 1 && !keep.RemovedTag && ep.TagDb?.Find(name) is not null, "Use direct address without remove keeps the tag");
            Check(TagRefactor.CountTagUses(ep, name) == 0, "no uses left");

            // Expressions: Convert rewrites inside an expression and back.
            var expObj = new JsonObject { ["id"] = "fx1", ["type"] = "text", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10, ["bindings"] = new JsonObject { ["Text"] = $"iif(::PLC.{addr}, \"ON\", \"OFF\") + \" \" + ::PLC.{addr}.@Description" } };
            scr.Def.Objects.Add(expObj);
            var orig = expObj.ToJsonString();
            TagRefactor.ConvertToTag(ep, addr, name, new ScopeTarget(RefScope.Object, scr.Def.Id, "fx1"));
            var conv = (string)expObj["bindings"]!["Text"]!;
            Check(conv == $"iif(::Tags.{name}, \"ON\", \"OFF\") + \" \" + ::Tags.{name}.@Description", "Convert inside an expression keeps .@ and the rest: " + conv);
            TagRefactor.UseDirectAddress(ep, name, new ScopeTarget(RefScope.Object, scr.Def.Id, "fx1"));
            Check(expObj.ToJsonString() == orig, "Use direct address inside an expression restores the text");
            // An existing tag pointing elsewhere is refused.
            ep.TagDb!.Tags.Add(new TagDbTag { Name = "ELSEWHERE", PlcAddress = "N7:999", DataType = "INT" });
            try { TagRefactor.ConvertToTag(ep, addr, "ELSEWHERE", new ScopeTarget(RefScope.Project)); Check(false, "Convert to a tag on another address should be refused"); }
            catch (InvalidOperationException e) { Check(true, "Convert to a tag on another address is refused: " + e.Message); }
            try { TagRefactor.ConvertToTag(ep, addr, "Tags", new ScopeTarget(RefScope.Project)); Check(false, "reserved name should be refused"); }
            catch (InvalidOperationException e) { Check(true, "reserved tag name refused: " + e.Message); }
            Check(ep.TagDb.CheckName("rUn_VeR") is null && ep.TagDb.CheckName(name.ToLowerInvariant()) is not null, "tag names are unique ignoring case");
            Check(ep.TagDb.CheckName("1abc") is not null && ep.TagDb.CheckName("a b") is not null && ep.TagDb.CheckName(new string('A', 41)) is not null, "bad names refused (leading digit, space, over 40)");
            Check(ep.TagDb.SuggestName(name) != name && ep.TagDb.SuggestName(name).StartsWith(name + "_"), "SuggestName adds _001 on a collision: " + ep.TagDb.SuggestName(name));

            // A project format above 2 is refused.
            try { ProjectFormat.Check("jachmi-project/3"); Check(false, "format 3 should be refused"); }
            catch (InvalidDataException e) { Check(true, "format 3 refused: " + e.Message); }
            ProjectFormat.Check("jachmi-project/2"); ProjectFormat.Check("jachmi-project/1"); ProjectFormat.Check(null);
            Check(true, "formats 1, 2 and missing are accepted");
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(folder)!, true); } catch { } }
    }
}
