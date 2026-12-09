// Copyright (c) Bartlow Enterprises. All rights reserved.
// Builds a modest PCCC 0xA2 read plan from a ladder program. Never writes.
// Counts are exact file lengths so a one-word N7 is not requested as a 10-word block
// (that returns ErrorRemoteErr on BENCH_R0). Shared by the editor monitor and Verify.
namespace Studio500.Ladder;

public static class OnlinePollPlan
{
    /// <summary>One 0xA2 read: store Count words into LiveTable file Key at DestIndex.</summary>
    public sealed record Item(string Key, string LibName, int DestIndex, int Count, bool Record);

    public static List<Item> For(LadderProgram program)
    {
        var items = new List<Item>();
        var have = new HashSet<(string Key, int Index)>();

        void Add(string key, string lib, int dest, int count, bool record)
        {
            if (count < 1) return;
            bool anyNew = false;
            for (int i = 0; i < count; i++)
            {
                if (have.Add((key, dest + i))) anyNew = true;
            }
            if (!anyNew) return;
            items.Add(new Item(key, lib, dest, count, record));
        }

        foreach (var df in program.Data.Values)
        {
            if (df.Words.Count == 0) continue;
            int per = df.WordsPerElement <= 0 ? 1 : df.WordsPerElement;
            if (df.TypeName is "T" or "C" or "R")
            {
                for (int e = 0; e < df.ElementCount; e++)
                    Add(df.Key, $"{df.TypeName}{df.FileNumber}:{e}", e * per, per, true);
            }
            else if (df.TypeName is "F" or "L")
            {
                for (int e = 0; e < df.ElementCount; e++)
                    Add(df.Key, $"{df.TypeName}{df.FileNumber}:{e}", e * 2, 2, true);
            }
            else if (df.TypeName is "I" or "O")
            {
                for (int w = 0; w < df.Words.Count; w++)
                    Add(df.Key, $"{df.TypeName}:0.{w}", w, 1, false);
            }
            else if (df.TypeName == "S")
            {
                // One block of the whole status file (at least the 66 words the S2 STATUS window
                // decodes, 1766-RM001J Table 209). If the PLC refuses the block, the monitor
                // falls back to 16-word chunks and then to S:1, S:6 and S:15.
                Add(df.Key, "S2:0", 0, Math.Max(df.Words.Count, StatusFile.WordCount), false);
            }
            else if (df.TypeName == "ST")
            {
                for (int e = 0; e < df.ElementCount; e++)
                    Add(df.Key, $"ST{df.FileNumber}:{e}", e * per, per, true);
            }
            else
            {
                // B, N, A, and other word files: one block of exactly Words.Count.
                // N7 on BENCH_R0 is one word; never pad this count up.
                Add(df.Key, $"{df.TypeName}{df.FileNumber}:0", 0, df.Words.Count, false);
            }
        }

        // An .SLC export carries no S2 DATA section, but the S2 STATUS window and the chrome
        // still need the live status file, so poll the whole S2 block anyway.
        if (!program.Data.ContainsKey("S2"))
            Add("S2", "S2:0", 0, StatusFile.WordCount, false);

        foreach (var file in program.Files)
        {
            foreach (var rung in file.Rungs)
                Collect(rung.Elements, Add);
        }

        return items;
    }

    static void Collect(IEnumerable<LadderElement> elements, Action<string, string, int, int, bool> add)
    {
        foreach (var el in elements)
        {
            if (el is Instruction ins)
            {
                foreach (var op in ins.Operands)
                {
                    if (op.Kind != OperandKind.Address || op.FileType == '\0') continue;
                    char t = op.FileType;
                    string key = op.DataKey;
                    if (t is 'I' or 'O')
                    {
                        int slot = op.Element;
                        int word = op.Word;
                        add(key, $"{t}:{slot}.{word}", word, 1, false);
                    }
                    else if (t == 'S')
                        add(key, $"S2:{op.Element}", op.Element, 1, false);
                    else if (t is 'T' or 'C' or 'R')
                    {
                        int per = FileTypes.WordsOf(t.ToString());
                        add(key, $"{t}{op.FileNumber}:{op.Element}", op.Element * per, per, true);
                    }
                    else if (t is 'F' or 'L')
                        add(key, $"{t}{op.FileNumber}:{op.Element}", op.Element * 2, 2, true);
                    else
                        add(key, $"{t}{op.FileNumber}:{op.Element}", op.Element, 1, false);
                }
            }
            else if (el is Branch br)
            {
                foreach (var leg in br.Legs) Collect(leg, add);
            }
        }
    }
}
