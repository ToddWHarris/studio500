using System.Net;
using System.Text;
using Studio500.Ladder;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

/// <summary>ST (string, PCCC 0x8D) file support, indirect addressing and COP (19 Dec 2026).</summary>
public static partial class Program
{
    private static void RunStFileTests()
    {
        Run("ST: .SLC DATA ST9 loads with ML1400 byte order (character 0 in the upper byte)", TestStSlcLoad);
        Run("ST: COP #ST9:[N12:0] #ST9:0 1 copies all 42 words; blanking ST9:0 with COP from a blank element and CLR .LEN", TestStCopIndirect);
        Run("ST: indirect N13:[N12:0] read and B11/[N12:4] bit test", TestIndirectWordAndBit);
        Run("ST: raw PCCC 0x0F/0xA2 0x8D read '0f 00 01 00 a2 54 09 8d 00 00' returns 84 bytes, sub=1 skips .LEN, 0xAA write", TestStPcccRead);
    }

    internal static string StTestSlc(string ladder, string stBody, string extraData = "")
    {
        var sb = new StringBuilder();
        sb.Append("START Bul.1766    % Bul.1766     MicroLogix 1400 Series A %\r\n\r\nPROJECT \"STTEST\"\r\n\r\n");
        sb.Append("LADDER 2\r\n").Append(ladder).Append("\r\n\r\n");
        sb.Append("DATA B3:0 \r\n% B3:0  %      0 \r\n\r\n");
        sb.Append("DATA N7:0 \r\n% N7:0  %      0 \r\n\r\n");
        sb.Append(extraData);
        sb.Append("DATA ST9:0 \r\n").Append(stBody).Append("\r\n\r\n");
        return sb.ToString();
    }

    internal static string TempSlc(string text)
    {
        string p = Path.Combine(Path.GetTempPath(), "otto-st-" + Guid.NewGuid().ToString("N")[..8] + ".SLC");
        File.WriteAllText(p, text, Encoding.Latin1);
        return p;
    }

    private static string StElem(int e, string s) => $"% ST9:{e}  %    {s.Length} {s}\r\n";

    private static string ReadSt(DataTableImage d, int e)
        => StFiles.Decode(w => d.GetWord(9, BenchFiles.TypeST, e, w));

    private static void TestStSlcLoad()
    {
        string body = StElem(0, "") + StElem(1, "Hello") + StElem(2, "PAD MISSING STATION 1");
        string p = TempSlc(StTestSlc("% Rung: 0 %\r\nSOR XIC B3:0/0 OTE B3:0/1 EOR \r\n", body));
        var prog = ProgramLoader.Load(p);
        var st = prog.Data.Values.First(d => d.TypeName == "ST");
        Assert(st.FileNumber == 9 && st.ElementCount == 3, "ST9 parsed, 3 elements");
        var host = EmulatorHost.FromSlc(p);
        var d = host.Data;
        Assert(d.FileLength(9, BenchFiles.TypeST) == 3 * 84, "ST9 is 3 x 84 bytes, got " + d.FileLength(9, BenchFiles.TypeST));
        Assert(d.GetWord(9, BenchFiles.TypeST, 1, 0) == 5, "ST9:1.LEN = 5");
        // 'H' = 0x48 upper byte, 'e' = 0x65 lower byte: word 0x4865.
        Assert(d.GetWord(9, BenchFiles.TypeST, 1, 1) == 0x4865, "ST9:1 word 1 = 0x4865, got 0x" + d.GetWord(9, BenchFiles.TypeST, 1, 1).ToString("X4"));
        Assert(ReadSt(d, 1) == "Hello", "decode Hello, got " + ReadSt(d, 1));
        Assert(ReadSt(d, 2) == "PAD MISSING STATION 1", "decode element 2");
        Assert(ReadSt(d, 0) == "", "element 0 blank");
        File.Delete(p);
    }

