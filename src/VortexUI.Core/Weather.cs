using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace VortexUI.Core;

public sealed record GeoPlace(string Name, string Region, double Latitude, double Longitude);

public sealed record DayForecast(DateOnly Date, int Code, double Min, double Max);

public sealed record WeatherReport(double Temperature, double FeelsLike, double Wind, int Humidity, int Code, bool IsDay, List<DayForecast> Days);

/// <summary>Wetterdaten von open-meteo.com (ohne Konto, ohne Schlüssel). Wird nur mit einem vom Benutzer gewählten Ort abgefragt.</summary>
public static class WeatherClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("desktop-weather-widget/1.0");
        return client;
    }

    public static async Task<List<GeoPlace>> FindPlacesAsync(string query, CancellationToken ct = default)
    {
        var url = $"https://geocoding-api.open-meteo.com/v1/search?count=6&language=de&format=json&name={Uri.EscapeDataString(query)}";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url, ct).ConfigureAwait(false));
        var list = new List<GeoPlace>();
        if (!doc.RootElement.TryGetProperty("results", out var results)) return list;
        foreach (var r in results.EnumerateArray())
        {
            string Text(string name) => r.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
            var region = string.Join(", ", new[] { Text("admin1"), Text("country") }.Where(s => s.Length > 0));
            list.Add(new GeoPlace(Text("name"), region, r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble()));
        }
        return list;
    }

    public static async Task<WeatherReport> GetAsync(double latitude, double longitude, CancellationToken ct = default)
    {
        var inv = CultureInfo.InvariantCulture;
        var url = $"https://api.open-meteo.com/v1/forecast?latitude={latitude.ToString("F3", inv)}&longitude={longitude.ToString("F3", inv)}" +
                  "&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code,is_day" +
                  "&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=5&timezone=auto";
        return Parse(await Http.GetStringAsync(url, ct).ConfigureAwait(false));
    }

    public static WeatherReport Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var current = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");
        var dates = daily.GetProperty("time");
        var days = new List<DayForecast>();
        for (var i = 0; i < dates.GetArrayLength(); i++)
            days.Add(new DayForecast(
                DateOnly.Parse(dates[i].GetString()!, CultureInfo.InvariantCulture),
                (int)Number(daily.GetProperty("weather_code")[i]),
                Number(daily.GetProperty("temperature_2m_min")[i]),
                Number(daily.GetProperty("temperature_2m_max")[i])));
        return new WeatherReport(
            Number(current.GetProperty("temperature_2m")), Number(current.GetProperty("apparent_temperature")),
            Number(current.GetProperty("wind_speed_10m")), (int)Number(current.GetProperty("relative_humidity_2m")),
            (int)Number(current.GetProperty("weather_code")), Number(current.GetProperty("is_day")) > 0, days);
    }

    private static double Number(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0;

    /// <summary>WMO-Wettercodes auf Deutsch.</summary>
    public static string Describe(int code) => code switch
    {
        0 => "Klar", 1 => "Überwiegend klar", 2 => "Teils bewölkt", 3 => "Bedeckt",
        45 or 48 => "Nebel",
        51 or 53 or 55 => "Nieselregen", 56 or 57 => "Gefrierender Niesel",
        61 => "Leichter Regen", 63 => "Regen", 65 => "Starker Regen", 66 or 67 => "Gefrierender Regen",
        71 => "Leichter Schneefall", 73 => "Schneefall", 75 => "Starker Schneefall", 77 => "Schneegriesel",
        80 or 81 => "Regenschauer", 82 => "Heftige Schauer", 85 or 86 => "Schneeschauer",
        95 => "Gewitter", 96 or 99 => "Gewitter mit Hagel",
        _ => "Unbekannt",
    };
}
