// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix 500 documentation field limits, one named constant per field type. Every number is cited
// from the reference library (Getting Results Guide LG500-GR002J-EN-E, Sept 2018, pp. 47-48, and the
// RSLogix 500 help on the box) or from the owner's real exports / bench, labelled as such. Where the help
// gives "64K" without an exact integer, the constant is easy to change and is listed as an open question.
using System.Text;

namespace Studio500.Ladder;

/// <summary>Hard limits for documentation fields. Edits cannot go past these. Imported over-limit text
/// is kept as-is (never silently cut), flagged in the program notes, and warned on Export.</summary>
public static class DocFieldLimits
{
    // Address description: five lines, 20 ASCII characters per line (not a 20-character total).
    // Help 199387 "Project documentation": "Address descriptions can be up to five lines and consist of
    // 20 ASCII characters per line." Default line length 20; Preferences can set 10 or 15 for AI/APS
    // (help 199387 and 215081 "System Preferences dialog box properties").
    // GR002J pp. 47-48, .EAS fields 4-8: "20 characters" each, "Description line 1" through "Description line 5".
    // the owner bench, 25 Nov 2026, Overwrite import of a copy: B3:0/0 description "LOGIC EXPORT TEST ADDR DESC"
    // (27 characters, all in one .EAS field) displayed as "LOGIC EXPORT TEST AD" (20 characters) on LAD 3
    // rung 65. Confirms 20 is per description line, not the total across lines.
    public const int AddressDescriptionLines = 5;
    public const int AddressDescriptionLineMax = 20;

    // Symbol: 20 characters. Help 199390 / address-symbol editor: "Symbols can be up to 20 alphanumeric
    // characters. Spaces are not allowed. Letters are displayed as all caps." Help 215081: default 20;
    // AI 15; APS 10. GR002J p. 47 field 3: "20 characters", "Symbol".
    public const int SymbolMax = 20;

    // Instruction comments: five lines, 20 ASCII characters per line.
    // Help 199403 "Add New Instruction Comment Record dialog box": "Instruction Comments can consist of
    // up to five lines, with up to 20 ASCII characters per line." GR002J p. 48, .EIC fields 3-7: 20 each.
    // Help 215081: the same Preferences line-length (default 20, or 10 / 15 for AI/APS). One help topic
    // (Instruction Comments editor properties) says "five lines, with 10 characters per line" when that
    // preference is 10. Logic uses the RSLogix 500 default of 20 (RS500 ASCII format).
    public const int InstructionCommentLines = 5;
    public const int InstructionCommentLineMax = 20;

    // Page titles: 80 ASCII characters. Help 199387: "The database supports Page Titles up to 80 ASCII
    // characters in length." Help 208599 "Add New Rung/Page Title Record dialog box properties":
    // "Click in this field and type a page title up to 80 ASCII characters in length." Help 209167:
    // "Page Titles can be up to 80 ASCII characters." GR002J p. 48 field 2 lists Maximum Length as "--"
    // (no number in the ASCII table); the help is the source for 80.
    public const int PageTitleMax = 80;

    // Rung comments (rung descriptions): a different limit than the other fields.
    // Help 208599: "Rung Descriptions (sometimes called Rung Comments) can be up to 64K characters long.
    // You may want to press Enter to limit the width of your description."
    // Help 209167: "Rung Comments can be up to 64K characters long."
    // GR002J p. 48 field 3 says "20 characters" / "Rung description". That is not the editor or import
    // limit: the owner's bench (25 Nov 2026, Overwrite import on a .RSS copy) showed LAD 3 rung 66
    // "LOGIC EXPORT TEST RUNG COMMENT" (30 characters) in full. Real .ERP files also have single-field
    // comments of 23 characters and a longer continued comment (a station LAD 2 rung 0).
    // The help does not say whether "64K" is 65535 or 65536. OPEN QUESTION for the owner. This named
    // constant is the edit cap; change it in this one place if the owner confirms the exact integer.
    public const int RungCommentMaxChars = 65535;

    // Symbol group name: 20; description: 80. Help 208843 "Create New Symbol Group dialog box properties":
    // "Symbol group names can be up to 20 alphanumeric characters." "Descriptions can be up to 80
    // alphanumeric characters." GR002J p. 48, .ESG fields 1 and 2: 20 and 80.
    public const int SymbolGroupNameMax = 20;
    public const int SymbolGroupDescriptionMax = 80;