    private static void TestStCopIndirect()
    {
        string ladder =
            "% Rung: 0 %\r\nSOR COP #ST9:[N12:0] #ST9:0 1 EOR \r\n" +
            "% Rung: 1 %\r\nSOR XIC B3:0/5 COP #ST9:3 #ST9:0 1 EOR \r\n" +
            "% Rung: 2 %\r\nSOR XIC B3:0/6 CLR ST9:0.LEN EOR \r\n" +
            "% Rung: 3 %\r\nSOR XIC B3:0/7 MOV 0 ST9:0.LEN EOR \r\n";
        string body = StElem(0, "") + StElem(1, "Hello") + StElem(2, "SECOND ALARM") + StElem(3, "");
        string extra = "DATA N12:0 \r\n% N12:0  %      0 \r\n\r\nDATA B11:0 \r\n% B11:0  %      0 \r\n\r\n";
        string p = TempSlc(StTestSlc(ladder, body, extra));
        var host = EmulatorHost.FromSlc(p);
        var e = host.Engine; var d = host.Data;
        d.SetWord(12, BenchFiles.TypeN, 0, 0, 1);
        e.ScanOnce();
        Assert(ReadSt(d, 0) == "Hello", "COP indirect from ST9:1, got '" + ReadSt(d, 0) + "'");
        for (int w = 0; w < 42; w++)
            Assert(d.GetWord(9, BenchFiles.TypeST, 0, w) == d.GetWord(9, BenchFiles.TypeST, 1, w), "word " + w + " copied");
        d.SetWord(12, BenchFiles.TypeN, 0, 0, 2);
        e.ScanOnce();
        Assert(ReadSt(d, 0) == "SECOND ALARM", "COP indirect from ST9:2, got '" + ReadSt(d, 0) + "'");
        // Blank by copying the blank element ST9:3 (rung 1 conditioned by B3:0/5; the COP on rung 0 is disabled by pointing N12:0 at 3).
        d.SetWord(12, BenchFiles.TypeN, 0, 0, 3);
        e.ScanOnce();
        Assert(ReadSt(d, 0) == "" && d.GetWord(9, BenchFiles.TypeST, 0, 0) == 0, "blank via COP from ST9:3");
        // CLR .LEN
        d.SetWord(12, BenchFiles.TypeN, 0, 0, 2);
        e.ScanOnce();
        Assert(ReadSt(d, 0) == "SECOND ALARM", "reload element 2");
        d.SetWord(3, BenchFiles.TypeB, 0, 0, 1 << 6); // rung 0 copies ST9:2 into ST9:0, then CLR .LEN blanks it
        e.ScanOnce();
        Assert(d.GetWord(9, BenchFiles.TypeST, 0, 0) == 0 && ReadSt(d, 0) == "", "CLR ST9:0.LEN blanks the string");
        d.SetWord(3, BenchFiles.TypeB, 0, 0, 0);
        e.ScanOnce();
        Assert(ReadSt(d, 0) == "SECOND ALARM", "reload element 2 again");
        d.SetWord(3, BenchFiles.TypeB, 0, 0, 1 << 7);
        e.ScanOnce();
        Assert(d.GetWord(9, BenchFiles.TypeST, 0, 0) == 0, "MOV 0 ST9:0.LEN blanks the string");
        File.Delete(p);
    }

