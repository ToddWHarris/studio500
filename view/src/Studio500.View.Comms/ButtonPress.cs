namespace Studio500.View.Comms;

/// <summary>
/// Visual press / hold for Runtime and Test Run, independent of whether a PLC write can be sent (0.3.12.6).
/// An unbound or offline button still shows the inset bevel and honors holdMs; CanWrite is what gates Run().
/// </summary>
public static class ButtonPress
{
    public static bool CanWrite(bool disabled, bool commsGood, int userRole, int minRole, bool windowOpen, bool plcOk) =>
        !disabled && commsGood && userRole >= minRole && windowOpen && plcOk;

    public static bool CanAnimate(bool disabled, int minRole, int userRole) =>
        !disabled && !WidgetSecurity.RequiresPin(minRole, userRole, disabled);
}

public sealed class ButtonPressState
{
    public bool Pressed { get; private set; }
    public bool Inset => Pressed;
    long _at;

    public void Down(long nowMs)
    {
        Pressed = true;
        _at = nowMs;
    }

    public int RemainingHold(long nowMs, int holdMs) =>
        Pressed ? Math.Max(0, holdMs - (int)(nowMs - _at)) : 0;

    /// <summary>Ends the press. Returns remaining hold milliseconds; 0 means the inset should clear now.</summary>
    public int Up(long nowMs, int holdMs)
    {
        if (!Pressed) return 0;
        var left = RemainingHold(nowMs, holdMs);
        if (left == 0) Pressed = false;
        return left;
    }

    public void HoldElapsed() => Pressed = false;
}
