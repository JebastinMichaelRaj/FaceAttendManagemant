using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;

namespace FaceAttend.Models;

/// <summary>Small HTML helpers used by the Razor views (avatars, status badges, percentage bars).</summary>
public static class Ui
{
    private static readonly HtmlEncoder Enc = HtmlEncoder.Default;

    public static IHtmlContent Avatar(string name, string? photoBlob, int size = 40)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = parts.Length == 0 ? "?" : (parts[0][..1] + (parts.Length > 1 ? parts[^1][..1] : "")).ToUpperInvariant();
        var img = string.IsNullOrEmpty(photoBlob) ? "" : $"<img src=\"/media/faces/{Enc.Encode(photoBlob)}\" alt=\"\" loading=\"lazy\" onerror=\"this.remove()\">";
        return new HtmlString($"<span class=\"avatar\" style=\"--s:{size}px\"><b>{Enc.Encode(initials)}</b>{img}</span>");
    }

    public static IHtmlContent Badge(string? status)
    {
        var (cls, icon, text) = status switch
        {
            "Present" => ("success", "check-circle-fill", "Present"),
            "Late" => ("warning", "clock-fill", "Late"),
            "Absent" => ("danger", "x-circle-fill", "Absent"),
            "Excused" => ("info", "shield-check", "Excused"),
            "Open" => ("success", "broadcast", "Open"),
            "Closed" => ("secondary", "lock-fill", "Closed"),
            "Scheduled" => ("primary", "calendar-event", "Scheduled"),
            "Pending" => ("secondary", "hourglass-split", "Pending"),
            null or "" => ("secondary", "dash-circle", "Not marked"),
            _ => ("secondary", "dot", status)
        };
        return new HtmlString($"<span class=\"badge badge-soft bg-{cls}-subtle text-{cls}-emphasis\"><i class=\"bi bi-{icon}\"></i> {Enc.Encode(text)}</span>");
    }

    public static IHtmlContent Percent(decimal? value, decimal threshold = 75)
    {
        if (value is null) return new HtmlString("<span class=\"text-body-tertiary\">&mdash;</span>");
        var v = value.Value;
        var cls = v >= threshold ? "success" : v >= threshold - 10 ? "warning" : "danger";
        return new HtmlString($"<div class=\"pct\"><div class=\"progress\" role=\"progressbar\" aria-valuenow=\"{v:0}\" aria-valuemin=\"0\" aria-valuemax=\"100\">" +
                              $"<div class=\"progress-bar bg-{cls}\" style=\"width:{Math.Min(100, v):0.#}%\"></div></div><span class=\"fw-semibold text-{cls}\">{v:0.#}%</span></div>");
    }
}
