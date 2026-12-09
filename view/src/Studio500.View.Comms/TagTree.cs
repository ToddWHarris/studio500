namespace Studio500.View.Comms;

/// <summary>
/// 0.4.15 (about, voice call; wireframe tag-browser-wireframe-20261205): the Tags page as a
/// three-level browser instead of one flat, text-sorted list. Level 1: data files (O, I, S, B3, T4, C5, N7, F8, ...) with a
/// word count. Level 2: the words of a file (B3:0, B3:1, ...). Level 3: the bits or sub-elements of a word (B3:0/0 to
/// B3:0/15, T4:3.PRE, T4:3/DN). Everything is sorted by number, not text (B3:0/2 before B3:0/10). Addresses on the
/// project never-write list are flagged. Layout follows View Designer's Tag Browser (controller, then folders, then
/// members); it has no EBPro basis.
/// </summary>
public static class TagTree
{
    public sealed class Node
    {
        public required string Key { get; init; }
        public required string Label { get; init; }
        public TagDef? Tag { get; set; }
        public bool NeverWrite { get; set; }
        public List<Node> Children { get; } = [];
        /// <summary>Sort key within the parent.</summary>
        public (int, int, int, int) Order { get; init; }
    }

    public sealed class FileNode
    {
        public required string File { get; init; }
        public required string Title { get; init; }
        public List<Node> Words { get; } = [];
        public int WordCount => Words.Count;
        public int TagCount => Words.Sum(w => (w.Tag is null ? 0 : 1) + w.Children.Count(c => c.Tag is not null));
        public (int, int) Order { get; init; }
    }

    /// <summary>Data file order as RSLogix 500 lists them: O0, I1, S2, B3, T4, C5, R6, N7, F8, then L and ST.</summary>
    static readonly string Letters = "OISBTCRNFL$";

    public static string FileTitle(char letter) => letter switch
    {
        'O' => "Output", 'I' => "Input", 'S' => "Status", 'B' => "Binary", 'T' => "Timer", 'C' => "Counter", 'R' => "Control",
        'N' => "Integer", 'F' => "Float", 'L' => "Long", '$' => "String", _ => "",
    };

    public static string FileKey(SlcAddress a) => a.IsIo || a.Letter == 'S' ? a.Letter.ToString() : a.FilePrefix + a.File;

    /// <summary>The Level 2 word an address belongs to: B3:0/5 -> B3:0, T4:3.PRE -> T4:3, I:0.1/0 -> I:0.1, N7:10 -> N7:10.</summary>
    public static string WordKey(SlcAddress a)
    {
        if (a.IsIo) return $"{a.Letter}:{a.Element}.{a.Sub}";
        if (a.Letter == 'S') return $"S:{a.Element}";
        return $"{a.FilePrefix}{a.File}:{a.Element}";
    }

    static string ChildLabel(SlcAddress a, string word)
    {
        var c = a.Canonical;
        return c.Length > word.Length && c.StartsWith(word, StringComparison.OrdinalIgnoreCase) ? c[word.Length..] : c;
    }

    /// <summary>Builds the tree from tags.json rows. Rows whose address does not parse go in a last "Other" file, as is.</summary>
    public static List<FileNode> Build(IEnumerable<TagDef> tags, StationFile? station)
    {
        var files = new Dictionary<string, FileNode>(StringComparer.OrdinalIgnoreCase);
        var words = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tags)
        {
            SlcAddress a;
            try { a = SlcAddress.Parse(t.Address); }
            catch
            {
                if (!files.TryGetValue("?", out var of)) files["?"] = of = new FileNode { File = "Other", Title = "unparsed", Order = (99, 0) };
                of.Words.Add(new Node { Key = t.Address, Label = t.Address, Tag = t, Order = (of.Words.Count, 0, 0, 0) });
                continue;
            }
            var fk = FileKey(a);
            if (!files.TryGetValue(fk, out var f))
            {
                int li = Letters.IndexOf(a.Letter);
                files[fk] = f = new FileNode { File = fk, Title = FileTitle(a.Letter), Order = (li < 0 ? 50 : li, a.IsIo || a.Letter == 'S' ? 0 : a.File) };
            }
            var wk = WordKey(a);
            if (!words.TryGetValue(wk, out var w))
            {
                words[wk] = w = new Node { Key = wk, Label = wk, Order = (a.Element, a.IsIo ? a.Sub : 0, 0, 0) };
                f.Words.Add(w);
            }
            bool nw = HardWriteGuard.IsNeverWrite(station, a.Canonical);
            bool isWordItself = !a.IsBit && (a.IsIo || a.Sub <= 0 || a.Letter == 'S');
            if (isWordItself && string.Equals(a.Canonical, wk, StringComparison.OrdinalIgnoreCase))
            {
                w.Tag = t; w.NeverWrite = nw;
            }
            else
            {
                // bits by number; T/C/R sub-elements (.PRE 1, .ACC 2) after the status bits of the control word
                int bit = a.IsBit ? a.Bit : -1;
                var order = a.IsBit && a.Sub <= 0 ? (0, bit, 0, 0) : a.IsBit ? (1 + a.Sub, bit, 0, 0) : (1 + a.Sub, -1, 0, 0);
                w.Children.Add(new Node { Key = a.Canonical, Label = ChildLabel(a, wk), Tag = t, NeverWrite = nw, Order = order });
            }
        }
        foreach (var f in files.Values)
        {
            f.Words.Sort((x, y) => x.Order.CompareTo(y.Order));
            foreach (var w in f.Words) w.Children.Sort((x, y) => x.Order.CompareTo(y.Order));
        }
        return files.Values.OrderBy(f => f.Order).ToList();
    }

    /// <summary>Plain text of the tree (tests and the checklist): file, word count, tag count, then indented words and bits.</summary>
    public static string Dump(List<FileNode> files, bool withBits = true)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var f in files)
        {
            sb.Append(f.File).Append(' ').Append(f.WordCount).Append(" words ").Append(f.TagCount).Append(" tags\n");
            if (!withBits) continue;
            foreach (var w in f.Words)
            {
                sb.Append("  ").Append(w.Key).Append(w.NeverWrite ? " NEVER-WRITE" : "").Append('\n');
                foreach (var c in w.Children) sb.Append("    ").Append(c.Key).Append(c.NeverWrite ? " NEVER-WRITE" : "").Append('\n');
            }
        }
        return sb.ToString();
    }
}
