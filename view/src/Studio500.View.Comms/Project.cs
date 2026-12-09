using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Studio500.View.Comms;

/// <summary>One tag in the station tag database (tags.json). Generated from the PLC program, see tools/build_tags.py.</summary>
public sealed class TagDef
{
    public string Address { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Symbol { get; set; }
    public string? Description { get; set; }
    public string Type { get; set; } = "INT16";   // BOOL, INT16, FLOAT32
    public bool Writable { get; set; }
    public int MinRole { get; set; } = 0;
    public string Source { get; set; } = "";
    public List<string> Rungs { get; set; } = [];
    public bool Unused { get; set; }
    /// <summary>Set by PLC project Re-sync: "missing" (address not in the .s5l) or "changed" (symbol/description differ). Null = in sync.</summary>
    public string? PlcSync { get; set; }
}

public sealed class AlarmDef
{
    public string Id { get; set; } = "";
    public string Trigger { get; set; } = "";      // tag address
    public string Condition { get; set; } = "nonzero"; // nonzero | true | false
    public int Priority { get; set; } = 2;         // 1 urgent .. 4 low (HMI_Design_Standard_r2 section 3)
    public string Message { get; set; } = "";      // {value} is replaced
    public string Source { get; set; } = "";
    public Dictionary<string, List<string>>? ValueRungs { get; set; }
    public bool ExampleText { get; set; }
    /// <summary>N7:8 code -> what each ladder means by it (the bit the same rung sets). Filtered by running program.</summary>
    public Dictionary<string, List<CodeTextDef>>? ValueText { get; set; }
}

public sealed class CodeTextDef
{
    public int Ladder { get; set; }
    public string LadderName { get; set; } = "";
    public string Rung { get; set; } = "";
    public string? Bit { get; set; }
    public string Text { get; set; } = "";
    public bool RedRabbit { get; set; }
}

public sealed class RoleDef { public int Level { get; set; } public string Name { get; set; } = ""; }
public sealed class UserDef
{
    public string Name { get; set; } = "";
    public int Level { get; set; }
    public string PinSha256 { get; set; } = "";
    public bool Example { get; set; }
}

public sealed class StationFile
{
    public string Station { get; set; } = "";
    public string Title { get; set; } = "";
    public string ProgramFile { get; set; } = "";
    public string ProgramSha256 { get; set; } = "";
    public string ProcessorType { get; set; } = "";
    /// <summary>Studio 500 Logic project file (.s5l) the Address Browser reads. Absolute, or relative to the project folder. Changeable in Station.</summary>
    public string? PlcProjectFile { get; set; }
    /// <summary>SHA-256 of the .s5l at the last Re-sync, to tell when the PLC project changed.</summary>
    public string? PlcProjectSha256 { get; set; }
    public string? PlcProjectSynced { get; set; }
    public int[] InputWords { get; set; } = [];
    public int[] OutputWords { get; set; } = [];
    public Dictionary<string, PlcEndpoint> Endpoints { get; set; } = new();
    public string ActiveEndpoint { get; set; } = "emulator";

