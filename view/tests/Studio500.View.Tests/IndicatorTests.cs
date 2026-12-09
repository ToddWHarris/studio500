using Studio500.View.Comms;

/// <summary>indicator: 0.3.12.1 Studio 500 Logic 2x2 running-status indicator model (no display server): exact RGBA and
/// opacity per state, the 0-1-2-3-0 step, default and compact geometry, the comms mapping and the title strip slot.
/// Usage: Studio500.View.Tests indicator</summary>
static class IndicatorTests
{
    public static void Run(Action<bool, string> Check)
    {
        string H(Rgba c) => c.Hex;
        Check(H(RunIndicatorModel.EmeraldBright) == "#2ECC71", "EmeraldBright #2ECC71");
        Check(H(RunIndicatorModel.Emerald) == "#1F8A4C", "Emerald #1F8A4C");
        Check(H(RunIndicatorModel.FaultGray) == "#8A94A1", "fault gray #8A94A1");

        // Running: active cell bright, other three argb(110,31,138,76), opacity 1.0.
        for (int active = 0; active < 4; active++)
            for (int i = 0; i < 4; i++)
            {
                var c = RunIndicatorModel.CellColor(RunIndicatorState.Running, i, active);
                var want = i == active ? new Rgba(255, 0x2E, 0xCC, 0x71) : new Rgba(110, 31, 138, 76);
                Check(c == want, $"Running active={active} cell{i} = {c.Hex}");
            }
        Check(RunIndicatorModel.RunningDim.Hex == "#6E1F8A4C", "Running dim cell #6E1F8A4C");
        Check(RunIndicatorModel.Opacity(RunIndicatorState.Running) == 1.0, "Running opacity 1.0");

        // Stopped: 2ECC71, B21F8A4C, 8C1F8A4C, 2ECC71 at opacity 0.55, whatever the active index.
        string[] stopped = ["#2ECC71", "#B21F8A4C", "#8C1F8A4C", "#2ECC71"];
        foreach (var active in new[] { 0, 2 })
            for (int i = 0; i < 4; i++)
                Check(RunIndicatorModel.CellColor(RunIndicatorState.Stopped, i, active).Hex == stopped[i], $"Stopped cell{i} = {stopped[i]} (active {active})");
        Check(RunIndicatorModel.StoppedTopRight == new Rgba(178, 31, 138, 76) && RunIndicatorModel.StoppedBottomLeft == new Rgba(140, 31, 138, 76), "Stopped alphas 178 and 140");
        Check(RunIndicatorModel.Opacity(RunIndicatorState.Stopped) == 0.55, "Stopped opacity 0.55");

        // Fault: all four 8A94A1 at 1.0.
        for (int i = 0; i < 4; i++)
            Check(RunIndicatorModel.CellColor(RunIndicatorState.Fault, i, 1) == new Rgba(255, 0x8A, 0x94, 0xA1), $"Fault cell{i} = #8A94A1");
        Check(RunIndicatorModel.Opacity(RunIndicatorState.Fault) == 1.0, "Fault opacity 1.0");

        // Step 0 -> 1 -> 2 -> 3 -> 0 every 250 ms.
        int a = 0; var seq = new List<int> { a };
        for (int n = 0; n < 8; n++) { a = RunIndicatorModel.Next(a); seq.Add(a); }
        Check(string.Join(",", seq) == "0,1,2,3,0,1,2,3,0", "step progression " + string.Join(",", seq));
        Check(RunIndicatorModel.StepMs == 250, "step interval 250 ms");

        // Cells: 0 TL, 1 TR, 2 BL, 3 BR.
        Check(RunIndicatorModel.Cell(0) == (0, 0) && RunIndicatorModel.Cell(1) == (0, 1) && RunIndicatorModel.Cell(2) == (1, 0) && RunIndicatorModel.Cell(3) == (1, 1), "cell order TL, TR, BL, BR");

        // Geometry.
        var d = RunIndicatorModel.Geometry(false);
        Check(d == new RunIndicatorGeometry(28, 1.5, 3), "default 28x28, margin 1.5, radius 3");
        Check(d.Size / 2 - 2 * d.CellMargin == 11 && 2 * d.CellMargin == 3, "default cells 11x11 with a 3 px gap");
        var cpt = RunIndicatorModel.Geometry(true);
        Check(cpt == new RunIndicatorGeometry(20, 1, 2), "compact 20x20, margin 1, radius 2");
        Check(cpt.Size / 2 - 2 * cpt.CellMargin == 8 && 2 * cpt.CellMargin == 2, "compact cells 8x8 with a 2 px gap");

        // Run-time comms mapping.
        Check(RunIndicatorModel.FromComms(true, Quality.Good) == RunIndicatorState.Running, "polling + good polls = Running");
        Check(RunIndicatorModel.FromComms(true, Quality.Bad) == RunIndicatorState.Fault, "polling + comms lost = Fault");
        Check(RunIndicatorModel.FromComms(true, Quality.Unknown) == RunIndicatorState.Stopped, "polling, no result yet = Stopped");
        foreach (var q in new[] { Quality.Good, Quality.Bad, Quality.Unknown })
            Check(RunIndicatorModel.FromComms(false, q) == RunIndicatorState.Stopped, "not polling (" + q + ") = Stopped");
        Check(RunIndicatorModel.RuntimeTip(RunIndicatorState.Running, "127.0.0.1:44838").StartsWith("Running") &&
              RunIndicatorModel.RuntimeTip(RunIndicatorState.Fault, "x").StartsWith("Comms lost") &&
              RunIndicatorModel.RuntimeTip(RunIndicatorState.Stopped, "x").StartsWith("Stopped"), "run-time tooltips name the state");
        Check(RunIndicatorModel.DesignerTip(RunIndicatorState.Running) == "Test Run is running" && RunIndicatorModel.DesignerTip(RunIndicatorState.Stopped).StartsWith("Stopped"), "Designer tooltips");
        foreach (var s in new[] { RunIndicatorModel.RuntimeTip(RunIndicatorState.Fault, "x"), RunIndicatorModel.DesignerTip(RunIndicatorState.Stopped) })
            Check(!s.Contains('\u2014'), "no em dash in tooltip");

        // Title strip slot: 28x28, inside the strip, between Help and the pill, no overlap (normal and Test Run).
        foreach (var tr in new[] { false, true })
        {
            var L = TitleStripLayout.Compute(tr);
            Check(L.Run.W == 28 && L.Run.H == 28 && L.Run.Y == 18 && L.Run.Bottom <= TitleStripLayout.Height, $"run slot 28x28 centered in the 64 px strip testRun={tr}");
            Check(L.Help.Right + TitleStripLayout.Gap <= L.Run.X && L.Run.Right + TitleStripLayout.Gap <= L.Pill.X, $"run slot between Help and the pill testRun={tr}");
            Check(TitleStripLayout.Overlap(L) is null, $"no overlap with the run slot testRun={tr}");
            Check(L.Title.W >= TitleStripLayout.TitleMinW, $"title still has room testRun={tr} ({L.Title.W})");
        }
    }
}
