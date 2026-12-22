using System.Text.RegularExpressions;

namespace EdgeWidgets.Core.Config;

/// <summary>
/// "Show one part of the page": CSS that hides everything except one element and lets that
/// element fill the widget.
/// </summary>
public static partial class WidgetFocus
{
    /// <summary>
    /// A selector is used inside a style sheet, so it may not contain characters that could end
    /// the rule or start another one.
    /// </summary>
    public static bool IsSafeSelector(string? selector) =>
        !string.IsNullOrWhiteSpace(selector) && selector.Length <= 1000 && selector.IndexOfAny(new[] { '{', '}', ';', '<', '@' }) < 0;

    /// <summary>Only rgb()/rgba() colours or #hex, as the picker reports them.</summary>
    public static bool IsSafeColour(string? colour) => !string.IsNullOrEmpty(colour) && ColourRegex().IsMatch(colour);

    public static string Css(string? selector, string? background)
    {
        if (!IsSafeSelector(selector)) return "";
        string s = selector!.Trim();
        string bg = IsSafeColour(background) ? background! : "Canvas";
        // Every rule only applies while the part exists (:has), so if the site changes and the
        // part is gone, the whole page shows instead of an empty widget.
        string when = $"html:has({s})";
        return
            $"{when}, {when} body {{ overflow: hidden !important; }}\n" +
            $"{when} body * {{ visibility: hidden !important; }}\n" +
            $"{when} {s}, {when} {s} * {{ visibility: visible !important; }}\n" +
            $"{when} {s} {{ position: fixed !important; inset: 0 !important; width: auto !important; height: auto !important; " +
            "max-width: none !important; max-height: none !important; margin: 0 !important; transform: none !important; " +
            $"overflow: auto !important; z-index: 2147483646 !important; background-color: {bg} !important; }}";
    }

    [GeneratedRegex(@"^(rgba?\(\s*[\d.]+\s*,\s*[\d.]+\s*,\s*[\d.]+\s*(,\s*[\d.]+\s*)?\)|#[0-9a-fA-F]{3,8})$")]
    private static partial Regex ColourRegex();
}
