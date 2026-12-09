using System.Reflection;
using System.Text;

namespace Studio500.View.Comms;

/// <summary>
/// 0.4.16 (about, voice call; topics confirmed): the offline Help of the Designer.
/// Structure follows View Designer's Help (standing rule, ET): topics grouped by area, getting-started guides,
/// one topic per graphic element with its properties explained, and contextual help (F1 or the Help button opens the topic
/// for the page or object you are on). The text ships inside the app as embedded files (Help/*.txt), so it needs no network.
/// Topic file format (one or more topics per file):
///   === topic-id | Category | Title        starts a topic
///   see: id1 id2                            related topics (shown as links)
///   keys: words                             extra search words
///   # Heading        - bullet        1. step        &gt; note        | cell | cell |        @props ElementType        blank line = new paragraph
/// "@props Button" expands to the element's property reference, generated from VdObjects (the same schema the Properties pane
/// uses), so the help can never list a property the pane does not have; HelpProperties.Describe supplies the words.
/// </summary>
public enum HelpBlockKind { Heading, Paragraph, Bullet, Step, Note, TableRow, SubHeading }

public sealed record HelpBlock(HelpBlockKind Kind, string Text, string[]? Cells = null, int Number = 0);

public sealed class HelpTopic
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public required string Title { get; init; }
    public List<string> See { get; } = [];
    public string Keywords { get; set; } = "";
    public List<HelpBlock> Blocks { get; } = [];

    /// <summary>Title, keywords and every block, lower case, for search.</summary>
    public string SearchText => (Title + " " + Keywords + " " + string.Join(" ", Blocks.Select(b => b.Text + " " + string.Join(" ", b.Cells ?? [])))).ToLowerInvariant();

    /// <summary>The topic as plain text (tests and the checklist).</summary>
    public string PlainText()
    {
        var sb = new StringBuilder(Title).Append('\n');
        foreach (var b in Blocks)
            sb.Append(b.Kind switch
            {
                HelpBlockKind.Heading or HelpBlockKind.SubHeading => "\n" + b.Text + "\n",
                HelpBlockKind.Bullet => "- " + b.Text + "\n",
                HelpBlockKind.Step => b.Number + ". " + b.Text + "\n",
                HelpBlockKind.Note => "Note: " + b.Text + "\n",
                HelpBlockKind.TableRow => string.Join(" | ", b.Cells ?? []) + "\n",
                _ => b.Text + "\n",
            });
        return sb.ToString();
    }
}

public static class HelpLibrary
{
    public const string GettingStarted = "Getting started", TagBrowser = "Tag browser", Popups = "Pop-ups", Security = "Security and roles",
        Animations = "Animations", Elements = "Graphic elements", About = "About";

    /// <summary>The Help window's top-level order: the five topics the owner confirmed on 12/7/2026, then the per-element topics
    /// View Designer's Help also has, then About.</summary>
    public static readonly string[] Categories = [GettingStarted, TagBrowser, Popups, Security, Animations, Elements, About];

    /// <summary>The topic files, in reading order.</summary>
    static readonly string[] Files = ["getting-started", "tag-browser", "popups", "security", "animations", "elements"];

    static List<HelpTopic>? _all;
    static readonly object Gate = new();

    public static IReadOnlyList<HelpTopic> All { get { lock (Gate) return _all ??= Load(); } }

    public static HelpTopic? Find(string? id) => id is null ? null : All.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<HelpTopic> InCategory(string category) => All.Where(t => t.Category == category);

