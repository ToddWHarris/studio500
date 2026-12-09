// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.12.2 / Verify 1.2.14: ladder right-click on an I/O bit shows
// Force On / Force Off / Remove Force (same guarded path as the Force Table). Chrome does not
// show "Forces Disabled" when S2:1 is 0x26 (none installed); 0x66 shows Forces Installed and
// Forces Enabled from bits 6 and 5 (frames.md).
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

static class OperandForceMenuChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel)
        {
            var p = Path.Combine(root, "src", rel);
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }

        Info("operand force menu and S2:1 chrome (1 Dec 2026 frames.md 0x26 / 0x66)");
        C("LogicRevision.Version is 1.12.2 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.12.2"));
        C("VerifyRevision.Version is 1.2.14 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Ladder.Verify/VerifyRevision.cs"), "1.2.14"));

        // Captured S2:1 values from frames.md (the owner's RSLogix session).
        var none = PlcForces.Flags(0x26);
        var inst = PlcForces.Flags(0x66);
        C("S2:1 0x26 is none installed (bit 6 clear) and bit 5 set (FRN 9 always enabled)",
            !none.Installed && none.Enabled);
        C("S2:1 0x66 is installed (bit 6 set) and enabled (bit 5 set)",
            inst.Installed && inst.Enabled);

        var chrome26 = ForceTable.ChromeTexts(none.Enabled, none.Installed);
        var chrome66 = ForceTable.ChromeTexts(inst.Enabled, inst.Installed);
        var chromeOff = ForceTable.ChromeTexts(false, true);
        C("0x26 chrome is No Forces and does not include Forces Disabled or Forces Enabled",
            chrome26.InstalledText == "No Forces" && chrome26.EnabledText is null
            && !ForceTable.FormatReadout(chrome26.InstalledText, chrome26.EnabledText).Contains("Forces Disabled", StringComparison.Ordinal)
            && !ForceTable.FormatReadout(chrome26.InstalledText, chrome26.EnabledText).Contains("Forces Enabled", StringComparison.Ordinal),
            ForceTable.FormatReadout(chrome26.InstalledText, chrome26.EnabledText));
        C("0x66 chrome is Forces Installed / Forces Enabled (RSLogix order when forces are present)",
            chrome66.InstalledText == "Forces Installed" && chrome66.EnabledText == "Forces Enabled"
            && ForceTable.FormatReadout(chrome66.InstalledText, chrome66.EnabledText) == "Forces Installed / Forces Enabled");
        C("installed and bit 5 clear shows Forces Disabled only with Forces Installed",
            chromeOff.InstalledText == "Forces Installed" && chromeOff.EnabledText == "Forces Disabled");
        C("StatusLine for 0x26 is 'Online. No Forces' (no Forces Disabled)",
            ForceTable.StatusLine(none.Enabled, none.Installed, true) == "Online. No Forces",
            ForceTable.StatusLine(none.Enabled, none.Installed, true));
        C("StatusLine for 0x66 is 'Online. Forces Installed / Forces Enabled'",
            ForceTable.StatusLine(inst.Enabled, inst.Installed, true) == "Online. Forces Installed / Forces Enabled",
            ForceTable.StatusLine(inst.Enabled, inst.Installed, true));

        var chrome = Src("Studio500.Desktop/EditorChrome.cs");
        C("EditorChrome live bar uses ForcesInstalled and ForcesEnabled (bit 6 then bit 5), not EnabledReadout of Installed",
            chrome.Contains("ApplyForceChrome(live.ForcesInstalled == true, live.ForcesEnabled)", StringComparison.Ordinal)
            && !ContainsLiveEnabledReadout(chrome));
        C("EditorChrome hides the Enabled/Disabled box when that text is omitted",
            chrome.Contains("_forcesEnBox.IsVisible = en is not null", StringComparison.Ordinal));
        C("EditorChrome paints Forces Installed and Forces Enabled green (RSLogix capture notes)",
            chrome.Contains("RSLogix capture notes: \"Forces Installed\" and \"Forces Enabled\" are green", StringComparison.Ordinal)
            && chrome.Contains("_forcesFrame.Background = GreenBox", StringComparison.Ordinal)
            && chrome.Contains("_forcesEnBox.Background = GreenBox", StringComparison.Ordinal));

        var table = Src("Studio500.Desktop/DataWindows.cs");
        C("Force Table status uses ChromeTexts with live ForcesEnabled, not EnabledReadout of Installed",
            table.Contains("ForceTable.ChromeTexts(installed ? EnabledNow() : null, installed)", StringComparison.Ordinal)
            && table.Contains("return l.ForcesEnabled", StringComparison.Ordinal));

        // Layout: a right-click on the bit number or word address of OTE O:0/4 and XIC I:0/0
        // must hit a non-description operand region (the 1.12.1 bug marked those as IsDescription
        // and RaiseContext opened the rung menu, which has no force items).
        var els = SlcFormat.ParseRungText("SOR XIC I:0/0 OTE O:0/4 EOR");
        var p = BlankProgram.Create("ML1100", "FORCEMENU");
        var file = p.Files.First(f => f.Number == 2);
        file.Rungs.Clear();
        file.Rungs.Add(new Rung(0, els));
        var drawing = new LadderLayout(LadderLayout.ModelLookup(p)).Rung(0, els, p);
        foreach (var addr in new[] { "I:0/0", "O:0/4" })
            CheckOperandHits(C, drawing, addr);

        var view = Src("Studio500.Desktop/LadderView.cs");
        C("RaiseContext opens the operand menu for a direct I/O bit even if the hit was classified as description",
            view.Contains("(!isDoc || IsDirectIoBit(addr))", StringComparison.Ordinal)
            && view.Contains("ForceTable.IoBit(SlcFormat.ParseOperand(addr))", StringComparison.Ordinal));
        var menu = Src("Studio500.Desktop/MainWindow.RungMenu.cs");
        var forces = Src("Studio500.Desktop/MainWindow.Forces.cs");
        C("operand menu still adds Force On / Force Off / Remove Force via ForceMenuItems",
            menu.Contains("var forceItems = ForceMenuItems(addr).ToList();", StringComparison.Ordinal)
            && forces.Contains("ForceTable.MenuForceOn", StringComparison.Ordinal)
            && forces.Contains("ForceTable.MenuForceOff", StringComparison.Ordinal)
            && forces.Contains("ForceTable.MenuRemoveForce", StringComparison.Ordinal));
        C("ForceFromLadder online uses ForceOnline (Engineer, caution, Cancel sends nothing, write log)",
            forces.Contains("if (!await _writes.ForceOnline(this, _monitor, b.Io, b.Slot, b.Word, b.Bit, typed)) return;", StringComparison.Ordinal));
        C("offline ForceMenuItems still adds the three items (shown; the current no-op is greyed, not absent)",
            forces.Contains("IsEnabled = v == '.' ? now != '.' : now != v", StringComparison.Ordinal)
            && forces.Contains("foreach (var (text, v) in new[] { (ForceTable.MenuForceOn, '1'), (ForceTable.MenuForceOff, '0'), (ForceTable.MenuRemoveForce, '.') })", StringComparison.Ordinal));
        C("layout no longer marks the contact/coil bit-number hit as IsDescription",
            Src("Studio500.Ladder/LadderLayout.cs").Contains("d.Hits.Add(new HitRegion(it.Model, it.Owner, x, y + 12, w, Math.Max(8, dn - 12)) { Address = firstAddr });", StringComparison.Ordinal)
            && !Src("Studio500.Ladder/LadderLayout.cs").Contains("d.Hits.Add(new HitRegion(it.Model, it.Owner, x, y + 12, w, Math.Max(8, dn - 12)) { Address = firstAddr, IsDescription = true });", StringComparison.Ordinal));
    }

    static bool ContainsLiveEnabledReadout(string chrome)
    {
        // The live online path must not feed ForcesInstalled into EnabledReadout.
        int i = chrome.IndexOf("if (live is { Online: true })", StringComparison.Ordinal);
        int j = i < 0 ? -1 : chrome.IndexOf("return;", i, StringComparison.Ordinal);
        if (i < 0 || j < i) return true;
        return chrome[i..j].Contains("EnabledReadout", StringComparison.Ordinal);
    }

    static void CheckOperandHits(Action<string, bool, string?> C, RungDrawing d, string addr)
    {
        var hits = d.Hits.Where(h => h.Address == addr).ToList();
        C($"layout has address hits for {addr}", hits.Count > 0, "count=" + hits.Count);
        if (hits.Count == 0) return;
        var body = hits.Where(h => !h.IsDescription).OrderByDescending(h => h.W * h.H).FirstOrDefault();
        C($"layout has a non-description operand hit for {addr}", body is not null, "");
        if (body is null) return;
        double mid = body.Y + body.H / 2;
        bool ClickIsOperand(HitRegion h)
        {
            var first = FirstHit(d, h.X + h.W / 2, h.Y + h.H / 2);
            return first is not null && first.Address == addr && !first.IsDescription;
        }
        var below = hits.Where(h => h.Y + h.H / 2 >= mid).ToList();
        var above = hits.Where(h => h.Y + h.H / 2 < mid && h.Y + h.H > body.Y).ToList();
        C($"a click on the bit-number region of {addr} is an operand hit (not description)",
            below.Any(ClickIsOperand), "below=" + below.Count);
        C($"a click on the word-address region of {addr} is an operand hit (not description)",
            above.Any(ClickIsOperand) || ClickIsOperand(body), "above=" + above.Count);
    }

    static HitRegion? FirstHit(RungDrawing d, double x, double y)
        => d.Hits.FirstOrDefault(h => x >= h.X && x <= h.X + h.W && y >= h.Y && y <= h.Y + h.H);
}
