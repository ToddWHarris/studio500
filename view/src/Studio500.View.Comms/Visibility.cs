using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>
/// (0.3.4): the Designer's "Visible tag" field (screen key <c>visibleTag</c>), honored by the runtime on every object type.
/// Follows View Designer's common Visible property (Help 11.01, graphic element common properties: "Specifies if the graphic
/// element is visible on the HMI device. Visible - selected, Not visible - cleared"), bound to a tag:
/// a bit address is visible at 1 and hidden at 0; a word address is visible when nonzero and hidden at 0.
/// No data (comms not Good, the address not polled yet, or an address that does not parse) is not documented by View Designer
/// for Visible. Studio 500 View shows the object (<see cref="ShowWhenNoData"/>) so it draws its own NO DATA state ("####", "?",
/// NO COMMS, disabled button) instead of disappearing. A hidden object is not drawn and cannot be touched.
/// </summary>
public static class VisibleBinding
{
    public enum State { Visible, Hidden, NoData }

    /// <summary>Default true: with no data an object stays shown and draws its own no-data look. One line to flip.</summary>
    public const bool ShowWhenNoData = true;

    public const string Key = "visibleTag";

    /// <summary>The object's Visible tag, or null when it has none (always visible).</summary>
    public static string? TagOf(JsonObject o) =>
        o[Key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    public static State Evaluate(object? value, Quality quality)
    {
        if (quality != Quality.Good) return State.NoData;
        return value switch
        {
            bool b => b ? State.Visible : State.Hidden,
            short s => s != 0 ? State.Visible : State.Hidden,
            int i => i != 0 ? State.Visible : State.Hidden,
            float f => f != 0f ? State.Visible : State.Hidden,
            double d => d != 0d ? State.Visible : State.Hidden,
            _ => State.NoData,
        };
    }

    /// <summary>Phase 1: Visible bound to any binding (tag, system tag, expression). Null = no data. VD truth: 0 hidden,
    /// nonzero shown; a string result is not a valid condition (VD) and counts as no data.</summary>
    public static State EvaluateBinding(object? value)
    {
        if (value is null || value is string) return State.NoData;
        try { return Expr.Truth(value) ? State.Visible : State.Hidden; } catch (ExprNoDataException) { return State.NoData; }
    }

    public static bool IsShown(State s) => s == State.Visible || (s == State.NoData && ShowWhenNoData);
}