    /// <summary>Endpoint from the launcher: a key in Endpoints, or host:port (loopback guard still applies).</summary>
    public (string Key, PlcEndpoint Ep) ResolveEndpoint(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) arg = ActiveEndpoint;
        if (Endpoints.TryGetValue(arg, out var e)) return (arg, e);
        var i = arg.LastIndexOf(':');
        if (i > 0 && int.TryParse(arg[(i + 1)..], out var port))
            return (arg, new PlcEndpoint("launcher " + arg, arg[..i], port, 1500, false));
        throw new ArgumentException("unknown endpoint " + arg);
    }
    /// <summary>Controller reference name used in bindings (::PLC.B3:0/2), like VD's controller reference name. Null = "PLC".</summary>
    public string? PlcReferenceName { get; set; }
    /// <summary>Screen size and runtime fit (View Designer: Project Properties, Screen Scaling). Null = 1280x800, scale to fit
    /// (every project made before this setting). Older runtimes ignore the key.</summary>
    public DisplayDef? Display { get; set; }
    public int PollMs { get; set; } = 250;
    /// <summary>0.4.3: optional runtime chrome colors (RuntimeTheme keys, #RRGGBB). Null = the dark defaults.</summary>
    public System.Text.Json.Nodes.JsonNode? Theme { get; set; }
    public int AutoLogoutMinutes { get; set; } = 10;
    public string HomeScreen { get; set; } = "overview";
    public List<string> NavBar { get; set; } = [];
    /// <summary>Optional job-follow map: nav slots such as assembly and sensor open the loaded job's windows.
    /// Null = nav bar ids are fixed screens (the default).</summary>
    public JobNavDef? JobNav { get; set; }
    /// <summary>PLC-driven screen select (for example an N7 word the PLC moves a screen number into). Followed on change only.</summary>
    public PlcScreenSelectDef? PlcScreenSelect { get; set; }
    /// <summary>Phase 3 extension: ::Local:HMIDevice.Display.CurrentScreenId and CurrentScreenNumber can be written (navigate).
    /// Null = default on (parity doc section 7, question 2). False makes both read-only, as in View Designer.</summary>
    public bool? ScreenTagsWritable { get; set; }
    /// <summary>Phase 3, off by default (section 7, question 3): a PLC word that receives the current screen number on every
    /// screen change. Written through the normal write check, so it must be a writable N word in tags.json.</summary>
    public string? ReportScreenNumberTo { get; set; }
    /// <summary>0.3.9 (#14): the report as an Enable setting plus a bound target (a ::PLC.N7:x address or a ::Tags.NAME PLC tag).
    /// Off by default. A 0.3.7 file with only reportScreenNumberTo reads as enabled with that target, and keeps its old key
    /// until the setting is changed (then it is saved in this form and the old key is dropped).</summary>
    public ReportScreenNumberDef? ReportScreenNumber { get; set; }

    /// <summary>The report setting in effect (new form first, then the 0.3.7 key).</summary>
    public (bool Enabled, string Target) ReportScreen() =>
        ReportScreenNumber is { } r ? (r.Enabled, (r.Target ?? "").Trim())
        : !string.IsNullOrWhiteSpace(ReportScreenNumberTo) ? (true, ReportScreenNumberTo!.Trim())
        : (false, "");

    /// <summary>Change the report setting (writes the new form; drops the 0.3.7 key). Off with no target removes both keys.</summary>
    public void SetReportScreen(bool enabled, string? target)
    {
        var t = (target ?? "").Trim();
        ReportScreenNumberTo = null;
        ReportScreenNumber = !enabled && t.Length == 0 ? null : new ReportScreenNumberDef { Enabled = enabled, Target = t };
    }
    /// <summary>0.3.11 (#15): "hmi" (default, null) = the PC clock plus an HMI offset set from the HMI; "plc" = the HMI time
    /// comes from the PLC clock S:37-S:42 (read only) and the HMI set is refused. The Linux clock is never changed.</summary>
    public string? ClockSource { get; set; }
    /// <summary>0.3.11: seconds between PLC clock reads when ClockSource is "plc" (null = 10).</summary>
    public int? ClockPlcSeconds { get; set; }
    /// <summary>0.3.11: lowest role that may set the HMI date and time (null = 3, Engineer).</summary>
    public int? ClockSetMinRole { get; set; }
    public List<RoleDef> Roles { get; set; } = [];
    public List<string> NeverWrite { get; set; } = [];
    public List<string> WritableFiles { get; set; } = ["B", "N"];
    /// <summary>0.3.12.7: "T" and/or "C" enable Timer / Counter .PRE writes (not .ACC or status bits).
    /// Null = both on (the default, including older projects that never stored this list). An empty list turns both off.</summary>
    public List<string>? WritablePresets { get; set; }
}

