// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// local automation command port for the Studio 500 apps, so scripts and bots drive the
// real UI without mouse clicks (11/28 footage retakes failed when xdotool clicks at fixed screen positions missed controls).
// Rules: 127.0.0.1 only, off by default (an app turns it on only with --automation-port N or STUDIO500_AUTOMATION_PORT=N).
// Protocol: HTTP/1.1 JSON. GET /help lists the commands. GET /<cmd> or POST /<cmd> with a JSON object body. Every reply is
// {"ok":true,...} or {"ok":false,"error":"..."}. Handlers run on the app's UI thread through the dispatcher the app passes in.
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio500.Core.Automation;

public sealed class AutomationServer : IDisposable
{
    public const string EnvVar = "STUDIO500_AUTOMATION_PORT";
    public const string Flag = "--automation-port";

    public sealed record Command(string Name, string Help, Func<JsonObject, Task<JsonObject>> Run);

    readonly HttpListener _http = new();
    readonly Dictionary<string, Command> _cmds = new(StringComparer.OrdinalIgnoreCase);
    readonly Func<Func<Task<JsonObject>>, Task<JsonObject>> _ui;
    readonly CancellationTokenSource _stop = new();
    public string App { get; }
    public int Port { get; }
    public string Url => "http://127.0.0.1:" + Port + "/";

    /// <summary>The port to use, or null when automation is off (the default). Flag wins over the environment.</summary>
    public static int? RequestedPort(string[] args)
    {
        string? v = null;
        int i = Array.IndexOf(args, Flag);
        if (i >= 0 && i + 1 < args.Length) v = args[i + 1];
        v ??= Environment.GetEnvironmentVariable(EnvVar);
        return int.TryParse(v, out var p) && p is > 1024 and < 65536 ? p : null;
    }

    /// <param name="ui">Runs a handler on the UI thread and returns its result.</param>
    public AutomationServer(string app, int port, Func<Func<Task<JsonObject>>, Task<JsonObject>> ui)
    {
        App = app; Port = port; _ui = ui;
        _http.Prefixes.Add(Url);
        Add("help", "List the commands.", _ => Task.FromResult(HelpJson()));
    }

    public void Add(string name, string help, Func<JsonObject, Task<JsonObject>> run) => _cmds[name.Trim('/')] = new Command(name.Trim('/'), help, run);

    JsonObject HelpJson()
    {
        var list = new JsonArray();
        foreach (var c in _cmds.Values.OrderBy(c => c.Name)) list.Add(new JsonObject { ["cmd"] = c.Name, ["help"] = c.Help });
        return new JsonObject { ["ok"] = true, ["app"] = App, ["url"] = Url, ["commands"] = list };
    }

    public static JsonObject Ok(JsonObject? o = null) { o ??= new JsonObject(); o["ok"] = true; return o; }
    public static JsonObject Fail(string why) => new() { ["ok"] = false, ["error"] = why };

    /// <summary>Start listening on 127.0.0.1 only. Throws when the port cannot be opened.</summary>
    public void Start()
    {
        _http.Start();
        _ = Task.Run(Loop);
    }

    async Task Loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _http.GetContextAsync().ConfigureAwait(false); }
            catch { if (_stop.IsCancellationRequested) return; continue; }
            _ = Task.Run(() => Serve(ctx));
        }
    }

    async Task Serve(HttpListenerContext ctx)
    {
        JsonObject reply;
        try
        {
            if (!IPAddress.IsLoopback(ctx.Request.RemoteEndPoint.Address)) reply = Fail("loopback only");
            else
            {
                string name = (ctx.Request.Url?.AbsolutePath ?? "/").Trim('/');
                if (name.Length == 0) name = "help";
                JsonObject args = new();
                if (ctx.Request.HasEntityBody)
                {
                    using var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    var body = await r.ReadToEndAsync().ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(body)) args = JsonNode.Parse(body) as JsonObject ?? throw new JsonException("body must be a JSON object");
                }
                foreach (var k in ctx.Request.QueryString.AllKeys) if (k is not null) args[k] = ctx.Request.QueryString[k];
                reply = _cmds.TryGetValue(name, out var c)
                    ? await _ui(() => c.Run(args)).ConfigureAwait(false)
                    : Fail("unknown command '" + name + "'; GET /help lists them");
            }
        }
        catch (Exception ex) { reply = Fail(ex.Message); }
        try
        {
            var bytes = Encoding.UTF8.GetBytes(reply.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
            ctx.Response.ContentType = "application/json";
            ctx.Response.StatusCode = reply["ok"]?.GetValue<bool>() == true ? 200 : 400;
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            ctx.Response.Close();
        }
        catch { }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _http.Stop(); _http.Close(); } catch { }
    }

    /// <summary>Helpers for handlers.</summary>
    public static string? Str(JsonObject a, string k) => a[k] is JsonValue v ? v.ToString() : null;
    public static int? Int(JsonObject a, string k) => a[k] is JsonValue v && int.TryParse(v.ToString(), out var n) ? n : null;
    public static bool Bool(JsonObject a, string k, bool def) => a[k] is JsonValue v ? (bool.TryParse(v.ToString(), out var b) ? b : def) : def;
}