    // Program file name: 10 characters. Help 209022 "Create Program File dialog box properties":
    // "Name: Use any alphanumeric combination up to 10 characters in length."
    // Help 215096 "Rename a program file": "Enter the new name, up to 10 alpha-numeric characters."
    // Help 203229 "Program file properties": "Program file name, up 10 alphanumeric characters."
    // .NAM layout (learned from the 8 exports, not in the help): 11-byte NUL-padded records, names
    // up to 10 characters. Observed maximum in those files: 10.
    // Program file description: 50 characters (help 209022, 203229).
    public const int ProgramFileNameMax = 10;
    public const int ProgramFileDescriptionMax = 50;

    // Data file name and description: same 10 / 50 (help 209093 "Data File Properties dialog box").
    public const int DataFileNameMax = 10;
    public const int DataFileDescriptionMax = 50;

    // Other .EAS ASCII field maxima (GR002J pp. 47-48), flagged on import/export if over:
    // field 1 address 39, field 9 device code 12, fields 10-11 device description above/below 9,
    // field 13 symbol group name 20. Not separately editable in Logic except the group name on the row.
    public const int EasAddressMax = 39;
    public const int EasDeviceCodeMax = 12;
    public const int EasDeviceDescriptionMax = 9;

    /// <summary>MaxLength for a text box: the documented cap, or the current (imported) length if it is already over,
    /// so over-limit imported text is shown in full and cannot grow.</summary>
    public static int EditorMaxLength(int limit, string? current) => Math.Max(limit, (current ?? "").Length);

    /// <summary>Stop typing or pasting past the limit. If <paramref name="current"/> is already over (imported),
    /// it may be shortened but not lengthened. Otherwise the proposed text is cut at <paramref name="limit"/>.</summary>
    public static string StopAtLimit(int limit, string? current, string? proposed)
    {
        current ??= "";
        proposed ??= "";
        if (current.Length > limit)
            return proposed.Length <= current.Length ? proposed : current;
        return proposed.Length <= limit ? proposed : proposed[..limit];
    }

    /// <summary>Apply StopAtLimit per description or instruction-comment line, and drop lines past the line count.
    /// Imported lines that are already over are kept (not cut) until the user shortens them; extra lines already
    /// present are kept but no new ones can be added.</summary>
    public static List<string> StopDescriptionAtLimit(IReadOnlyList<string> current, IReadOnlyList<string> proposed,
        int lineCount = AddressDescriptionLines, int lineMax = AddressDescriptionLineMax)
    {
        int capLines = Math.Max(lineCount, current.Count);
        var o = new List<string>();
        for (int i = 0; i < proposed.Count && i < capLines; i++)
        {
            var cur = i < current.Count ? current[i] : "";
            o.Add(StopAtLimit(lineMax, cur, proposed[i]));
        }
        return o;
    }

    /// <summary>Whether a field is over its documented maximum.</summary>
    public static bool Over(string? text, int limit) => (text ?? "").Length > limit;

    public sealed record Flag(string Kind, string Where, int Length, int Limit, string Citation, string Sample);