/// <summary>A screen or popup file: objects with properties, events, visibility and enable rules.</summary>
public sealed class ScreenDef
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "screen"; // screen | popup
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 616;
    public int MinRole { get; set; }
    /// <summary>Phase 3: optional screen number for ::Local:HMIDevice.Display.CurrentScreenNumber. Null = the screen's
    /// value in the PLC screen select table (for example N7:10), or 0.</summary>
    public int? Number { get; set; }
    public string? Note { get; set; }
    /// <summary>0.3.12.5: Operator Help text for this screen or popup (also kept in help.json for older runtimes).</summary>
    public string? HelpText { get; set; }
    /// <summary>Null = default: on for a base screen that has help text, off for popups and screens with no help.</summary>
    public bool? EnableHelp { get; set; }
    /// <summary>0.3.12.8 popup layout. Null = default (centered, modal, title bar and close button on, 1 px border).</summary>
    public bool? Centered { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool? Modal { get; set; }
    public bool? CloseOnOutsideTap { get; set; }
    public bool? ShowCloseButton { get; set; }
    public bool? ShowTitleBar { get; set; }
    public string? BackgroundColor { get; set; }
    public string? BorderColor { get; set; }
    public int? BorderThickness { get; set; }
    public List<JsonObject> Objects { get; set; } = [];
}

