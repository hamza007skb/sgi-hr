using System.Globalization;
using System.Net;
using System.Text;

namespace Hrms.Web.Services.Email;

/// <summary>
/// Builds an email's HTML and plain-text bodies together, from blocks. Every value is
/// HTML-encoded here, so a candidate called &lt;script&gt; is just a name in someone's inbox.
/// </summary>
public sealed class EmailContent
{
    private readonly StringBuilder _html = new();
    private readonly StringBuilder _text = new();

    public static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    public EmailContent Greeting(string? name)
    {
        _html.Append($"<p style=\"margin:0 0 16px\">Hello {E(string.IsNullOrWhiteSpace(name) ? "there" : name)},</p>");
        _text.AppendLine($"Hello {(string.IsNullOrWhiteSpace(name) ? "there" : name)},").AppendLine();
        return this;
    }

    public EmailContent Para(string text)
    {
        _html.Append($"<p style=\"margin:0 0 16px\">{E(text)}</p>");
        _text.AppendLine(text).AppendLine();
        return this;
    }

    /// <summary>A label/value table, e.g. dates and leave type.</summary>
    public EmailContent Details(params (string Label, string? Value)[] rows)
    {
        _html.Append("<table role=\"presentation\" style=\"border-collapse:collapse;margin:0 0 20px;width:100%;background:#f8fafc;border-radius:8px\">");
        foreach (var (label, value) in rows.Where(r => !string.IsNullOrWhiteSpace(r.Value)))
        {
            _html.Append($"<tr><td style=\"padding:8px 14px;color:#64748b;width:38%;vertical-align:top\">{E(label)}</td><td style=\"padding:8px 14px;color:#0f172a;font-weight:600\">{E(value)}</td></tr>");
            _text.AppendLine($"{label}: {value}");
        }
        _html.Append("</table>");
        _text.AppendLine();
        return this;
    }

    public EmailContent Quote(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return this;
        _html.Append($"<blockquote style=\"margin:0 0 20px;padding:10px 14px;border-left:3px solid #c7d2fe;color:#334155;background:#f8fafc\">{E(text)}</blockquote>");
        _text.AppendLine($"\"{text}\"").AppendLine();
        return this;
    }

    public EmailContent Button(string label, string url)
    {
        _html.Append($"<p style=\"margin:8px 0 24px\"><a href=\"{E(url)}\" style=\"display:inline-block;background:#4f46e5;color:#ffffff;text-decoration:none;font-weight:600;padding:11px 20px;border-radius:8px\">{E(label)}</a></p>");
        _text.AppendLine($"{label}: {url}").AppendLine();
        return this;
    }

    public EmailContent Small(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return this;
        _html.Append($"<p style=\"margin:0 0 12px;font-size:13px;color:#64748b\">{E(text)}</p>");
        _text.AppendLine(text).AppendLine();
        return this;
    }

    /// <summary>Wraps the blocks in the shared layout: company name as the header, a short footer.</summary>
    public (string Html, string Text) Render(string companyName, string heading, string footer)
    {
        var html = $"""
            <!DOCTYPE html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"></head>
            <body style="margin:0;padding:0;background:#f1f5f9;font-family:Segoe UI,Helvetica,Arial,sans-serif;font-size:15px;line-height:1.55;color:#334155">
            <table role="presentation" width="100%" style="background:#f1f5f9;padding:24px 12px"><tr><td align="center">
            <table role="presentation" width="100%" style="max-width:600px;background:#ffffff;border-radius:12px;overflow:hidden">
            <tr><td style="background:#312e81;padding:18px 28px;color:#ffffff;font-weight:700;font-size:16px">{E(companyName)}</td></tr>
            <tr><td style="padding:28px">
            <h1 style="margin:0 0 18px;font-size:20px;color:#0f172a">{E(heading)}</h1>
            {_html}
            </td></tr>
            <tr><td style="padding:16px 28px;background:#f8fafc;color:#94a3b8;font-size:12px">{E(footer)}</td></tr>
            </table></td></tr></table></body></html>
            """;
        var text = $"{heading}\n{new string('=', Math.Min(heading.Length, 60))}\n\n{_text}--\n{footer}\n";
        return (html, text);
    }
}

/// <summary>An iCalendar invitation (RFC 5545), so interviews land in Outlook, Gmail or a phone calendar.</summary>
public static class CalendarInvite
{
    public static string Build(string uid, int sequence, bool cancel, DateTime startUtc, DateTime endUtc, string summary, string? location,
        string description, string organizerEmail, string organizerName, IEnumerable<(string Email, string? Name)> attendees)
    {
        static string Fmt(DateTime utc) => utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        // Escape per RFC 5545 §3.3.11: backslash, semicolon, comma and newlines.
        static string Esc(string? s) => (s ?? "").Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");

        var lines = new List<string>
        {
            "BEGIN:VCALENDAR", "PRODID:-//HRMS//Hiring//EN", "VERSION:2.0", "CALSCALE:GREGORIAN",
            cancel ? "METHOD:CANCEL" : "METHOD:REQUEST",
            "BEGIN:VEVENT",
            $"UID:{uid}", $"SEQUENCE:{sequence}", $"DTSTAMP:{Fmt(DateTime.UtcNow)}",
            $"DTSTART:{Fmt(startUtc)}", $"DTEND:{Fmt(endUtc)}",
            $"SUMMARY:{Esc(summary)}", $"DESCRIPTION:{Esc(description)}",
            $"ORGANIZER;CN={Esc(organizerName)}:mailto:{organizerEmail}",
            cancel ? "STATUS:CANCELLED" : "STATUS:CONFIRMED",
        };
        if (!string.IsNullOrWhiteSpace(location)) lines.Add($"LOCATION:{Esc(location)}");
        foreach (var (email, name) in attendees)
            lines.Add($"ATTENDEE;CN={Esc(name ?? email)};ROLE=REQ-PARTICIPANT;RSVP=TRUE:mailto:{email}");
        lines.AddRange(["END:VEVENT", "END:VCALENDAR"]);
        return string.Join("\r\n", lines.Select(Fold)) + "\r\n";
    }

    /// <summary>Lines longer than 75 octets are folded with CRLF + space, as calendar clients require.</summary>
    private static string Fold(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) <= 75) return line;
        var sb = new StringBuilder();
        var count = 0;
        foreach (var ch in line)
        {
            var size = Encoding.UTF8.GetByteCount(ch.ToString());
            if (count + size > 74) { sb.Append("\r\n "); count = 1; }
            sb.Append(ch);
            count += size;
        }
        return sb.ToString();
    }
}
