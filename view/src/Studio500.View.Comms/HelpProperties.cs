namespace Studio500.View.Comms;

/// <summary>
/// 0.4.16 one plain-English sentence for every row of the Properties pane (VdObjects.All). Used by the Help topics for each
/// element and as the tooltip when a row has no tooltip of its own. Keyed by View Designer's property name, with the group's
/// sub-group first where two rows share a name ("Border.Width" and the Position and Size "Width"), and an "Element/Name"
/// override where the meaning differs by element. HelpLibrary.Problems() fails if a row has no sentence, so a property added to
/// the pane later cannot ship without one. Each sentence was checked against ApplyVdLook, RenderVd, DrawSlider and the keypads.
/// </summary>
public static class HelpProperties
{
    /// <summary>The Required security row that sits under Access in the Security group (the object's Min role).</summary>
    public const string RequiredSecurity = "The lowest role that may touch this object: None (0) means anyone, otherwise Operator (1), Maintenance (2) or Engineer (3), using the role names of the project. A touch from a lower role opens the ENTER PIN popup instead. New objects start at None (0).";

    static readonly Dictionary<string, string> D = new(StringComparer.OrdinalIgnoreCase)
    {
        // General
        ["Button/Text"] = "The words on the button. The Binding button next to it can show a tag or an expression instead.",
        ["TextDisplay/Text"] = "The text shown. Type it, or use the Binding button to show a tag or an expression. On the ENTER PIN and CONFIRM popups, {PinMask}, {PinMessage} and {Message} are replaced with the live value at run time.",
        ["NumericDisplay/Value"] = "The number shown. Bind it to a PLC address, a Tag Database tag or an expression. With no data it shows # characters.",
        ["NumericInput/Value"] = "The number shown, and the target of the keypad. Bind it to a PLC address, a tag or an HMI tag. The write is checked first (see Security and roles), and a read only target shows a Read only tooltip.",
        ["SliderHorizontal/Value"] = "The number the slider shows and writes. The thumb sits at its place between MinValue and MaxValue.",
        ["SliderVertical/Value"] = "The number the slider shows and writes. The thumb sits at its place between MinValue and MaxValue (MinValue at the bottom).",
        ["TextInput/Text"] = "The text shown and written from the on-screen keyboard. Bind it to a text (STRING) HMI tag.",
        ["MinValue"] = "The value at the low end of the slider. The thumb never goes below it.",
        ["MaxValue"] = "The value at the high end of the slider. The thumb never goes above it.",
        ["WriteMode"] = "When the slider writes. Update on Release writes once, when you let go of the thumb (the only choice).",
        // Thumb
        ["ThumbBorderColor"] = "Color of the one-pixel outline around the thumb.",
        ["ThumbFillColor"] = "Fill color of the thumb.",
        ["ThumbStyle"] = "Shape of the thumb. Square is the only choice.",
        ["ThumbThickness"] = "Length of the thumb along the track, in pixels.",
        // Track
        ["TrackVisible"] = "Turn off to hide the track and the limit bands, leaving only the thumb.",
        ["TrackFillColor"] = "Color of the track.",
        ["TrackThickness"] = "Thickness of the track as a percent of the slider's height (width for a vertical slider).",
        ["TrackCornerRadius"] = "Rounds the ends of the track, in pixels.",
        ["LimitVisible"] = "Turn on to color the track in three bands: below LowLimit, between the limits, and above HighLimit.",
        ["LowLimit"] = "Value where the in-limit band starts. Used only when LimitVisible is on.",
        ["HighLimit"] = "Value where the in-limit band ends. Used only when LimitVisible is on.",
        ["LimitFillColor"] = "Color of the band between LowLimit and HighLimit.",
        ["OutOfLimitFillColor"] = "Color of the bands below LowLimit and above HighLimit.",
        // Appearance
        ["CornerRadius"] = "Rounds the corners of the object, in pixels. 0 is square.",
        ["FillColor"] = "Background color. Empty means no fill, so what is behind the object shows through.",
        ["Opacity"] = "0 (clear) to 100 (solid).",
        ["Visible"] = "Turn off to hide the object when running. In the Designer it stays on the canvas, dimmed, so you can still select it. A hidden object cannot be touched.",
        ["TextAlignment"] = "Where the text sits in the object: Left, Center or Right across, and Top, Middle or Bottom down.",
        ["Border.Color"] = "Color of the border line.",
        ["Border.Style"] = "None draws no border. Solid draws a border of the Width below.",
        ["Border.Width"] = "Thickness of the border line, in pixels. Used only when Style is Solid.",
        ["FontName"] = "The typeface. Arial Unicode MS is not installed on Linux, so the nearest installed sans-serif font draws it.",
        ["FontColor"] = "Color of the text.",
        ["FontSize"] = "Size of the text.",
        ["Bold"] = "Turn on for bold text. Off for normal weight.",
        ["Underline"] = "Turn on to underline the text.",
        ["Padding"] = "Space between the border and the text, in pixels.",
        ["Enabled"] = "Turn off to make the object ignore touches. With UsePredefinedDisabled on, it also draws grayed out.",
        ["UsePredefinedDisabled"] = "When the object is not Enabled, draw the standard gray look instead of your colors.",
        // Numeric
        ["DigitsBeforeDecimal"] = "How many digits fit left of the decimal point. A value that needs more shows # characters instead of a wrong number.",
        ["DigitsAfterDecimal"] = "How many digits are shown right of the decimal point. The number is rounded to this many places. Above 0, the keypad gets a decimal point key.",
        ["LeadingZero"] = "Show 0 before the decimal point (0.5 instead of .5).",
        ["TrailingZeros"] = "Keep zeros after the decimal point (1.50 instead of 1.5).",
        ["Rounding"] = "How extra decimal places are rounded. Nearest is the only choice.",
        ["LeadingZerosFill"] = "Fill the digits left of the decimal point with zeros (00012 instead of 12).",
        // Input
        ["MaskedValue"] = "Show a * for each digit or character instead of the value, so it cannot be read over a shoulder.",
        ["KeypadMaxValue"] = "The largest value the keypad accepts. A larger number is refused with a Not written message.",
        ["KeypadMinValue"] = "The smallest value the keypad accepts. A smaller number is refused with a Not written message.",
        ["KeypadPosition"] = "Where the keypad opens. Middle-center is the only choice.",
        // Position and size
        ["X"] = "Distance from the left edge of the screen, in pixels.",
        ["Y"] = "Distance from the top edge of the screen, in pixels.",
        ["Width"] = "Width of the object, in pixels.",
        ["Height"] = "Height of the object, in pixels.",
        ["Angle"] = "Rotation in degrees around the center of the object.",
        // Security
        ["Access"] = "Inherit means the screen's own Required security applies. Use Required security below to restrict this object by role.",
    };

    static string Key(VdObjects.Def d, VdObjects.Prop p) => (p.SubGroup is null ? "" : p.SubGroup + ".") + p.Name;

    public static bool Has(VdObjects.Def d, VdObjects.Prop p) => D.ContainsKey(d.VdType + "/" + p.Name) || D.ContainsKey(Key(d, p));

    public static string Describe(VdObjects.Def d, VdObjects.Prop p) =>
        D.TryGetValue(d.VdType + "/" + p.Name, out var s) ? s : D.TryGetValue(Key(d, p), out s) ? s : (p.Help ?? "");

    /// <summary>Tooltip text for a Properties row: its own help if it has one, else the sentence here.</summary>
    public static string Tip(VdObjects.Def d, VdObjects.Prop p) => Describe(d, p);
}