public sealed class StationProject
{
    public required string Folder { get; init; }
    public required StationFile Station { get; init; }
    public required Dictionary<string, TagDef> Tags { get; init; }
    public required List<AlarmDef> Alarms { get; init; }
    public required Dictionary<string, ScreenDef> Screens { get; init; }
    public required List<UserDef> Users { get; init; }
    /// <summary>Tag Database (tagdb.json), or null for a 0.3.x project that has none.</summary>
    public TagDatabase? TagDb { get; init; }
    /// <summary>Project events (projectevents.json), or null.</summary>
    public ProjectEventFile? Events { get; init; }
    public IoLayout Io => new() { InputWords = Station.InputWords, OutputWords = Station.OutputWords };

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    static T Load<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json)
        ?? throw new InvalidDataException("empty " + path);

    /// <summary>Notes from Open that do not stop the project (0.3.11.2), for example a missing station.json replaced by
    /// defaults in memory. Shown in the Designer status line and Errors pane, and printed by --validate.</summary>
    public List<string> LoadNotes { get; } = [];

    /// <summary>Open a project by its .hmi.json manifest (projects/NAME.hmi.json) or by its folder.
    /// 0.3.11.2: a folder with no station.json that holds exactly one *.hmi.json opens that manifest (the machine work/
    /// folder); a missing station.json, tags.json or alarms.json is replaced by defaults in memory (written on Save)
    /// instead of throwing; a missing project folder is a clear error.</summary>
    /// <summary>0.3.12: the .s5v or .s5r this project was unpacked from (Folder is then a run-cache folder), or null.</summary>
    public string? ContainerPath { get; set; }

    /// <summary>Folder that relative links (station.json plcProjectFile) resolve against: the .s5v's folder for a
    /// container, else the project folder.</summary>
    public string LinkBase => ContainerPath is string c ? Path.GetDirectoryName(Path.GetFullPath(c))! : Folder;

    public static StationProject Open(string path)
    {
        // 0.3.12: a .s5v (View project) or .s5r (compiled runtime) is read, authenticated and unpacked to the run cache.
        if (ViewFile.IsS5v(path) || ViewFile.IsS5r(path))
        {
            var sp = Open(ViewFile.OpenToCache(path));
            sp.ContainerPath = Path.GetFullPath(path);
            sp.LoadNotes.RemoveAll(n => n.Contains("was not found"));
            return sp;
        }
        if (S5Bin.KindForExtension(path) is S5Kind k)
            throw new InvalidDataException($"{Path.GetFileName(path)} is a {S5Bin.KindName(k)}, not a View project. Open a .s5v (or a legacy .hmi.json to import).");
        var notes = new List<string>();
        path = ResolvePath(path);
        string folder = path;
        string? manifestStation = null, manifestTitle = null;
        if (File.Exists(path) && path.EndsWith(".hmi.json", StringComparison.OrdinalIgnoreCase))
        {
            var m = JsonNode.Parse(File.ReadAllText(path))!;
            ProjectFormat.Check((string?)m["format"]);
            folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, (string?)m["folder"] ?? "");
            manifestStation = (string?)m["station"];
            manifestTitle = (string?)m["title"];
            if (!Directory.Exists(folder))
                throw new DirectoryNotFoundException($"{Path.GetFileName(path)}: the project folder {folder} does not exist (\"folder\" in the .hmi.json names it).");
        }
        else if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException("Project not found: " + Path.GetFullPath(path));
        var stPath = Path.Combine(folder, "station.json");
        StationFile st;
        if (File.Exists(stPath)) st = Load<StationFile>(stPath);
        else
        {
            var id = !string.IsNullOrWhiteSpace(manifestStation) ? manifestStation!.Trim() : Path.GetFileName(Path.GetFullPath(folder).TrimEnd('/', '\\'));
            st = StationDefaults.For(id, string.IsNullOrWhiteSpace(manifestTitle) ? id : manifestTitle!.Trim(), ScreenIds(folder));
            notes.Add($"station.json was not found in {Path.GetFullPath(folder)}: using default station settings (station {st.Station}, endpoint emulator {StationDefaults.Host}:{StationDefaults.Port}). File > Save writes station.json.");
        }
        var tags = LoadOrEmpty<List<TagDef>>(Path.Combine(folder, "tags.json"), notes);
        var alarms = LoadOrEmpty<List<AlarmDef>>(Path.Combine(folder, "alarms.json"), notes);
        var users = File.Exists(Path.Combine(folder, "users.json")) ? Load<List<UserDef>>(Path.Combine(folder, "users.json")) : [];
        var screens = new Dictionary<string, ScreenDef>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in new[] { "screens", "popups" })
        {
            var d = Path.Combine(folder, dir);
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.GetFiles(d, "*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                var s = Load<ScreenDef>(f);
                if (dir == "popups") s.Kind = "popup";
                screens[s.Id] = s;
            }
        }
        // 0.3.12.4: every base screen has a number (own, else its lowest PLC screen select value, else the next free one).
        ScreenNumbering.AssignMissing(screens.Values, st.PlcScreenSelect);
        var helpPath = Path.Combine(folder, "help.json");
        if (File.Exists(helpPath))
        {
            var help = Load<Dictionary<string, List<string>>>(helpPath);
            ScreenHelp.PullFromHelpJson(screens.Values, help);
        }
        var p = new StationProject
        {
            Folder = folder, Station = st,
            Tags = tags.ToDictionary(t => SlcAddress.Parse(t.Address).Canonical, StringComparer.OrdinalIgnoreCase),
            Alarms = alarms, Screens = screens, Users = users,
            TagDb = TagDatabase.Load(folder),
            Events = ProjectEventFile.Load(folder),
        };
        p.LoadNotes.AddRange(notes);
        return p;
    }

    static T LoadOrEmpty<T>(string path, List<string> notes) where T : new()
    {
        if (File.Exists(path)) return Load<T>(path);
        notes.Add($"{Path.GetFileName(path)} was not found: starting empty. File > Save writes it.");
        return new T();
    }

    /// <summary>Screen ids (not popups) in file order, for the default home screen and nav bar.</summary>
    static List<string> ScreenIds(string folder)
    {
        var ids = new List<string>();
        var d = Path.Combine(folder, "screens");
        if (!Directory.Exists(d)) return ids;
        foreach (var f in Directory.GetFiles(d, "*.json").OrderBy(x => x, StringComparer.Ordinal))
        {
            try { if (JsonNode.Parse(File.ReadAllText(f))?["id"] is JsonValue v && v.TryGetValue<string>(out var id) && id.Length > 0) ids.Add(id); }
            catch { /* the screen load reports it */ }
        }
        return ids;
    }

    /// <summary>0.3.11.2: a directory with no station.json that holds exactly one *.hmi.json resolves to that manifest
    /// (the agreed layout puts NAME.hmi.json in the machine's work/ folder beside the .s5l and .s5s, with "folder": "NAME").
    /// Anything else is returned unchanged. Two or more manifests is an error that names them.</summary>
    public static string ResolvePath(string path)
    {
        if (!Directory.Exists(path) || File.Exists(Path.Combine(path, "station.json"))) return path;
        var manifests = Directory.GetFiles(path, "*.hmi.json").OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (manifests.Length == 1) return manifests[0];
        if (manifests.Length > 1)
            throw new InvalidDataException($"{path} holds {manifests.Length} View projects ({string.Join(", ", manifests.Select(Path.GetFileName))}); open one .hmi.json.");
        return path;
    }

    /// <summary>Static checks: every address parses against the I/O layout, every screen tag is in the tag database,
    /// every write target passes the write policy. Returns a list of errors (empty = valid).</summary>
    public List<string> Validate() => Validate(out _);

    /// <summary>Errors and warnings. 0.3.x bare addresses keep their 0.3.x rules (not in tags.json = error). Bindings in the
    /// :: form follow View Designer (parity doc 3.6): a bad expression is an error, an unresolved read reference (including a
    /// ::PLC.-prefixed read not in tags.json) is a warning that does not block Test Run, and any write target that cannot be
    /// resolved or that the write check would refuse is an error.</summary>
    public List<string> Validate(out List<string> warnings)
    {
        var errs = new List<string>();
        warnings = [];
        foreach (var t in Tags.Values)
        {
            try { SlcAddress.Parse(t.Address, Io); } catch (Exception e) { errs.Add($"tag {t.Address}: {e.Message}"); }
            if (string.IsNullOrWhiteSpace(t.Source)) errs.Add($"tag {t.Address}: no source citation");
        }
        // 0.3.11 (#15): clock settings
        if (Station.ClockSource is string cs && !cs.Equals("hmi", StringComparison.OrdinalIgnoreCase) && !cs.Equals(HmiClock.SourcePlc, StringComparison.OrdinalIgnoreCase))
            errs.Add($"station clockSource {cs}: must be hmi or plc");
        if (Station.ClockPlcSeconds is int cps && (cps < 2 || cps > 3600)) errs.Add($"station clockPlcSeconds {cps}: must be 2 to 3600");
        if (Station.ClockSetMinRole is int csr && (csr < 0 || csr > 3)) errs.Add($"station clockSetMinRole {csr}: must be 0 to 3");
        var policy = new WritePolicy(this);
        var ctx = new BindingContext(this) { Sys = new CatalogSystemTags(Station) };
        // 0.4.15 / the editable ENTER PIN and CONFIRM popups stay usable.
        foreach (var s in Screens.Values) errs.AddRange(SecurityPopups.Problems(s));
        foreach (var s in Screens.Values)
            foreach (var o in s.Objects)
            {
                // 0.3.12.6 U5b: every object tag field (Press tag, Indicator tag, Text from tag, events.tag,
                // writeTag/setTag, bindings, ...) is run through the same SLC / expression analyzer. An invalid
                // address such as ::PLC.B3:45.ac is an ERROR. Bare 0.3.x addresses that parse still use the
                // tags.json / write-policy rules below.
                foreach (var slot in ObjectBindings.Slots(o))
                {
                    var text = slot.Read();
                    if (text is null) continue;
                    var where = $"screen {s.Id} object {o["id"]} {slot.Where}";
                    var b = ctx.Analyze(text);
                    if (b.Kind == BindingKind.Invalid)
                    {
                        errs.Add($"{where}: {b.Error}");
                        continue;
                    }
                    if (Binding.LooksLikeAddress(text) && !slot.Where.StartsWith("bindings.", StringComparison.Ordinal))
                        continue;
                    ValidateBinding(ctx, policy, s, where, text, slot.Write, errs, warnings);
                }
                foreach (var addr in ScreenTags.Referenced(o).Where(Binding.LooksLikeAddress))
                {
                    if (ctx.Analyze(addr).Kind == BindingKind.Invalid) continue; // already reported from the slot
                    if (!Tags.ContainsKey(SafeCanon(addr))) errs.Add($"screen {s.Id} object {o["id"]}: tag {addr} not in tags.json");
                }
                foreach (var vd in VdObjects.Problems(o)) errs.Add($"screen {s.Id} {vd}");
                foreach (var addr in ScreenTags.WriteTargets(o).Where(Binding.LooksLikeAddress))
                {
                    if (ctx.Analyze(addr).Kind == BindingKind.Invalid) continue;
                    var why = policy.Check(addr, int.MaxValue);
                    if (why is not null) errs.Add($"screen {s.Id} object {o["id"]}: write {addr} refused: {why}");
                }
            }
        foreach (var a in Alarms)
        {
            if (Binding.LooksLikeAddress(a.Trigger) || string.IsNullOrWhiteSpace(a.Trigger))
            { if (!Tags.ContainsKey(SafeCanon(a.Trigger))) errs.Add($"alarm {a.Id}: trigger {a.Trigger} not in tags.json"); }
            else ValidateBinding(ctx, policy, null, $"alarm {a.Id} trigger", a.Trigger, false, errs, warnings);
        }
        if (TagDb is not null)
            foreach (var t in TagDb.Tags)
            {
                if (TagDb.CheckName(t.Name, t, ctx.PlcRef) is string bad) errs.Add($"Tag Database {t.Name}: {bad}");
                if (t.IsPlc)
                {
                    try { SlcAddress.Parse(t.PlcAddress!, Io); }
                    catch (Exception e) { errs.Add($"Tag Database {t.Name}: address {t.PlcAddress}: {e.Message}"); continue; }
                    if (!Tags.ContainsKey(SafeCanon(t.PlcAddress!))) warnings.Add($"Tag Database {t.Name}: {t.PlcAddress} is not in tags.json");
                    if (t.IsReadWrite && HardWriteGuard.IsNeverWrite(Station, t.PlcAddress!))
                        errs.Add($"Tag Database {t.Name}: {t.PlcAddress} is on the project never-write list and must be Read only");
                    else if (t.IsReadWrite && HardWriteGuard.Check(t.PlcAddress!, Io) is string hw)
                        errs.Add($"Tag Database {t.Name}: Read/Write refused: {hw}; set Access to Read only");
                }
            }
        ProjectEvents.Validate(this, Events, ctx, policy, errs, warnings);
        SystemTagCatalog.Validate(this, policy, errs, warnings);
        StateTables.Validate(Screens.Values, errs, warnings);
        NumericInputs.Validate(this, Screens.Values, errs, warnings);
        var screens = Screens.Values.Select(s => (s.Id, (IEnumerable<JsonObject>)s.Objects));
        JsonNode? seq = null;
        var seqPath = Path.Combine(Folder, "sequences.json");
        if (File.Exists(seqPath)) seq = JsonNode.Parse(File.ReadAllText(seqPath));
        errs.AddRange(ImageLibrary.ValidateReferences(Folder, ImageLibrary.CollectRefs(screens, seq)));
        return errs;
    }

    /// <summary>Check one binding text. screen is null for project-level bindings (alarms, project events).</summary>
    public void ValidateBinding(BindingContext ctx, WritePolicy policy, ScreenDef? screen, string where, string text, bool write,
        List<string> errs, List<string> warnings)
    {
        var b = ctx.Analyze(text);
        if (b.Kind == BindingKind.Invalid) { errs.Add($"{where}: {b.Error}"); return; }
        if (write)
        {
            var t = ctx.ResolveWrite(text);
            var why = ctx.CheckWrite(t, int.MaxValue, policy);
            if (why is not null) errs.Add($"{where}: write {text} refused: {why}");
            return;
        }
        foreach (var r in b.Refs)
        {
            var res = ctx.Resolve(r);
            if (!res.Ok) { warnings.Add($"{where}: {res.Error}"); continue; }
            if (res.PlcAddress is not null && !Tags.ContainsKey(res.PlcAddress))
                warnings.Add($"{where}: {res.PlcAddress} is not in tags.json (no description row)");
            if (r.Kind == RefKind.Sys && ctx.Sys is null && !SystemTagNames.Contains(r.Path))
                warnings.Add($"{where}: {r.Path} is not a system tag on this HMI");
            if (r.Kind == RefKind.Prop)
            {
                var el = screen?.Objects.FirstOrDefault(x => string.Equals((string?)x["id"], r.Element, StringComparison.Ordinal));
                if (el is null) warnings.Add($"{where}: element {r.Element} is not on this {(screen is null ? "screen" : screen.Kind)}");
                else if (BindableProperties.Find((string?)el["type"], r.Property) is null)
                    warnings.Add($"{where}: {r.Element} has no property {r.Property}");
            }
        }
    }

    /// <summary>System tag names known at design time (filled by SystemTagCatalog).</summary>
    public static HashSet<string> SystemTagNames { get; } = new(StringComparer.OrdinalIgnoreCase);

    static string SafeCanon(string a) { try { return SlcAddress.Parse(a).Canonical; } catch { return a; } }
}

