namespace Studio500Emulator;

/// <summary>
/// Online rung-edit handshake over PCCC, proven from the bench captures g (insert) and g2 (delete)
/// on the live 1763-L16BWA FRN 9 (2026-11-22, see
/// bench/online-ops-protocol.md and captures/pccc-decode.md "Online edit"):
///
///   CMD 0x0F FNC 0xA9 "SLC Protected Typed Logical Write with 2 Address Fields"
///   (official name 1756-PM020J-EN-P Nov 2026 p.91; 1747-RM001G-EN-P App. H Table H.1),
///   always to file 0, file type 0x65 (Wireshark PCCC_FILE_TYPE_ONLINE_EDIT), element 0.
///
/// Every UI action (Accept / Test Edits / Assemble Edits) is a burst of three 0xA9 writes:
///   open  : data 01 01 01 00 11 00   (control word 0x0011)
///   middle: the rung image (Accept), or 01 01 01 00 14 00 (Test), or 01 01 01 00 0a 02 &lt;word&gt; (Assemble)
///   close : data 01 01 01 00 12 00   (control word 0x0012)
/// All nine 0xA9 writes in g and g2 got a Success reply (CMD 0x4F STS 0x00); the processor stayed in
/// Remote Run (S2:1 0x0026) with no mode change and no major fault (S2:6 = 0) throughout.
///
/// What is PROVEN and emulated here: the handshake and its ordering, in Remote Run, with Success replies,
/// and the four observed control markers (open 0x11, close 0x12, Test 0x14, Assemble 0x0A) plus an Accept
/// rung-image body (marker 0x02).
/// What is NOT proven and is therefore NOT done: the internal record format inside the type 0x65 data is
/// undecoded (pccc-decode.md), so this controller does NOT modify the running ladder program. It tracks the
/// edit-session state only. The Untest and Cancel states were never captured, so their control words are
/// unknown; any 0xA9 record other than the five observed shapes is REFUSED (STS 0x10), i.e. unproven stays
/// disabled. Loopback only, like the rest of the emulator; nothing here contacts a real PLC.
/// </summary>
public sealed class OnlineEditController
{
    readonly EmulatorHost _host;
    readonly DownloadController _dl;

    public OnlineEditController(EmulatorHost host, DownloadController dl) { _host = host; _dl = dl; }

    // Observed control markers in the type 0x65 data (2-address-field write).
    public const byte Open = 0x11, Close = 0x12, Test = 0x14, Assemble = 0x0A;

    public enum EditState { Idle, Accepted, Testing }
    public EditState State { get; private set; } = EditState.Idle;
    public bool BurstOpen { get; private set; }
    public bool EditsPending { get; private set; }
    public int Accepts { get; private set; }
    public int Tests { get; private set; }
    public int Assembles { get; private set; }
    public string LastAction { get; private set; } = "none";
    string? _middle;

    /// <summary>Diag reply byte 1. Captures g/g2: Accept body in an open burst 0x90, after close 0x80,
    /// after Test close 0xC0, Assemble body in an open burst 0x10, after close 0x00. Bits 7/6 match the
    /// 1770-6.5.16 p. 10-4 SLC 5/03 table (edits in processor / testing edits); bit 4 meaning UNKNOWN.
    /// A Test body before its close was never polled on the bench: UNKNOWN, reports the prior state.</summary>
    public byte DiagModeByte => (BurstOpen, _middle) switch
    {
        (true, "accept-body") => 0x90,
        (true, "assemble") => 0x10,
        _ => (byte)((EditsPending ? 0x80 : 0) | (State == EditState.Testing ? 0x40 : 0)),
    };

    ushort S21 => _host.Data.GetWord(2, BenchFiles.TypeS, 1, 0);
    bool InProgram => (S21 & 0x1F) == DownloadController.ProgramLow;

    byte[] Ok(ushort tns) => PcccHandler.Reply(PcccHandler.CmdTypedReply, tns, ReadOnlySpan<byte>.Empty);
    byte[] Err(ushort tns, string why) { _dl.NoteExternal("online-edit refused: " + why); return PcccHandler.Error(tns, PcccHandler.CmdTyped, 0x10); }

