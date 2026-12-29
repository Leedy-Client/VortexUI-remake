using System.Globalization;

namespace VortexUI.Core;

/// <summary>Uhrzeit an anderen Orten.</summary>
public static class WorldClock
{
    /// <summary>Kennungen der IANA, die .NET unter Windows und macOS versteht.</summary>
    public static readonly IReadOnlyList<(string Id, string Name)> Places =
    [
        ("America/Anchorage", "Anchorage"), ("Europe/Athens", "Athen"), ("Pacific/Auckland", "Auckland"), ("Asia/Bangkok", "Bangkok"), ("Europe/Berlin", "Berlin"), ("America/Argentina/Buenos_Aires", "Buenos Aires"),
        ("America/Chicago", "Chicago"), ("America/Denver", "Denver"), ("Asia/Dubai", "Dubai"), ("Asia/Hong_Kong", "Hongkong"), ("Pacific/Honolulu", "Honolulu"), ("Europe/Istanbul", "Istanbul"), ("Asia/Jakarta", "Jakarta"),
        ("Africa/Johannesburg", "Johannesburg"), ("Africa/Cairo", "Kairo"), ("Africa/Lagos", "Lagos"), ("Europe/Lisbon", "Lissabon"), ("Europe/London", "London"), ("America/Los_Angeles", "Los Angeles"),
        ("America/Mexico_City", "Mexiko-Stadt"), ("Europe/Moscow", "Moskau"), ("Asia/Kolkata", "Mumbai"), ("Africa/Nairobi", "Nairobi"), ("America/New_York", "New York"), ("Europe/Paris", "Paris"), ("Asia/Shanghai", "Peking"),
        ("Atlantic/Reykjavik", "Reykjavik"), ("America/Sao_Paulo", "São Paulo"), ("Asia/Seoul", "Seoul"), ("Asia/Singapore", "Singapur"), ("Australia/Sydney", "Sydney"), ("Asia/Tokyo", "Tokio"), ("America/Toronto", "Toronto"),
    ];

    /// <summary>Ortszeit oder null, wenn das System die Zeitzone nicht kennt.</summary>
    public static DateTime? At(string id, DateTime utc) => TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? TimeZoneInfo.ConvertTimeFromUtc(utc, zone) : null;

    /// <summary>„Heute, +6 Std“ aus Sicht der eigenen Uhr.</summary>
    public static string Difference(DateTime there, DateTime here)
    {
        var day = (there.Date - here.Date).Days switch { < 0 => "Gestern", 0 => "Heute", _ => "Morgen" };
        var hours = Math.Round((there - here).TotalMinutes) / 60;
        return hours == 0 ? day + ", gleiche Zeit" : $"{day}, {hours.ToString("+0.##;\u22120.##", CultureInfo.GetCultureInfo("de-DE"))} Std";
    }
}

/// <summary>Tage bis zu einem Datum.</summary>
public static class DayCount
{
    /// <summary>Der nächste Termin. Ein jährlicher rückt weiter, sobald er vorbei ist.</summary>
    public static DateOnly Next(DateOnly date, bool yearly, DateOnly today)
    {
        if (!yearly || date >= today) return date;
        // Der 29. Februar fällt in normalen Jahren auf den 28.
        DateOnly In(int year) => new(year, date.Month, Math.Min(date.Day, DateTime.DaysInMonth(year, date.Month)));
        return In(today.Year) >= today ? In(today.Year) : In(today.Year + 1);
    }

    public static (string Number, string Unit) Text(int days) => days switch
    {
        0 => ("Heute", ""), 1 => ("Morgen", ""), -1 => ("Gestern", ""),
        _ => (Math.Abs(days).ToString("N0", CultureInfo.GetCultureInfo("de-DE")), days > 0 ? "Tage" : "Tage her"),
    };
}

/// <summary>Wechselt zwischen einem Design für den Tag und einem für den Abend.</summary>
public sealed class ThemeSchedule
{
    public bool Enabled { get; set; }
    public string Day { get; set; } = "sakura";
    public string Night { get; set; } = "mondnacht";
    /// <summary>Stunden seit Mitternacht.</summary>
    public double DayFrom { get; set; } = 7;
    public double NightFrom { get; set; } = 19;
    /// <summary>Zuletzt ausgeführter Wechsel. Wer danach von Hand ein anderes Design wählt, behält es bis zum nächsten.</summary>
    public string Applied { get; set; } = "";

    /// <summary>Der fällige Wechsel, oder null, solange der letzte noch gilt.</summary>
    public (string Key, string Preset)? Due(DateTime now)
    {
        if (!Enabled) return null;
        var hour = now.TimeOfDay.TotalHours;
        var day = DayFrom <= NightFrom ? hour >= DayFrom && hour < NightFrom : hour >= DayFrom || hour < NightFrom;
        // Ein Abschnitt über Mitternacht gehört zu dem Tag, an dem er begonnen hat.
        var begun = hour >= (day ? DayFrom : NightFrom) ? now.Date : now.Date.AddDays(-1);
        var key = $"{begun:yyyy-MM-dd} {(day ? "Tag" : "Abend")}";
        return key == Applied ? null : (key, day ? Day : Night);
    }
}

public enum CornerAction { None, StartMenu, TaskView, ShowDesktop, Lock, Settings, EditMode, NextWallpaper }

/// <summary>Was passiert, wenn die Maus in einer Bildschirmecke stehen bleibt.</summary>
public sealed class CornerSettings
{
    public CornerAction TopLeft { get; set; }
    public CornerAction TopRight { get; set; }
    public CornerAction BottomLeft { get; set; }
    public CornerAction BottomRight { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Any => (TopLeft, TopRight, BottomLeft, BottomRight) != default;

    /// <summary>Belegung der Ecke, in der ein Punkt liegt. Angaben in Pixeln, der rechte und untere Rand gehören nicht mehr zum Bildschirm.</summary>
    public CornerAction At(int x, int y, int left, int top, int right, int bottom)
    {
        const int reach = 3;
        bool west = x < left + reach, east = x >= right - reach, north = y < top + reach, south = y >= bottom - reach;
        return north && west ? TopLeft : north && east ? TopRight : south && west ? BottomLeft : south && east ? BottomRight : CornerAction.None;
    }
}

/// <summary>Zuletzt kopierte Texte, der neueste zuerst. Liegt nur im Arbeitsspeicher.</summary>
public sealed class ClipHistory(int limit = 20)
{
    private readonly List<string> _items = [];
    public IReadOnlyList<string> Items => _items;

    /// <returns>Falsch, wenn sich nichts geändert hat.</returns>
    public bool Add(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 200_000 || _items.Count > 0 && _items[0] == text) return false;
        _items.Remove(text);
        _items.Insert(0, text);
        if (_items.Count > limit) _items.RemoveAt(limit);
        return true;
    }

    public void Remove(string text) => _items.Remove(text);
    public void Clear() => _items.Clear();

    /// <summary>Anfang des Textes ohne Umbrüche und Einrückungen.</summary>
    public static string Preview(string text) => string.Join(' ', text[..Math.Min(400, text.Length)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