/// <summary>Which tag addresses a screen object reads and writes. Property names are the screen file format (docs/screen-format.md).</summary>
public static class ScreenTags
{
    static readonly string[] ReadProps = ["tag", "enableTag", "visibleTag", "stateTag", "indicatorTag", "stateBinding", "textFromTag"];

    public static IEnumerable<string> Referenced(JsonObject o)
    {
        foreach (var p in ReadProps)
            if (o[p] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s)) yield return s;
        if (o["states"] is JsonArray sts)
            foreach (var st in sts.OfType<JsonObject>())
                if (st["tag"] is JsonValue sv && sv.TryGetValue<string>(out var ss)) yield return ss;
        // enableWhen: [[a, b], [c]] = (a OR b) AND c
        if (o["enableWhen"] is JsonArray ew)
            foreach (var grp in ew.OfType<JsonArray>())
                foreach (var t in grp) if (t is JsonValue tv && tv.TryGetValue<string>(out var ts)) yield return ts;
        if (o["points"] is JsonArray pts)
            foreach (var pt in pts.OfType<JsonObject>())
                if (pt["tag"] is JsonValue pv && pv.TryGetValue<string>(out var ps)) yield return ps;
        foreach (var w in EventTargets(o)) yield return w;
        foreach (var w in VdObjects.EventWriteTargets(o)) yield return w;
        foreach (var a in VdObjects.ReadAnimations(o)) if (!string.IsNullOrWhiteSpace(a.Value)) yield return a.Value;
    }

    /// <summary>Every address or binding the object writes: event targets, and a Numeric Input's own tag (0.3.9).</summary>
    public static IEnumerable<string> WriteTargets(JsonObject o)
    {
        if ((NumericInputs.Is(o) || VdObjects.WritesOwnTag(o)) && o["tag"] is JsonValue nv && nv.TryGetValue<string>(out var ns) && !string.IsNullOrWhiteSpace(ns)) yield return ns;
        foreach (var w in EventTargets(o)) yield return w;
        foreach (var w in VdObjects.EventWriteTargets(o)) yield return w;
    }

    static IEnumerable<string> EventTargets(JsonObject o)
    {
        if (o["events"] is not JsonObject ev) yield break;
        foreach (var kv in ev)
            if (kv.Value is JsonArray acts)
                foreach (var a in acts.OfType<JsonObject>())
                    foreach (var key in new[] { "tag", "writeTag", "setTag" })
                        if (a[key] is JsonValue tv && tv.TryGetValue<string>(out var t) && !string.IsNullOrWhiteSpace(t)) yield return t;
    }
}

