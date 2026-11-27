using Hrms.Web.Infrastructure;

namespace Hrms.Tests;

/// <summary>Formatted job text: kept as formatting only, since it is shown on the public careers page.</summary>
public class RichTextTests
{
    [Fact]
    public void Formatting_is_kept()
    {
        const string html = "<p style=\"text-align: center; line-height: 1.5\"><b>Senior</b> <span style=\"font-family: Arial; font-size: 14pt; color: rgb(192, 0, 0); background-color: rgb(255, 255, 0)\">Accountant</span></p>"
            + "<ol style=\"list-style-type: lower-alpha\"><li>ACCA <sub>2</sub><sup>nd</sup></li></ol><p style=\"border-bottom: 1px solid #333; padding: 2px 6px\">x</p>";
        var clean = RichText.Clean(html)!;
        foreach (var kept in new[] { "<b>Senior</b>", "text-align: center", "font-family: Arial", "font-size: 14pt", "color: rgba(192, 0, 0, 1)", "list-style-type: lower-alpha", "<sub>2</sub>", "<sup>nd</sup>", "border-bottom: 1px solid" })
            Assert.Contains(kept, clean);
    }

    [Fact]
    public void Anything_that_could_run_or_load_is_removed()
    {
        const string html = "<p onclick=\"steal()\">Hi<script>alert(1)</script><img src=x onerror=alert(2)>"
            + "<a href=\"javascript:alert(3)\">link</a><span style=\"background-image: url(javascript:alert(4)); color: red\">red</span>"
            + "<iframe src=\"https://evil\"></iframe><style>p{}</style></p>";
        var clean = RichText.Clean(html)!;
        foreach (var gone in new[] { "onclick", "<script", "alert", "<img", "onerror", "<a", "href", "url(", "<iframe", "<style" })
            Assert.DoesNotContain(gone, clean, StringComparison.OrdinalIgnoreCase);
        // The words stay.
        Assert.Contains("Hi", clean);
        Assert.Contains("link", clean);
        Assert.Contains("red", clean);
    }

    [Fact]
    public void Empty_editor_text_is_nothing_and_plain_text_stays_plain()
    {
        Assert.Null(RichText.Clean("<p><br></p>"));
        Assert.Null(RichText.Clean("<p>&nbsp; </p><ul><li></li></ul>"));
        Assert.Null(RichText.Clean("   "));
        Assert.Equal("Line one\nLine two", RichText.Clean("  Line one\nLine two "));
        // Plain text is shown encoded, keeping its lines; editor HTML as cleaned HTML.
        Assert.Equal("<div class=\"job-body\">a &lt;b&gt;</div>", RichText.Render("a <b>", "job-body").ToString());
        Assert.Equal("<div class=\"job-body rich-text\"><p>Hi</p></div>", RichText.Render("<p onclick=\"x()\">Hi</p>", "job-body").ToString());
    }
}
