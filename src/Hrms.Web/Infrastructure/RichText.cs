using System.Net;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Ganss.Xss;
using Microsoft.AspNetCore.Html;

namespace Hrms.Web.Infrastructure;

/// <summary>
/// Formatted text typed in the rich text editor (rich-editor.js), such as a job's description.
/// It is kept as HTML cleaned down to formatting only: no scripts, links, images or event
/// handlers, since it is shown on the public careers page. Text saved before the editor existed
/// is plain and is shown as it always was.
/// </summary>
public static partial class RichText
{
    private static readonly string[] Tags =
        ["p", "div", "br", "span", "b", "strong", "i", "em", "u", "s", "strike", "del", "sub", "sup", "ul", "ol", "li", "h1", "h2", "h3", "h4", "blockquote", "hr"];

    // Shorthands (border, padding) are split into their parts by the CSS parser, so the parts are listed too.
    private static readonly string[] Css =
    [
        "font-family", "font-size", "font-weight", "font-style", "color", "background-color", "text-decoration", "text-decoration-line",
        "text-decoration-style", "text-decoration-color", "text-align", "text-transform", "text-shadow", "line-height", "list-style-type",
        "margin-left", "padding", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "border", "border-width", "border-style", "border-color",
        .. new[] { "top", "right", "bottom", "left" }.SelectMany(side => new[] { $"border-{side}", $"border-{side}-width", $"border-{side}-style", $"border-{side}-color" }),
    ];

    /// <summary>Removed with what is inside them, not just the tag: the text of a script is no use as words.</summary>
    private static readonly HashSet<string> Drop = ["script", "style", "iframe", "object", "embed", "noscript", "template", "textarea", "select", "title", "svg", "math", "head"];

    // A new sanitizer per call: cheap at this volume, and nothing shared between requests.
    private static HtmlSanitizer Sanitizer()
    {
        // Other tags that aren't allowed (Word's <o:p>, <font>, a pasted <a>) go, but their words stay.
        var s = new HtmlSanitizer { KeepChildNodes = true };
        s.RemovingTag += (_, e) => { if (Drop.Contains(e.Tag.LocalName.ToLowerInvariant())) e.Tag.InnerHtml = ""; };
        s.AllowedTags.Clear();
        foreach (var t in Tags) s.AllowedTags.Add(t);
        s.AllowedAttributes.Clear();
        s.AllowedAttributes.Add("style");
        s.AllowedCssProperties.Clear();
        foreach (var c in Css) s.AllowedCssProperties.Add(c);
        s.AllowedSchemes.Clear();
        s.AllowedAtRules.Clear();
        return s;
    }

    /// <summary>The editor saves HTML; anything else is plain text from before it.</summary>
    public static bool IsHtml(string? text) => text?.TrimStart().StartsWith('<') == true;

    /// <summary>Editor HTML cleaned for saving, or plain text trimmed; null when there are no words in it.</summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!IsHtml(text)) return text.Trim();
        var html = Sanitizer().Sanitize(text).Trim();
        return HasWords(html) ? html : null;
    }

    /// <summary>Shown in a div of the given classes: cleaned again on the way out, or plain text with its line breaks.</summary>
    public static IHtmlContent Render(string? text, string cssClass)
    {
        if (string.IsNullOrWhiteSpace(text)) return HtmlString.Empty;
        return IsHtml(text)
            ? new HtmlString($"<div class=\"{cssClass} rich-text\">{Sanitizer().Sanitize(text)}</div>")
            : new HtmlString($"<div class=\"{cssClass}\">{HtmlEncoder.Default.Encode(text)}</div>");
    }

    private static bool HasWords(string html) => !string.IsNullOrWhiteSpace(WebUtility.HtmlDecode(Tag().Replace(html, " ")).Replace(' ', ' '));

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();
}
