// Copyright (c) Bartlow Enterprises. All rights reserved.
// Documents opened from an RSLogix 500 .RSS (ET; writing .RSS approved ET).
// The .RSS on disk is a protected source: it is never written, renamed, moved or deleted.
// - Read in full (RssSource.Complete): the project can be edited. Save never targets the .RSS: it is always Save As,
//   either a Studio 500 project (.s5l, keeps everything) or a NEW .RSS (SaveRssAs). A new .RSS is only written to a
//   path that does not exist yet, never to the source path, never into an original/ folder, and RssWriter refuses
//   changes it cannot write yet with a plain list.
// - Not read in full: read-only, as before (every edit refused); Save As .s5l keeps the ladder and documentation and
//   SaveRssAs is refused, saying what was not read.
using System.Security.Cryptography;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder;

public sealed partial class LadderDocument
{
    /// <summary>Non-null while the document is read-only (an .RSS not read in full); the text says why. Edit() refuses.</summary>
    public string? ReadOnlyReason { get; set; }

    /// <summary>The .RSS reader result when the document came from an .RSS (after SaveRssAs: of the new .RSS).</summary>
    public RssImport.Result? RssSource { get; private set; }

    /// <summary>Bytes of the .RSS the document was read from (after SaveRssAs: of the new .RSS); RssWriter's template.</summary>
    public byte[]? RssTemplate { get; private set; }

    /// <summary>Path the template bytes were read from.</summary>
    public string? RssTemplatePath { get; private set; }

    /// <summary>sha256 of every .RSS this document was opened from or wrote; no file with one of these is ever written over.</summary>
    public HashSet<string> RssProtectedHashes { get; } = new(StringComparer.Ordinal);

    /// <summary>Shown instead of the read-only banner for an .RSS read in full.</summary>
    public const string RssEditableNotice =
        "Opened from an RSLogix 500 .RSS. The original .RSS is never written: File > Save (or Save As) writes a NEW .RSS or a Studio 500 project (.s5l).";

    public bool IsRssDocument => RssSource is not null && !IsProjectFile;

    public static LadderDocument OpenRss(string rssPath)
    {
        var full = Path.GetFullPath(rssPath);
        var bytes = ReadAllShared(full);
        var res = RssImport.Build(RssReader.Read(bytes, full));
        var d = new LadderDocument(res.Program)
        {
            ReadOnlyReason = res.Complete ? null : RssImport.ReadOnlyBanner,
            RssSource = res, RssTemplate = bytes, RssTemplatePath = full,
        };
        d.CurrentPath = null;   // File > Save asks Save As; the .RSS is never a save target
        d.ProtectedPaths.Add(full);
        d.RssProtectedHashes.Add(Sha(bytes));
        return d;
    }

