using System.IO.Compression;
using System.Text;

namespace Studio500.View.Comms;

/// <summary>PNG/JPEG size from file headers, and a small PNG writer for our own symbols. No extra packages.</summary>
public static class ImageCodec
{
    public const int MaxMegapixels = 6_000_000;

    public static bool IsAllowedExtension(string path)
    {
        var e = Path.GetExtension(path);
        return e.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || e.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || e.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            || e.Equals(".webp", StringComparison.OrdinalIgnoreCase)
            || e.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryGetSize(string path, out int width, out int height)
    {
        width = height = 0;
        if (!File.Exists(path)) return false;
        using var fs = File.OpenRead(path);
        return TryGetSize(fs, out width, out height);
    }

    public static bool TryGetSize(Stream s, out int width, out int height)
    {
        width = height = 0;
        if (!s.CanSeek) return false;
        var start = s.Position;
        Span<byte> head = stackalloc byte[16];
        if (s.Read(head) < 8) { s.Position = start; return false; }
        s.Position = start;
        if (head[0] == 0x89 && head[1] == (byte)'P' && head[2] == (byte)'N' && head[3] == (byte)'G')
            return TryPngSize(s, out width, out height);
        if (head[0] == 0xFF && head[1] == 0xD8)
            return TryJpegSize(s, out width, out height);
        if (head[0] == (byte)'B' && head[1] == (byte)'M')
            return TryBmpSize(s, out width, out height);
        if (head[0] == (byte)'R' && head[1] == (byte)'I' && head[2] == (byte)'F' && head[3] == (byte)'F')
            return TryWebpSize(s, out width, out height);
        return false;
    }

    public static string? CheckForImport(string path, out int width, out int height)
    {
        width = height = 0;
        if (!File.Exists(path)) return "File not found.";
        if (!IsAllowedExtension(path)) return "Allowed types are PNG, JPG, WebP and BMP.";
        if (!TryGetSize(path, out width, out height) || width < 1 || height < 1)
            return "Could not read the image size. Use a PNG, JPG, WebP or BMP file.";
        if ((long)width * height > MaxMegapixels)
            return $"Image is larger than 6 megapixels ({width} x {height}). Crop or resize it first.";
        return null;
    }

    public static bool ExceedsMegapixelLimit(int width, int height) =>
        width > 0 && height > 0 && (long)width * height > MaxMegapixels;

    static bool TryPngSize(Stream s, out int width, out int height)
    {
        width = height = 0;
        Span<byte> buf = stackalloc byte[24];
        if (s.Read(buf) < 24) return false;
        if (buf[12] != (byte)'I' || buf[13] != (byte)'H' || buf[14] != (byte)'D' || buf[15] != (byte)'R')
            return false;
        width = ReadU32(buf, 16);
        height = ReadU32(buf, 20);
        return width > 0 && height > 0;
    }

    static bool TryJpegSize(Stream s, out int width, out int height)
    {
        width = height = 0;
        Span<byte> b = stackalloc byte[4];
        if (s.Read(b[..2]) < 2 || b[0] != 0xFF || b[1] != 0xD8) return false;
        while (s.Position < s.Length)
        {
            int marker;
            do
            {
                var v = s.ReadByte();
                if (v < 0) return false;
                marker = v;
            } while (marker != 0xFF);
            do
            {
                var v = s.ReadByte();
                if (v < 0) return false;
                marker = v;
            } while (marker == 0xFF);
            if (marker == 0xD9 || marker == 0xDA) return false;
            if (s.Read(b[..2]) < 2) return false;
            int len = (b[0] << 8) | b[1];
            if (len < 2) return false;
            if (marker is 0xC0 or 0xC1 or 0xC2 or 0xC3)
            {
                if (len < 7) return false;
                Span<byte> sof = stackalloc byte[5];
                if (s.Read(sof) < 5) return false;
                height = (sof[1] << 8) | sof[2];
                width = (sof[3] << 8) | sof[4];
                return width > 0 && height > 0;
            }
            s.Position += len - 2;
        }
        return false;
    }

    static int ReadU32(Span<byte> b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];

    /// <summary>Write a 32-bit RGBA PNG (filter none) from ARGB pixels, row-major, origin top-left.</summary>
    public static byte[] WritePng(int width, int height, uint[] argb)
    {
        if (argb.Length != width * height) throw new ArgumentException("pixel count");
        var raw = new byte[(width * 4 + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int row = y * (width * 4 + 1);
            raw[row] = 0;
            for (int x = 0; x < width; x++)
            {
                uint p = argb[y * width + x];
                int i = row + 1 + x * 4;
                raw[i] = (byte)((p >> 16) & 0xFF);
                raw[i + 1] = (byte)((p >> 8) & 0xFF);
                raw[i + 2] = (byte)(p & 0xFF);
                raw[i + 3] = (byte)((p >> 24) & 0xFF);
            }
        }
        using var idat = new MemoryStream();
        using (var zs = new ZLibStream(idat, CompressionLevel.SmallestSize, leaveOpen: true))
            zs.Write(raw);
        var compressed = idat.ToArray();

        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(ms, "IHDR", Hdr(width, height));
        WriteChunk(ms, "IDAT", compressed);
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    public static void WritePngFile(string path, int width, int height, uint[] argb)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, WritePng(width, height, argb));
    }

    static byte[] Hdr(int w, int h) =>
    [
        (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w,
        (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h,
        8, 6, 0, 0, 0
    ];

    static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        len[0] = (byte)(data.Length >> 24); len[1] = (byte)(data.Length >> 16);
        len[2] = (byte)(data.Length >> 8); len[3] = (byte)data.Length;
        s.Write(len);
        var typ = Encoding.ASCII.GetBytes(type);
        s.Write(typ);
        s.Write(data);
        uint crc = Crc32(typ, data);
        Span<byte> c = stackalloc byte[4];
        c[0] = (byte)(crc >> 24); c[1] = (byte)(crc >> 16); c[2] = (byte)(crc >> 8); c[3] = (byte)crc;
        s.Write(c);
    }

    static uint Crc32(byte[] type, byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in type) c = CrcTab[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (var b in data) c = CrcTab[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }

    static readonly uint[] CrcTab = MakeCrc();
    static uint[] MakeCrc()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    static bool TryBmpSize(Stream s, out int width, out int height)
    {
        width = height = 0;
        var buf = new byte[26];
        if (s.Read(buf) < 26) return false;
        if (buf[0] != (byte)'B' || buf[1] != (byte)'M') return false;
        width = BitConverter.ToInt32(buf, 18);
        height = Math.Abs(BitConverter.ToInt32(buf, 22));
        return width > 0 && height > 0;
    }

    static bool TryWebpSize(Stream s, out int width, out int height)
    {
        width = height = 0;
        var buf = new byte[40];
        int n = s.Read(buf);
        if (n < 20) return false;
        if (buf[0] != (byte)'R' || buf[8] != (byte)'W' || buf[9] != (byte)'E' || buf[10] != (byte)'B' || buf[11] != (byte)'P') return false;
        // chunk at 12
        var four = System.Text.Encoding.ASCII.GetString(buf, 12, 4);
        if (four == "VP8X" && n >= 30)
        {
            width = 1 + (buf[24] | (buf[25] << 8) | (buf[26] << 16));
            height = 1 + (buf[27] | (buf[28] << 8) | (buf[29] << 16));
            return width > 0 && height > 0;
        }
        if (four == "VP8 " && n >= 30)
        {
            // start code 0x9d 0x01 0x2a at offset 23 (12+4+4+3)
            int i = 23;
            if (i + 6 < n && buf[i] == 0x9D && buf[i + 1] == 0x01 && buf[i + 2] == 0x2A)
            {
                width = buf[i + 3] | ((buf[i + 4] & 0x3F) << 8);
                height = buf[i + 5] | ((buf[i + 6] & 0x3F) << 8);
                return width > 0 && height > 0;
            }
        }
        if (four == "VP8L" && n >= 25 && buf[20] == 0x2F)
        {
            int bits = buf[21] | (buf[22] << 8) | (buf[23] << 16) | (buf[24] << 24);
            width = (bits & 0x3FFF) + 1;
            height = ((bits >> 14) & 0x3FFF) + 1;
            return width > 0 && height > 0;
        }
        return false;
    }
}

/// <summary>Tiny software rasterizer used only to draw our own built-in symbols.</summary>
public sealed class SymbolCanvas
{
    public int W { get; }
    public int H { get; }
    public uint[] Pixels { get; }
    public SymbolCanvas(int w, int h) { W = w; H = h; Pixels = new uint[w * h]; }

    public void FillRect(int x, int y, int w, int h, uint argb)
    {
        int x1 = Math.Max(0, x), y1 = Math.Max(0, y), x2 = Math.Min(W, x + w), y2 = Math.Min(H, y + h);
        for (int yy = y1; yy < y2; yy++)
            for (int xx = x1; xx < x2; xx++)
                Pixels[yy * W + xx] = argb;
    }

    public void FillCircle(double cx, double cy, double r, uint argb)
    {
        int x1 = Math.Max(0, (int)Math.Floor(cx - r)), x2 = Math.Min(W - 1, (int)Math.Ceiling(cx + r));
        int y1 = Math.Max(0, (int)Math.Floor(cy - r)), y2 = Math.Min(H - 1, (int)Math.Ceiling(cy + r));
        double r2 = r * r;
        for (int y = y1; y <= y2; y++)
            for (int x = x1; x <= x2; x++)
                if ((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy) <= r2)
                    Pixels[y * W + x] = argb;
    }

    public void StrokeCircle(double cx, double cy, double r, double thickness, uint argb)
    {
        int x1 = Math.Max(0, (int)Math.Floor(cx - r - thickness)), x2 = Math.Min(W - 1, (int)Math.Ceiling(cx + r + thickness));
        int y1 = Math.Max(0, (int)Math.Floor(cy - r - thickness)), y2 = Math.Min(H - 1, (int)Math.Ceiling(cy + r + thickness));
        double rOut = (r + thickness / 2) * (r + thickness / 2);
        double rIn = Math.Max(0, r - thickness / 2); rIn *= rIn;
        for (int y = y1; y <= y2; y++)
            for (int x = x1; x <= x2; x++)
            {
                double d = (x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy);
                if (d <= rOut && d >= rIn) Pixels[y * W + x] = argb;
            }
    }

    public void Line(double x0, double y0, double x1, double y1, double thickness, uint argb)
    {
        double dx = x1 - x0, dy = y1 - y0;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 0.001) { FillCircle(x0, y0, thickness / 2, argb); return; }
        int n = Math.Max(2, (int)Math.Ceiling(len * 2));
        for (int i = 0; i <= n; i++)
        {
            double t = i / (double)n;
            FillCircle(x0 + dx * t, y0 + dy * t, thickness / 2, argb);
        }
    }

    public void FillPolygon(uint argb, params (double x, double y)[] pts)
    {
        if (pts.Length < 3) return;
        int y1 = Math.Max(0, (int)Math.Floor(pts.Min(p => p.y)));
        int y2 = Math.Min(H - 1, (int)Math.Ceiling(pts.Max(p => p.y)));
        var xs = new List<int>(8);
        for (int y = y1; y <= y2; y++)
        {
            xs.Clear();
            double scan = y + 0.5;
            for (int i = 0; i < pts.Length; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % pts.Length];
                if ((a.y <= scan && b.y > scan) || (b.y <= scan && a.y > scan))
                {
                    double t = (scan - a.y) / (b.y - a.y);
                    xs.Add((int)Math.Floor(a.x + t * (b.x - a.x)));
                }
            }
            xs.Sort();
            for (int i = 0; i + 1 < xs.Count; i += 2)
            {
                int x0 = Math.Max(0, xs[i]), x1 = Math.Min(W - 1, xs[i + 1]);
                for (int x = x0; x <= x1; x++) Pixels[y * W + x] = argb;
            }
        }
    }
}
