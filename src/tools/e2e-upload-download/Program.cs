// Copyright (c) Bartlow Enterprises. All rights reserved.
// Loopback-only upload then download round trip against the ML1100 emulator.
// Never contacts the bench PLC.
using Studio500.Core.Plc;
using Studio500.Core.Security;
using Studio500.Ladder;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: e2e-upload-download <host> <port> [out-dir]");
    return 2;
}
string host = args[0];
int port = int.Parse(args[1]);
if (!PlcWriteSwitch.IsLoopback(host))
{
    Console.Error.WriteLine("This e2e tool only runs against loopback.");
    return 2;
}
string outRoot = args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "studio500-e2e");
Directory.CreateDirectory(outRoot);

string firstDir = Path.Combine(outRoot, "upload-1");
if (Directory.Exists(firstDir)) firstDir = Path.Combine(outRoot, "upload-1-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
var bak = PlcImageBackup.Run(host, port, Path.GetDirectoryName(firstDir));
Console.WriteLine("UPLOAD1 " + bak.Directory + " files=" + bak.Files + " " + bak.Note);
if (!LadderApi.IsUploadFolder(bak.Directory))
{
    Console.Error.WriteLine("Upload folder is not a PcccUpload set.");
    return 1;
}
var program = LadderApi.LoadUpload(bak.Directory);
LadderApi.PrepareUploadedProgramForSave(program, InstructionSets.ProcessorOf(program));
var image = LadderApi.BuildDownloadImage(program, bak.Directory, useBaseForMissingDataFiles: true, allowRungChanges: true, allowLayoutChanges: false);
var t49 = image.Find(1, 0x49);
if (t49 is null) { Console.Error.WriteLine("image missing type 0x49"); return 1; }
var plan = DownloadPlan.Build(image);
Console.WriteLine("PLAN steps=" + plan.Count + " token=" + DownloadPlan.Token(plan));

var roles = new[] { UserStore.EngineerRole };
var session = new PlcDownloadSession(host, port, roles);
try
{
    session.CheckTargetAndIdentity();
    session.ConnectAndReadMode();
    Console.WriteLine("PRE-MODE 0x" + session.PreMode.ToString("X2"));
    session.Execute(plan, endInRun: true);
    session.FinishRun(plan, endInRun: true);
    foreach (var line in session.Log) Console.WriteLine("LOG " + line);
}
finally { session.DisposeClient(); }

string secondDirParent = Path.Combine(outRoot, "upload-2-parent");
Directory.CreateDirectory(secondDirParent);
var bak2 = PlcImageBackup.Run(host, port, secondDirParent);
Console.WriteLine("UPLOAD2 " + bak2.Directory + " files=" + bak2.Files);

var before = IndexBins(bak.Directory);
var after = IndexBins(bak2.Directory);
string[] staticTypes = ["02", "24", "22", "47", "49", "60", "61", "69", "6C"];
int compared = 0, mismatch = 0;
foreach (var key in before.Keys.Intersect(after.Keys).OrderBy(k => k))
{
    var type = TypeOf(key);
    if (!staticTypes.Contains(type, StringComparer.OrdinalIgnoreCase)) continue;
    compared++;
    var a = File.ReadAllBytes(before[key]);
    var b = File.ReadAllBytes(after[key]);
    if (!a.AsSpan().SequenceEqual(b))
    {
        mismatch++;
        Console.WriteLine("DIFF " + key + " len " + a.Length + " vs " + b.Length);
    }
}
Console.WriteLine("COMPARE static-types matched=" + (compared - mismatch) + "/" + compared);
return mismatch == 0 ? 0 : 1;

static Dictionary<string, string> IndexBins(string dir) =>
    Directory.GetFiles(dir, "file*_type*.bin").ToDictionary(f => Path.GetFileName(f)!, f => f, StringComparer.OrdinalIgnoreCase);

static string TypeOf(string name)
{
    int i = name.IndexOf("_type", StringComparison.OrdinalIgnoreCase);
    if (i < 0) return "";
    return name.Substring(i + 5, 2);
}