    /// <summary>Every over-limit documentation field in the open program (imported or otherwise).
    /// The text itself is not modified.</summary>
    public static List<Flag> FindOverLimit(LadderProgram p)
    {
        var o = new List<Flag>();
        void Add(string kind, string where, string? text, int limit, string citation)
        {
            text ??= "";
            if (text.Length > limit)
                o.Add(new Flag(kind, where, text.Length, limit, citation, text.Length <= 40 ? text : text[..40] + "..."));
        }

        foreach (var kv in p.Docs.Symbols)
            Add("symbol", kv.Key, kv.Value, SymbolMax, "help 199390, 215081; Getting Results Guide LG500-GR002J p. 47 field 3");

        foreach (var kv in p.Docs.Descriptions)
        {
            if (kv.Value.Count > AddressDescriptionLines)
                o.Add(new Flag("address description", kv.Key, kv.Value.Count, AddressDescriptionLines,
                    "help 199387 (five lines); Getting Results Guide LG500-GR002J pp. 47-48 fields 4-8",
                    kv.Value.Count + " lines"));
            for (int i = 0; i < kv.Value.Count; i++)
                Add("address description line " + (i + 1), kv.Key, kv.Value[i], AddressDescriptionLineMax,
                    "help 199387 (20 ASCII characters per line); Getting Results Guide LG500-GR002J pp. 47-48; the owner bench 25 Nov 2026 Overwrite import, B3:0/0 truncated to 20");
        }

        if (p.Docs.EasFields.Count > 0)
        {
            foreach (var kv in p.Docs.EasFields)
            {
                var r = kv.Value;
                string G(int i) => i < r.Count ? r[i] : "";
                Add("EAS address", kv.Key, G(0), EasAddressMax, "Getting Results Guide LG500-GR002J p. 47 field 1");
                Add("EAS device code", kv.Key, G(8), EasDeviceCodeMax, "Getting Results Guide LG500-GR002J p. 47 field 9");
                Add("EAS device description above", kv.Key, G(9), EasDeviceDescriptionMax, "Getting Results Guide LG500-GR002J p. 47 field 10");
                Add("EAS device description below", kv.Key, G(10), EasDeviceDescriptionMax, "Getting Results Guide LG500-GR002J p. 47 field 11");
                Add("EAS symbol group name", kv.Key, G(12), SymbolGroupNameMax, "Getting Results Guide LG500-GR002J p. 47 field 13");
            }
        }

        foreach (var (addr, typ, lines) in DocDatabase.InstructionComments(p.Docs))
        {
            var where = addr + " " + typ;
            if (lines.Length > InstructionCommentLines)
                o.Add(new Flag("instruction comment", where, lines.Length, InstructionCommentLines,
                    "help 199403; Getting Results Guide LG500-GR002J p. 48", lines.Length + " lines"));
            for (int i = 0; i < lines.Length; i++)
                Add("instruction comment line " + (i + 1), where, lines[i], InstructionCommentLineMax,
                    "help 199403; Getting Results Guide LG500-GR002J p. 48 fields 3-7");
        }

        foreach (var (name, desc) in DocDatabase.SymbolGroups(p.Docs))
        {
            Add("symbol group name", name, name, SymbolGroupNameMax, "help 208843; Getting Results Guide LG500-GR002J p. 48 field 1");
            Add("symbol group description", name, desc, SymbolGroupDescriptionMax, "help 208843; Getting Results Guide LG500-GR002J p. 48 field 2");
        }

        foreach (var rec in DocDatabase.PageTitlesAndRungDescriptions(p.Docs))
        {
            Add("page title", rec.Id, rec.Title, PageTitleMax, "help 199387, 208599, 209167 (80 ASCII characters)");
            Add("rung comment", rec.Id, rec.Description, RungCommentMaxChars,
                "help 208599, 209167 (up to 64K characters); exact integer of 64K is an open question, constant RungCommentMaxChars");
        }

        foreach (var file in p.Files)
            foreach (var r in file.Rungs)
            {
                var where = "LAD " + file.Number + " rung " + r.Number;
                Add("page title", where, r.Title, PageTitleMax, "help 199387, 208599, 209167 (80 ASCII characters)");
                Add("rung comment", where, r.Comment, RungCommentMaxChars,
                    "help 208599, 209167 (up to 64K characters); exact integer of 64K is an open question, constant RungCommentMaxChars");
            }

        if (p.Docs.Database.TryGetValue(DocDbKind.Nam, out var nam) && nam.Parsed)
        {
            for (int i = 0; i < nam.NamNames.Count; i++)
                Add("program file name", "file " + i, nam.NamNames[i], ProgramFileNameMax,
                    "help 209022, 215096, 203229 (10 characters); .NAM 11-byte records in the owner's 8-station exports");
        }

        foreach (var file in p.Files)
        {
            var nm = ProgramFileProperties.Name(p, file.Number);
            Add("program file name", "LAD " + file.Number, nm, ProgramFileNameMax, "help 209022, 215096, 203229");
            Add("program file description", "LAD " + file.Number, ProgramFileProperties.Get(p, file.Number).Description,
                ProgramFileDescriptionMax, "help 209022, 203229 (50 characters)");
        }

        foreach (var kv in p.Docs.DataFileComments)
            Add("data file name", "file " + kv.Key, kv.Value, DataFileNameMax, "help 209093 (10 characters)");
        foreach (var kv in p.DataFileAttributes)
            Add("data file description", "file " + kv.Key, kv.Value.Description, DataFileDescriptionMax, "help 209093 (50 characters)");

        return o;
    }

    /// <summary>Program-note lines for over-limit fields. neverMentions cutting the text.</summary>
    public static List<string> Notes(IEnumerable<Flag> flags, string when)
    {
        var o = new List<string>();
        foreach (var f in flags)
        {
            var sb = new StringBuilder();
            sb.Append("Documentation over-limit (").Append(when).Append(", not cut): ");
            sb.Append(f.Kind).Append(" at ").Append(f.Where).Append(" is ").Append(f.Length);
            sb.Append(" characters; the documented maximum is ").Append(f.Limit);
            sb.Append(" (").Append(f.Citation).Append(").");
            o.Add(sb.ToString());
        }
        return o;
    }

    public static List<string> ImportNotes(LadderProgram p) =>
        Notes(FindOverLimit(p), "kept as imported");

    public static List<string> ExportNotes(LadderProgram p) =>
        Notes(FindOverLimit(p), "written as-is");
}