/// <summary>
/// What the HMI may write. Rules (and; T/C .PRE added, 0.3.9): HMI writes stay on B and N files and T/C .PRE words; never I:, O:, S:, F, T/C .ACC or status bits
/// from a screen; F only when the project checks F; never the project's never-write list (0.4.15 each project lists its own addresses, the list may be empty,
/// nothing is built in);
/// the tag must be in tags.json; T/C .PRE writes follow the Write Whitelist (on by default) even when the legacy row is stored not-writable; the user's role must meet the tag's minRole.
/// </summary>
public sealed class WritePolicy(StationProject p, bool readOnly = false)
{
    public bool ReadOnly => readOnly;
    public string? Check(string address, int role)
    {
        if (readOnly) return "endpoint is readOnly";
        SlcAddress a;
        try { a = SlcAddress.Parse(address, p.Io); } catch (Exception e) { return e.Message; }
        if (HardWriteGuard.Check(address, p.Io) is string hard) return hard;
        if (HardWriteGuard.IsNeverWrite(p.Station, a.Canonical)) return "on the project never-write list";
        if (!p.Station.WritableFiles.Contains(a.Letter.ToString()) && !PlcLinkOptions.IsPresetWriteException(a, p.Station))
            return PlcLinkOptions.IsPreset(a)
                ? $"{a.Canonical} is not on the write whitelist ({(a.Letter == 'T' ? "Timer" : "Counter")} .PRE is unchecked)"
                : $"file type {a.Letter} is not HMI-writable";
        if (!p.Tags.TryGetValue(a.Canonical, out var t)) return "not in tags.json";
        // A T/C .PRE row stored writable:false is the old tags.json default; the whitelist now decides .PRE writes.
        // To lock one preset, add it to the never-write list. Min role still applies.
        if (!t.Writable && !PlcLinkOptions.IsPresetWriteException(a, p.Station)) return "tag is not writable";
        if (role < t.MinRole) return $"needs role {t.MinRole}";
        return null;
    }
}

