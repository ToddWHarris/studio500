// Copyright (c) Bartlow Enterprises. All rights reserved.
// Facts that an upload folder or a read-only .RSS holds about the processor name, the I/O slots and the force table, for
// Tools > Compare (compare-gaps-20261205, second round). Every field here was matched against real files before it was read
// (see docs/compare-gaps-20261205.md, "What was proven"); a field that could not be proven is not filled in, and the reason
// is kept so Compare can say exactly why it did not compare it. Nothing here is written anywhere.
namespace Studio500.Ladder;

/// <summary>One slot of the I/O configuration as an .RSS stores it (CIOInfo). Slot 0 is the processor's embedded I/O.
/// GFile and CardCode are null when this file version's layout for them was not proven (see RssFacts).
/// Catalog and Description are set only for a card code that an RSLogix .SLC export named in the samples.</summary>
public sealed record IoSlotRead(int Slot, int ScanIn, int ScanOut, int? GFile, int? CardCode, string? Catalog, string? Description);

public sealed class SourceFacts
{
    /// <summary>The processor name as the source stores it (an .SLC PROJECT line holds the same text). Null when not read.</summary>
    public string? ProcessorName { get; set; }
    /// <summary>Why the processor type (bulletin, series, catalog) is not carried by this source; null when it is not an issue.</summary>
    public string? ProcessorTypeNote { get; set; }
    /// <summary>The I/O slots, or null when the source does not carry them in a form that was proven.</summary>
    public List<IoSlotRead>? IoSlots { get; set; }
    /// <summary>Why IoSlots is null, or what part of a slot was not read.</summary>
    public string? IoNote { get; set; }
    /// <summary>Force table words (same shape as a .SLC FORCE section: ON word, OFF word, 0 and 0xFFFF when nothing is forced),
    /// or null when the source does not carry a force table in a form that was proven.</summary>
    public List<SlcForceSection>? Forces { get; set; }
    /// <summary>Slots whose force words are in Forces when the table is only part of the processor's (an upload covers slot 0 only). Null when Forces is null
    /// or when every slot is covered (an .RSS holds the words of every slot of its I/O configuration).</summary>
    public HashSet<(char Io, int Slot)>? ForcesCovered { get; set; }
    /// <summary>Why Forces is null, or what part of the table is not covered.</summary>
    public string? ForcesNote { get; set; }
}
