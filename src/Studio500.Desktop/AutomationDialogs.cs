// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// (Logic 1.10.0): message box commands for the automation port (Ui.OpenDialogs): read them and press their buttons.
using System.Text.Json.Nodes;
using Studio500.Core.Automation;
using static Studio500.Core.Automation.AutomationServer;

namespace Studio500.Desktop;

static class AutomationDialogs
{
    public static void Add(AutomationServer s)
    {
        s.Add("dialogs", "Open message boxes: id, title, text, buttons.", _ => Task.FromResult(Ok(new JsonObject { ["dialogs"] = DialogsJson() })));
        s.Add("dialog/press", "Press a message box button. {\"button\":\"OK\", \"id\":n or \"title\":\"...\" (default: newest)}", a =>
        {
            if (AutomationUi.Refused() is { } no) return Task.FromResult(no);
            var dl = Ui.OpenDialogs;
            int? id = Int(a, "id"); string? title = Str(a, "title"); string? btn = Str(a, "button");
            var dg = id is int i ? dl.FirstOrDefault(x => x.Id == i) : title is not null ? dl.LastOrDefault(x => x.Title.Contains(title, StringComparison.OrdinalIgnoreCase)) : dl.LastOrDefault();
            if (dg is null) return Task.FromResult(Fail("no such message box open"));
            if (btn is null) return Task.FromResult(Fail("give \"button\": one of " + string.Join(", ", dg.Buttons)));
            return Task.FromResult(dg.Press(btn) ? Ok(new JsonObject { ["pressed"] = btn, ["title"] = dg.Title }) : Fail("'" + btn + "' is not an enabled button; buttons: " + string.Join(", ", dg.Buttons)));
        });
    }

    public static JsonArray DialogsJson()
    {
        var arr = new JsonArray();
        foreach (var dg in Ui.OpenDialogs)
        {
            var b = new JsonArray(); foreach (var x in dg.Buttons) b.Add(x);
            arr.Add(new JsonObject { ["id"] = dg.Id, ["title"] = dg.Title, ["text"] = dg.Text, ["buttons"] = b });
        }
        return arr;
    }
}