    private static void TestIndirectWordAndBit()
    {
        string ladder =
            "% Rung: 0 %\r\nSOR MOV N13:[N12:0] N12:1 EOR \r\n" +
            "% Rung: 1 %\r\nSOR XIC B11/[N12:4] OTE B3:0/1 EOR \r\n" +
            "% Rung: 2 %\r\nSOR XIC B3:0/2 OTE B11/[N12:4] EOR \r\n";
        string extra = "DATA N12:0 \r\n% N12:0  %      0      0      0      0      0 \r\n\r\n" +
                       "DATA N13:0 \r\n% N13:0  %      0      7      8      9 \r\n\r\n" +
                       "DATA B11:0 \r\n% B11:0  %      0      0 \r\n\r\n";
        string p = TempSlc(StTestSlc(ladder, StElem(0, ""), extra));
        var host = EmulatorHost.FromSlc(p);
        var e = host.Engine; var d = host.Data;
        d.SetWord(12, BenchFiles.TypeN, 0, 0, 2);
        e.ScanOnce();
        Assert(d.GetWord(12, BenchFiles.TypeN, 1, 0) == 8, "N13:[N12:0] with N12:0=2 is 8");
        d.SetWord(11, BenchFiles.TypeB, 1, 0, 1 << 1); // B11:1/1 = bit 17
        d.SetWord(12, BenchFiles.TypeN, 4, 0, 17);
        e.ScanOnce();
        Assert((d.GetWord(3, BenchFiles.TypeB, 0, 0) & 2) != 0, "XIC B11/[N12:4] sees bit 17");
        d.SetWord(12, BenchFiles.TypeN, 4, 0, 18);
        e.ScanOnce();
        Assert((d.GetWord(3, BenchFiles.TypeB, 0, 0) & 2) == 0, "bit 18 off");
        d.SetWord(3, BenchFiles.TypeB, 0, 0, 1 << 2);
        d.SetWord(12, BenchFiles.TypeN, 4, 0, 20);
        e.ScanOnce();
        Assert((d.GetWord(11, BenchFiles.TypeB, 1, 0) & (1 << 4)) != 0, "OTE B11/[N12:4] sets bit 20");
        File.Delete(p);
    }

    private static void TestStPcccRead()
    {
        string body = StElem(0, "") + StElem(1, "Hello") + StElem(2, "AB");
        string p = TempSlc(StTestSlc("% Rung: 0 %\r\nSOR XIC B3:0/0 OTE B3:0/1 EOR \r\n", body));
        using var host = EmulatorHost.FromSlc(p);
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var c = LoopbackClient.Connect("127.0.0.1", host.Enip!.Port);
        c.ForwardOpen();
        // Put "Hello" into ST9:0 the way the alarm manager does.
        host.Data.SetWord(9, BenchFiles.TypeST, 0, 0, 5);
        for (int w = 1; w < 42; w++) host.Data.SetWord(9, BenchFiles.TypeST, 0, w, host.Data.GetWord(9, BenchFiles.TypeST, 1, w));
        byte[] req = PcccHandler.BuildA2(1, 84, 9, 0x8D, 0, 0);
        Assert(Convert.ToHexString(req).ToLowerInvariant() == "0f000100a254098d0000", "request bytes, got " + Convert.ToHexString(req));
        byte[] reply = c.ExecuteConnected(req);
        Assert(reply[0] == 0x4F && reply[1] == 0, "reply STS 0, got " + Convert.ToHexString(reply[..4]));
        byte[] data = reply[4..];
        Assert(data.Length == 84, "84 bytes, got " + data.Length);
        Assert(data[0] == 5 && data[1] == 0, ".LEN = 5 little endian");
        // Wire bytes per character word: lower byte (character 1) first, then upper byte (character 0).
        Assert(data[2] == (byte)'e' && data[3] == (byte)'H' && data[4] == (byte)'l' && data[5] == (byte)'l' && data[6] == 0 && data[7] == (byte)'o',
            "Hello bytes, got " + Convert.ToHexString(data[2..8]));
        byte[] r1 = c.ExecuteConnected(PcccHandler.BuildA2(2, 82, 9, 0x8D, 0, 1));
        Assert(r1[1] == 0 && r1.Length == 4 + 82 && r1[4] == (byte)'e' && r1[5] == (byte)'H', "sub=1 starts at .DATA[0]");
        // 0xAA write of element 2 into element 0
        var payload = new byte[84];
        host.Data.TryRead(9, BenchFiles.TypeST, 2, 0, 84, payload);
        byte[] wr = c.ExecuteConnected(PcccHandler.BuildAA(3, 84, 9, 0x8D, 0, 0, payload));
        Assert(wr[1] == 0, "0xAA ST write STS 0");
        Assert(ReadSt(host.Data, 0) == "AB", "ST9:0 = AB after write, got " + ReadSt(host.Data, 0));
        File.Delete(p);
    }
}

