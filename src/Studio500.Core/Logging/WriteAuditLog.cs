// Copyright (c) Bartlow Enterprises. All rights reserved.
// Append-only CSV audit log of every OPC UA write attempt, accepted or not.
// One file per local day: <auditLogDirectory>/writes-YYYYMMDD.csv. The server
// only ever appends; it never rewrites or deletes these files.
// Columns: time_local (ISO 8601 with offset), user, session, client, node,
// plc_address, old_value, new_value, readback, result, detail.

using System.Globalization;
using System.Text;

namespace Studio500.Core.Logging;

public sealed record WriteAuditEntry(
    DateTimeOffset TimeLocal,
    string User,
    string Session,
    string Client,
    string Node,
    string PlcAddress,
    string OldValue,
    string NewValue,
    string Readback,
    string Result,
    string Detail);

public sealed class WriteAuditLog
{
    private const string Header = "time_local,user,session,client,node,plc_address,old_value,new_value,readback,result,detail";
    private readonly string _dir;
    private readonly object _lock = new();

    public WriteAuditLog(string directory)
    {
        _dir = directory;
        Directory.CreateDirectory(_dir);
    }

    public string PathFor(DateTimeOffset t) => Path.Combine(_dir, $"writes-{t:yyyyMMdd}.csv");

    public void Append(WriteAuditEntry e)
    {
        string line = string.Join(",",
            Csv(e.TimeLocal.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture)),
            Csv(e.User), Csv(e.Session), Csv(e.Client), Csv(e.Node), Csv(e.PlcAddress),
            Csv(e.OldValue), Csv(e.NewValue), Csv(e.Readback), Csv(e.Result), Csv(e.Detail));
        lock (_lock)
        {
            string path = PathFor(e.TimeLocal);
            bool isNew = !File.Exists(path);
            using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            using var w = new StreamWriter(fs, new UTF8Encoding(false));
            if (isNew) w.WriteLine(Header);
            w.WriteLine(line);
            w.Flush();
            fs.Flush(flushToDisk: true);
        }
    }

    private static string Csv(string? v)
    {
        v ??= "";
        // Guard against CSV formula injection when the file is opened in a spreadsheet.
        if (v.Length > 0 && v[0] is '=' or '+' or '@') v = "'" + v;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}
