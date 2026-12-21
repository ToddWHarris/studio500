using System.Text.Json;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator;

/// <summary>
/// Program plus controller model for the console host (and tests): picks the catalog, builds the I/O layout from
/// --io-config or from the .SLC's own SLOT lines, and refuses the alias hazard (I:slot / O:slot addresses that the
/// layout does not have). Default with no --catalog, no --io-config and an 1100 program with no expansion slots is the
/// unchanged 1763-L16BWA host (EmulatorHost.FromSlc with the default layout).
/// </summary>
public static class ModelLoader
{
    public sealed record Result(EmulatorHost Host, string LayoutSource, IReadOnlyList<string> Warnings, IReadOnlyList<(int Word, int Value)> SeededStatus);

    public static Result Load(string slcPath, string? catalog = null, string? ioConfigJson = null, TimeProvider? clock = null, bool allowDownload = false, uint? serial = null)
    {
        // Emulator 1.4.0: a folder with file00_type03_sys.bin is the upload of a MicroLogix 1400 (image mode).
        if (Image1400.LooksLike1400Folder(slcPath)) return LoadImage1400(slcPath, catalog, ioConfigJson, clock, serial);
        var slc = SlcIoConfig.TryRead(slcPath);
        string? jsonCatalog = null;
        if (ioConfigJson is not null)
        {
            using var doc = JsonDocument.Parse(ioConfigJson);
            if (doc.RootElement.TryGetProperty("catalog", out var c)) jsonCatalog = c.GetString();
        }
        if (catalog is not null && jsonCatalog is not null && !string.Equals(catalog.Trim(), jsonCatalog.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"--catalog {catalog} disagrees with the --io-config catalog {jsonCatalog}.");
        catalog ??= jsonCatalog;
        if (catalog is null && slc?.Is1400 == true)
            throw new InvalidDataException($"the program is for {slc.Processor}. Start the 1766 model with --catalog and the controller's full catalog number "
                + $"({string.Join(", ", Ml1400Model.Catalogs)}). The emulator does not guess the suffix.");
        bool is1400 = Ml1400Model.IsFamily(catalog);
        if (is1400 && slc is null)
            throw new InvalidDataException("the 1766 model loads an RSLogix .SLC export, or an upload folder of a 1400 (file00_type03_sys.bin). A 1763 upload folder (SYS 0 type 0x02) is the 1763 path.");
        if (is1400 && allowDownload)
            throw new InvalidDataException("--allow-download is the 1763 download path. Download, upload and online edit on a 1400 are UNKNOWN (need captures from a real 1400).");

        IoLayout? layout = null;
        string source = "default 1763-L16BWA, no expansion";
        if (ioConfigJson is not null)
        {
            layout = IoLayout.FromJson(ioConfigJson, allowUnverified1400: is1400);
            source = "--io-config";
            if (slc is not null)
            {
                if (slc.Processor is not null && slc.Is1400 != layout.IsUnverified1400)
                    throw new InvalidDataException($"the program is for {slc.Processor} but --io-config names {layout.Catalog}.");
                var problems = slc.CompareWith(layout);
                if (problems.Count > 0)
                    throw new InvalidDataException("--io-config disagrees with the program's SLOT lines: " + string.Join("; ", problems));
                slc.CheckIoData(layout);
            }
        }
        else if (slc is not null && (is1400 || catalog is not null || slc.Expansion.Any()))
        {
            layout = slc.BuildLayout(catalog ?? "1763-L16BWA", allowUnverified1400: is1400);
            source = slc.Expansion.Any() ? "SLC SLOT lines" : "SLC (no expansion)";
        }
        else if (catalog is not null)
        {
            layout = IoLayout.ForCatalog(catalog, null);
            source = "--catalog";
        }

        var host = EmulatorHost.FromSlc(slcPath, clock, layout);
        host.PendingSerialFlag = serial;
        try
        {
            var (errors, warnings) = SlcIoConfig.CheckProgramAddresses(host.Program, host.Io.Layout);
            if (errors.Count > 0)
                throw new InvalidDataException($"{errors.Count} I/O address(es) in the program do not exist on {host.Io.Layout.Catalog} with this I/O configuration "
                    + "(they would alias into the embedded files): " + string.Join("; ", errors.Take(12)) + (errors.Count > 12 ? "; ..." : ""));
            var seeded = slc is not null ? host.SeedStatusFromSlc(slc) : new List<(int, int)>();
            host.LayoutSource = source;
            return new Result(host, source, warnings, seeded);
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    static Result LoadImage1400(string folder, string? catalog, string? ioConfigJson, TimeProvider? clock, uint? serial)
    {
        if (!Ml1400Model.IsFamily(catalog))
            throw new InvalidDataException("the folder is the upload of a MicroLogix 1400 (SYS 0 type 0x03). Start it with --catalog and the controller's full catalog number "
                + $"({string.Join(", ", Ml1400Model.Catalogs)}). The emulator does not guess the suffix.");
        IoLayout layout;
        string source;
        if (ioConfigJson is not null)
        {
            layout = IoLayout.FromJson(ioConfigJson, allowUnverified1400: true);
            if (!string.Equals(layout.Catalog, catalog!.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"--catalog {catalog} disagrees with the --io-config catalog {layout.Catalog}.");
            source = "--io-config";
        }
        else { layout = IoLayout.ForCatalog(catalog!, null, allowUnverified1400: true); source = "--catalog (an upload image does not list expansion cards; none configured)"; }
        var host = EmulatorHost.FromImage1400(folder, clock, layout, serial);
        try
        {
            var (errors, warnings) = SlcIoConfig.CheckProgramAddresses(host.Program, host.Io.Layout);
            if (errors.Count > 0)
                throw new InvalidDataException($"{errors.Count} I/O address(es) in the image's program do not exist on {host.Io.Layout.Catalog} with this I/O configuration: " + string.Join("; ", errors.Take(12)));
            host.LayoutSource = source;
            return new Result(host, source, warnings, new List<(int, int)>());
        }
        catch { host.Dispose(); throw; }
    }
}