public sealed class ReportScreenNumberDef
{
    public bool Enabled { get; set; }
    public string Target { get; set; } = "";
}

public sealed class PlcScreenSelectDef
{
    public string Word { get; set; } = "N7:10";
    public bool Follow { get; set; } = true;
    /// <summary>0.4.7: also go to the PLC's screen on the first good read (EBPro window control behavior: the panel opens on
    /// the window the PLC asks for). Default false keeps the older "follow on change only" behavior.</summary>
    public bool? FollowOnConnect { get; set; }
    public Dictionary<string, string> Map { get; set; } = new();     // PLC value -> screen id
    public Dictionary<string, string> Names { get; set; } = new();   // PLC value -> original EBPro window name
    public string Source { get; set; } = "";
}

/// <summary>0.3.11.2: the station settings a project gets when its station.json is missing (also the New Project wizard
/// defaults). Loopback emulator only. A blocked, read-only "plc" placeholder is listed for each hmiBlockedRealPlcHosts entry
/// in plc-access.json (none by default), the same rule as the Studio 500 Launcher's New View Project.</summary>
public static class StationDefaults
{
    /// <summary>Same label the Studio 500 Launcher writes (HmiLaunch.BlockedRealPlcLabel).</summary>
    public static string BlockedRealPlcLabel(string host) => "Real MicroLogix 1400 (BLOCKED: " + host + " is always refused)";