    /// <summary>Topics whose title, keywords or text contain every word typed (any order), title matches first.</summary>
    public static List<HelpTopic> Search(string? query)
    {
        var words = (query ?? "").ToLowerInvariant().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [.. All];
        return All.Where(t => words.All(w => t.SearchText.Contains(w, StringComparison.Ordinal)))
            .OrderByDescending(t => words.All(w => t.Title.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    // ---------------------------------------------------------------- loading

    static List<HelpTopic> Load()
    {
        var list = new List<HelpTopic>();
        var asm = typeof(HelpLibrary).Assembly;
        foreach (var f in Files)
        {
            using var s = asm.GetManifestResourceStream("Studio500.View.Help." + f + ".txt") ?? throw new InvalidOperationException("Help file missing: " + f);
            using var r = new StreamReader(s, Encoding.UTF8);
            list.AddRange(Parse(r.ReadToEnd()));
        }
        // About: the same words as Help > About Designer, with the running version.
        var about = new HelpTopic { Id = "about", Category = About, Title = "About the Designer" };
        about.Blocks.Add(new(HelpBlockKind.Paragraph, "Studio 500 HMI Designer is the authoring tool for Studio 500 View projects. Its workflow is modeled on Studio 5000 View Designer: create, bind, Test Run, then Compile Runtime. No Rockwell text or artwork is used."));
        about.Blocks.Add(new(HelpBlockKind.Paragraph, BuildInfo.AboutLine()));
        about.See.Add("gs-overview");
        list.Add(about);
        return list;
    }

    /// <summary>Parses one topic file (public so the tests can feed it text).</summary>
    public static List<HelpTopic> Parse(string text)
    {
        var topics = new List<HelpTopic>();
        HelpTopic? cur = null;
        var para = new StringBuilder();
        int step = 0;
        void Flush()
        {
            if (cur is not null && para.Length > 0) cur.Blocks.Add(new(HelpBlockKind.Paragraph, para.ToString().Trim()));
            para.Clear();
        }
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("=== ", StringComparison.Ordinal))
            {
                Flush();
                var p = line[4..].Split('|', StringSplitOptions.TrimEntries);
                if (p.Length != 3) throw new FormatException("bad topic line: " + line);
                cur = new HelpTopic { Id = p[0], Category = p[1], Title = p[2] };
                topics.Add(cur); step = 0;
                continue;
            }
            if (cur is null) continue;
            if (line.Length == 0) { Flush(); continue; }
            if (line.StartsWith("see:", StringComparison.Ordinal)) { cur.See.AddRange(line[4..].Split(' ', StringSplitOptions.RemoveEmptyEntries)); continue; }
            if (line.StartsWith("keys:", StringComparison.Ordinal)) { cur.Keywords = line[5..].Trim(); continue; }
            if (line.StartsWith("@props ", StringComparison.Ordinal)) { Flush(); AddProps(cur, line[7..].Trim()); continue; }
            if (line.StartsWith("## ", StringComparison.Ordinal)) { Flush(); cur.Blocks.Add(new(HelpBlockKind.SubHeading, line[3..].Trim())); continue; }
            if (line.StartsWith("# ", StringComparison.Ordinal)) { Flush(); cur.Blocks.Add(new(HelpBlockKind.Heading, line[2..].Trim())); step = 0; continue; }
            if (line.StartsWith("- ", StringComparison.Ordinal)) { Flush(); cur.Blocks.Add(new(HelpBlockKind.Bullet, line[2..].Trim())); continue; }
            if (line.StartsWith("> ", StringComparison.Ordinal)) { Flush(); cur.Blocks.Add(new(HelpBlockKind.Note, line[2..].Trim())); continue; }
            if (line.StartsWith('|'))
            {
                Flush();
                var cells = line.Trim('|').Split('|', StringSplitOptions.TrimEntries);
                cur.Blocks.Add(new(HelpBlockKind.TableRow, string.Join(" ", cells), cells));
                continue;
            }
            int dot = line.IndexOf(". ", StringComparison.Ordinal);
            if (dot is > 0 and <= 2 && line[..dot].All(char.IsDigit))
            {
                Flush(); step++;
                cur.Blocks.Add(new(HelpBlockKind.Step, line[(dot + 2)..].Trim(), null, step));
                continue;
            }
            if (para.Length > 0) para.Append(' ');
            para.Append(line.Trim());
        }
        Flush();
        return topics;
    }

    /// <summary>The property reference of one element, from the Properties pane's own schema.</summary>
    static void AddProps(HelpTopic t, string vdType)
    {
        var d = VdObjects.Find(vdType) ?? throw new FormatException("@props: no such element " + vdType);
        foreach (var g in d.Groups)
        {
            t.Blocks.Add(new(HelpBlockKind.SubHeading, g.Name + " group"));
            foreach (var p in g.Props)
            {
                var label = p.SubGroup is null ? p.Name : p.SubGroup + " " + p.Name;
                t.Blocks.Add(new(HelpBlockKind.TableRow, label + " " + HelpProperties.Describe(d, p), [label, HelpProperties.Describe(d, p)]));
            }
            if (g.Name == "Security")
                t.Blocks.Add(new(HelpBlockKind.TableRow, "Required security " + HelpProperties.RequiredSecurity, ["Required security", HelpProperties.RequiredSecurity]));
        }
    }

    // ---------------------------------------------------------------- contextual help

    /// <summary>The topic F1 opens: the page the Designer shows and, on a screen, the selected object.
    /// page: welcome, canvas, station, tags, tagdb, events, screenselect, alarms, states, users, help, whitelist, images.
    /// vdType: the selected object's CommonControl name (Button ...) or null; type: its Studio 500 View type for older elements.</summary>
    public static string TopicFor(string? page, string? vdType = null, string? type = null, string? screenId = null, bool popup = false)
    {
        switch (page)
        {
            case "canvas":
                if (!string.IsNullOrEmpty(vdType) && Find("el-" + vdType) is not null) return "el-" + vdType;
                if (!string.IsNullOrEmpty(type)) return "el-classic";
                if (popup && string.Equals(screenId, SecurityPopups.PinId, StringComparison.OrdinalIgnoreCase)) return "pu-pin";
                if (popup && string.Equals(screenId, SecurityPopups.ConfirmId, StringComparison.OrdinalIgnoreCase)) return "pu-confirm";
                return popup ? "pu-overview" : "gs-screens";
            case "tags": return "tb-overview";
            case "tagdb": return "tb-tagdb";
            case "whitelist": return "sec-never";
            case "users": return "sec-users";
            case "events": return "gs-events";
            case "screenselect": return "gs-screens";
            case "station": return "gs-station";
            case "images": return "el-classic";
            case "help": return "gs-screens";
            case "alarms": return "gs-overview";
            default: return "gs-overview";
        }
    }

    // ---------------------------------------------------------------- self check

    /// <summary>Problems in the help itself (empty = fine): duplicate ids, unknown categories, broken links, empty topics, an
    /// em dash, a web link (the help must work offline), a property with no description, and an element with no topic.</summary>
    public static List<string> Problems()
    {
        var p = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in All)
        {
            if (!ids.Add(t.Id)) p.Add("duplicate topic id " + t.Id);
            if (!Categories.Contains(t.Category)) p.Add($"{t.Id}: unknown category {t.Category}");
            if (t.Blocks.Count == 0) p.Add($"{t.Id}: empty topic");
            foreach (var s in t.See) if (Find(s) is null) p.Add($"{t.Id}: see-also {s} does not exist");
            var all = t.PlainText();
            if (all.Contains('\u2014') || all.Contains('\u2013')) p.Add($"{t.Id}: contains a dash character that is not a hyphen");
            if (all.Contains("http://", StringComparison.OrdinalIgnoreCase) || all.Contains("https://", StringComparison.OrdinalIgnoreCase) || all.Contains("www.", StringComparison.OrdinalIgnoreCase))
                p.Add($"{t.Id}: contains a web address (Help must work offline)");
        }
        foreach (var d in VdObjects.All)
        {
            if (Find("el-" + d.VdType) is null) p.Add($"no help topic for element {d.VdType}");
            foreach (var g in d.Groups)
                foreach (var pr in g.Props)
                    if (!HelpProperties.Has(d, pr)) p.Add($"{d.VdType}.{pr.Name}: no property description");
        }
        return p;
    }
}
