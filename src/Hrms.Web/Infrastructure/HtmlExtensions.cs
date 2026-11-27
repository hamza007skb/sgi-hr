using System.Text.Encodings.Web;
using Hrms.Core.Entities;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Hrms.Web.Infrastructure;

public static class HtmlExtensions
{
    /// <summary>The employee's photo, or coloured initials when there is none.</summary>
    public static IHtmlContent Avatar(this IHtmlHelper html, Employee e, string size = "")
    {
        var name = HtmlEncoder.Default.Encode(e.FullName);
        if (e.PhotoPath is not null)
        {
            var src = $"{html.ViewContext.HttpContext.Request.PathBase}/employees/photo/{e.Id}?v={e.UpdatedAtUtc?.Ticks ?? 0}";
            return new HtmlString($"<img class=\"avatar {size}\" src=\"{src}\" alt=\"{name}\" />");
        }
        return new HtmlString($"<span class=\"avatar {size}\" style=\"--hue:{Ui.AvatarHue(e.FullName)}\" aria-hidden=\"true\">{HtmlEncoder.Default.Encode(Ui.Initials(e.FullName))}</span>");
    }
}

/// <summary>The "Change photo" dialog (Views/Shared/_PhotoModal): where it posts, and whether there's a photo to remove.</summary>
public record PhotoModalModel(string Url, bool HasPhoto, string Title = "Change photo");