    static byte[] ReadAllShared(string full)
    {
        try
        {
            using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length > CompoundFile.MaxFileBytes) throw new RssFormatException("The file is larger than " + (CompoundFile.MaxFileBytes >> 20) + " MB; RSLogix 500 projects are much smaller.");
            var b = new byte[fs.Length]; fs.ReadExactly(b); return b;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RssFormatException("Could not read " + Path.GetFileName(full) + ": " + ex.Message);
        }
    }

    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>Null when SaveRssAs may write to path; else the plain refusal. Nothing is written either way.</summary>
    public string? RefuseRssTarget(string rssPath)
    {
        if (RssSource is null || RssTemplate is null) return "This document was not opened from an .RSS.";
        if (!RssSource.Complete)
            return "Studio 500 writes an .RSS only for a project it read in full. Not read in this one: " + string.Join("; ", RssSource.Missing.Take(5))
                + (RssSource.Missing.Count > 5 ? "; and " + (RssSource.Missing.Count - 5) + " more" : "") + ". Use Save As .s5l.";
        if (!RssImport.IsRssPath(rssPath)) return "A new .RSS needs a file name ending in .RSS.";
        var full = Path.GetFullPath(rssPath);
        if (ProtectedPaths.Contains(full)) return Path.GetFileName(full) + " is the .RSS this project was opened from; Studio 500 never writes over it. Choose a new name.";
        if (File.Exists(full) || Directory.Exists(full))
        {
            string why = Path.GetFileName(full) + " already exists. Studio 500 writes an .RSS only to a new file name; it never writes over a file.";
            try { if (RssProtectedHashes.Contains(Sha(ReadAllShared(full)))) why += " (It is a copy of the original .RSS.)"; } catch (RssFormatException) { }
            return why;
        }
        if (WorkCopy.Refuse(full) is string wc) return wc;
        return null;
    }

    /// <summary>Write the project to a NEW .RSS (RssWriter). Refuses (RssWriteRefused / InvalidOperationException,
    /// plain text, nothing written) for a target that exists, the source path, an original/ folder, a project not read
    /// in full, or changes RssWriter cannot write yet. Afterwards the new .RSS is this document's template (a later Save
    /// again asks for a new name) and the document is clean.</summary>
    public RssWriter.Output SaveRssAs(string rssPath)
    {
        if (RefuseRssTarget(rssPath) is string why) throw new RssWriteRefused(why);
        var full = Path.GetFullPath(rssPath);
        var output = RssWriter.Write(RssTemplate!, RssTemplatePath ?? full, Program);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        bool created = false;
        try
        {
            using (var fs = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                fs.Write(output.Bytes);
                fs.Flush(true);
            }
            var back = ReadAllShared(full);
            if (!back.AsSpan().SequenceEqual(output.Bytes)) throw new IOException("the file on disk does not match what was written");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (created) { try { File.Delete(full); } catch (Exception) { } }
            throw new RssWriteRefused("Could not write " + Path.GetFileName(full) + ": " + ex.Message);
        }
        RssTemplate = output.Bytes; RssTemplatePath = full;
        RssSource = RssImport.Build(RssReader.Read(output.Bytes, full));
        ProtectedPaths.Add(full);
        RssProtectedHashes.Add(Sha(output.Bytes));
        Dirty = false;
        return output;
    }

    /// <summary>Save As .s5l from an .RSS. Complete read (RssSource.Complete): the program already is the .SLC import of the
    /// .RSS's own export text (processor, I/O, data, forces, function files, docs), so it is saved as is; processor must
    /// be null or the one the .RSS names. Partial read: the person picks the processor (ML1100 or ML1400) and the
    /// project gets that processor's standard header (BlankProgram) and no data values; RssSource.Missing lists what is
    /// not carried. Writes the .s5l, never the .RSS; afterwards the document is the .s5l project.</summary>
    public string? SaveRssAsProject(string s5lPath, string? processor, string appVersion, DateTime? now = null)
    {
        if (RssSource is null) throw new InvalidOperationException("This document was not opened from an .RSS.");
        if (!Studio500.Core.Studio.LogicProjectArchive.IsProjectPath(s5lPath)) throw new InvalidOperationException("Save As .s5l writes a Studio 500 project (.s5l); use SaveRssAs for a new .RSS.");
        if (RssSource.Complete)
        {
            var own = InstructionSets.ProcessorOf(Program);
            if (processor is not null && processor != own)
                throw new InvalidOperationException("The .RSS names the processor (" + Program.Processor + "); Save As keeps it.");
        }
        else
        {
            if (processor is not ("ML1100" or "ML1400")) throw new InvalidOperationException("Choose MicroLogix 1100 or MicroLogix 1400.");
            if (Program.SlcHeaderText is null)
            {
                LadderApi.PrepareUploadedProgramForSave(Program, processor);
                Program.Notes.Add("Processor " + processor + " chosen at Save As (the .RSS was not read in full); standard header, no I/O modules, no data values. Not carried: "
                    + string.Join("; ", RssSource.Missing.Take(5)) + (RssSource.Missing.Count > 5 ? "; and " + (RssSource.Missing.Count - 5) + " more" : "") + ".");
            }
        }
        var bak = SaveProject(s5lPath, appVersion, now);
        ReadOnlyReason = null;
        return bak;
    }
}
