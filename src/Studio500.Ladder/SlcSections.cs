// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section-preserving .SLC save. A file is cut at the lines RSLogix starts a section with: LADDER n, % Rung: n %,
// DATA x, FORCE x (the text before the first one is the header + PROJECT block). Right after load the writer's own
// output is cut the same way and each section's fingerprint kept. On save, a section whose fingerprint has not changed
// is written exactly as it was in the file (formatting such as I:0.0/15, 0X0200 timer words, empty comment blocks),
// so a file with no edits saves byte-identical; an edited section is written by the writer. Sections only in the file
// and not modeled (none known after FORCE parsing) are kept in place.
using System.Text;

namespace Studio500.Ladder;

public static class SlcSections
{
    /// <summary>Cut text into (key, text) sections; keys are unique (rung keys include their LADDER).</summary>
    public static List<(string Key, string Text)> Split(string text)
    {
        var res = new List<(string, string)>();
        string key = "HEAD"; string ladder = ""; var sb = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            int nl = text.IndexOf('\n', i);
            int end = nl < 0 ? text.Length : nl + 1;
            var line = text[i..end];
            var t = line.TrimEnd('\r', '\n', ' ');
            string? nk = null;
            if (t.StartsWith("LADDER ", StringComparison.Ordinal)) { ladder = t; nk = t; }
            else if (t.StartsWith("% Rung: ", StringComparison.Ordinal) && t.EndsWith(" %", StringComparison.Ordinal)) nk = ladder + "|" + t;
            else if (t.StartsWith("DATA ", StringComparison.Ordinal) || t.StartsWith("FORCE ", StringComparison.Ordinal)) { nk = t; ladder = ""; }
            if (nk is not null)
            {
                res.Add((key, sb.ToString()));
                sb.Clear(); key = nk;
            }
            sb.Append(line);
            i = end;
        }
        res.Add((key, sb.ToString()));
        // Duplicate keys (should not happen) get a suffix so they stay distinct.
        var seen = new Dictionary<string, int>();
        for (int k = 0; k < res.Count; k++)
        {
            var (kk, tt) = res[k];
            if (seen.TryGetValue(kk, out var n)) { seen[kk] = n + 1; res[k] = (kk + "#" + (n + 1), tt); } else seen[kk] = 0;
        }
        return res;
    }

    /// <summary>Fingerprint per section of generated text, plus the model facts the text alone may not carry (rung comments).</summary>
    public static Dictionary<string, string> Fingerprints(LadderProgram p, string generated)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, t) in Split(generated))
        {
            string extra = "";
            int bar = k.IndexOf('|');
            if (bar > 0 && int.TryParse(k[7..bar], out var fn))
            {
                var rk = k[(bar + 1)..].Replace("% Rung: ", "").Replace(" %", "");
                if (int.TryParse(rk, out var rn))
                {
                    var r = p.FindFile(fn)?.Rungs.FirstOrDefault(x => x.Number == rn);
                    extra = "\u0001" + (r?.Comment ?? "") + "\u0001" + (r?.Title ?? "");
                }
            }
            d[k] = t + extra;
        }
        return d;
    }

    public static string Merge(LadderProgram p, string original, Dictionary<string, string> loadFp, string generated)
    {
        var orig = Split(original);
        var origText = orig.ToDictionary(o => o.Key, o => o.Text, StringComparer.Ordinal);
        var nowFp = Fingerprints(p, generated);
        var sb = new StringBuilder();
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        // original-only sections (not produced by the writer at load) that follow a given key in the file
        var follow = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        string? anchor = null;
        foreach (var (k, _) in orig)
        {
            if (loadFp.ContainsKey(k)) { anchor = k; continue; }
            var a = anchor ?? "";
            if (!follow.TryGetValue(a, out var l)) follow[a] = l = new List<string>();
            l.Add(k);
        }
        if (follow.TryGetValue("", out var lead)) foreach (var k in lead) sb.Append(origText[k]);
        foreach (var (k, t) in Split(generated))
        {
            bool same = origText.ContainsKey(k) && loadFp.TryGetValue(k, out var a) && nowFp.TryGetValue(k, out var b) && a == b;
            sb.Append(same ? origText[k] : t);
            if (follow.TryGetValue(k, out var extra)) foreach (var x in extra) sb.Append(origText[x]);
        }
        return sb.ToString();
    }
}