    public const string Host = "127.0.0.1";
    public const int Port = 44838;

    public static StationFile For(string station, string title, IReadOnlyList<string>? screenIds = null, string host = Host, int port = Port, string processorType = "Bul.1766 MicroLogix 1400")
    {
        var ids = screenIds ?? [];
        var eps = new Dictionary<string, PlcEndpoint>(StringComparer.OrdinalIgnoreCase)
        {
            ["emulator"] = new PlcEndpoint("Studio 500 emulator (loopback)", host, port, 1500, false),
            ["sim"] = new PlcEndpoint("Studio 500 emulator with Machine Sim loaded (loopback)", host, port, 1500, false),
        };
        int n = 0;
        foreach (var h in PlcAccess.HmiBlockedRealPlcHosts)
        {
            n++;
            eps[n == 1 ? "plc" : "plc" + n] = new PlcEndpoint(BlockedRealPlcLabel(h), h, DeviceEndpoints.RealPlcPort, 1500, false, ReadOnly: true);
        }
        return new StationFile
        {
            Station = station,
            Title = title,
            ProcessorType = processorType,
            Endpoints = eps,
            ActiveEndpoint = "emulator",
            PollMs = 250,
            AutoLogoutMinutes = 10,
            HomeScreen = ids.Count > 0 ? ids[0] : NewProject.StarterScreenIds[0],
            NavBar = ids.Count > 0 ? [.. ids] : [.. NewProject.StarterScreenIds],   // 0.4.1: generic Main screen only
            Roles =
            [
                new RoleDef { Level = 0, Name = "View" },
                new RoleDef { Level = 1, Name = "Operator" },
                new RoleDef { Level = 2, Name = "Maintenance" },
                new RoleDef { Level = 3, Name = "Engineer" }
            ],
            NeverWrite = [],   // 0.4.15 no built-in never-write addresses; a project lists its own (may stay empty)
            WritableFiles = ["B", "N"]
        };
    }
}
