// Copyright (c) Bartlow Enterprises. All rights reserved.
// LadderDocument side of crash recovery (see AutoRecovery): open the recovery file as the document for the original path.
using Studio500.Core.Studio;

namespace Studio500.Ladder;

public sealed partial class LadderDocument
{
    /// <summary>Open the auto-saved recovery file as the document of <paramref name="offer"/>.ProjectPath. The document is dirty, so File &gt;
    /// Save writes the original project path (with the usual backup of the file that was there); nothing is written until then.</summary>
    public static LadderDocument OpenRecovered(RecoveryOffer offer)
    {
        var (lp, program) = LogicProject.Open(offer.SidecarPath);
        var d = new LadderDocument(program) { Project = lp };
        d.CurrentPath = Path.GetFullPath(offer.ProjectPath);
        d.ProtectedPaths.Clear();
        d.ProtectedPaths.Add(Path.GetFullPath(offer.SidecarPath));   // the recovery file is never a save target
        program.Source = d.CurrentPath;
        d.Dirty = true;
        return d;
    }
}