    /// <summary>Parse the 2-address-field 0xA9 request: [size][file][type][element] then size data bytes.</summary>
    static bool TryParse2(ReadOnlySpan<byte> req, out byte size, out int file, out int type, out int elem, out int dataOff)
    {
        size = 0; file = type = elem = 0; dataOff = 0;
        if (req.Length < 6) return false;      // CMD STS TNS(2) FNC SIZE
        size = req[5];
        int off = 6;
        if (!PcccHandler.TryLogical(req, ref off, out file)) return false;
        if (!PcccHandler.TryLogical(req, ref off, out type)) return false;
        if (!PcccHandler.TryLogical(req, ref off, out elem)) return false;
        dataOff = off;
        return true;
    }

    /// <summary>Handle one CMD 0x0F FNC 0xA9 request. Returns the PCCC reply (Success or STS 0x10).</summary>
    public byte[] Handle(ReadOnlySpan<byte> req, ushort tns)
    {
        if (!TryParse2(req, out byte size, out int file, out int type, out int elem, out int dataOff))
            return Err(tns, "0xA9 address parse");
        if (dataOff + size != req.Length)
            return Err(tns, "0xA9 length does not match size byte");
        if (!(file == 0 && type == 0x65 && elem == 0))
            return Err(tns, $"0xA9 target file {file} type 0x{type:X2} elem {elem}: only file 0 type 0x65 element 0 was observed");
        if (_dl.DownloadOpen || _dl.EditResourceHeld)
            return Err(tns, "online edit while a download / edit resource is open");
        if (InProgram)
            return Err(tns, "online edit requires Remote Run (captures g/g2 never changed mode)");

        var data = req.Slice(dataOff, size);
        if (data.Length < 5 || data[0] != 0x01 || data[1] != 0x01)
            return Err(tns, "type 0x65 record is not the observed 01 01 ... form");

        byte marker = data[2];
        if (marker == 0x02)
            return Middle(tns, "accept-body");                       // rung image (Accept): 01 01 02 03 ...
        if (marker == 0x01)
        {
            if (data.Length < 6 || data[3] != 0x00)
                return Err(tns, "control record is not 01 01 01 00 <word> ...");
            byte ctl = data[4];
            return ctl switch
            {
                Open => OpenBurst(tns),
                Close => CloseBurst(tns),
                Test => Middle(tns, "test"),
                Assemble => Middle(tns, "assemble"),
                _ => Err(tns, $"control word 0x{ctl:X2} is not Accept open/close (0x11/0x12), Test (0x14) or Assemble (0x0A); Untest and Cancel were never captured"),
            };
        }
        return Err(tns, $"type 0x65 record marker 0x{marker:X2} not observed");
    }

    byte[] OpenBurst(ushort tns)
    {
        if (BurstOpen) return Err(tns, "edit burst already open");
        BurstOpen = true; _middle = null; LastAction = "open";
        _dl.NoteExternal("online-edit burst opened (0x0011)");
        return Ok(tns);
    }

    byte[] Middle(ushort tns, string kind)
    {
        if (!BurstOpen) return Err(tns, $"{kind} record outside an open burst");
        if (_middle != null) return Err(tns, $"second middle record ({kind}) in one burst");
        _middle = kind;
        return Ok(tns);
    }

    byte[] CloseBurst(ushort tns)
    {
        if (!BurstOpen) return Err(tns, "close (0x0012) without an open burst");
        switch (_middle)
        {
            case "accept-body":
                EditsPending = true; State = EditState.Accepted; Accepts++; LastAction = "Accept";
                _dl.NoteExternal("online-edit Accept: pending edit recorded (ladder image not applied; type 0x65 format undecoded)");
                break;
            case "test":
                State = EditState.Testing; Tests++; LastAction = "Test";
                _dl.NoteExternal("online-edit Test Edits");
                break;
            case "assemble":
                EditsPending = false; State = EditState.Idle; Assembles++; LastAction = "Assemble";
                _dl.NoteExternal("online-edit Assemble Edits (edit made permanent on the real PLC; emulator tracks state only)");
                break;
            default:
                BurstOpen = false; _middle = null;
                return Err(tns, "close with no Accept/Test/Assemble middle record");
        }
        BurstOpen = false; _middle = null;
        return Ok(tns);
    }
}
