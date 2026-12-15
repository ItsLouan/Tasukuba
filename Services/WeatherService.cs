using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Tasukuba.Services;

public sealed record WeatherDayForecast(string DayLabel, int TempMinC, int TempMaxC, string Condition);

public sealed record WeatherSnapshot(
    string CityDisplay,
    int TempC,
    int ApparentTempC,
    int WindKmh,
    string Condition,
    string IconGlyph,
    IReadOnlyList<WeatherDayForecast> Forecast,
    DateTime FetchedAt);

public static class WeatherService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    private static string _cachedCityQuery = string.Empty;
    private static (double lat, double lon, string name)? _cachedGeo;
    private static WeatherSnapshot? _cachedWeather;

    public static WeatherSnapshot? Cached => _cachedWeather;

    public static async Task<string?> DetectCityAsync()
    {
        try
        {
            var json = await Http.GetStringAsync("https://ipwho.is/").ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("success", out var ok) && ok.GetBoolean() &&
                root.TryGetProperty("city", out var cityEl))
            {
                var city = cityEl.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(city))
                    return city;
            }
        }
        catch
        {
        }
        return null;
    }

    public static async Task<WeatherSnapshot?> GetWeatherAsync(
        string city,
        int refreshMinutes,
        bool autoLocate = false,
        bool force = false)
    {
        var query = city?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query) && autoLocate)
        {
            query = await DetectCityAsync().ConfigureAwait(false) ?? string.Empty;
        }
        if (string.IsNullOrWhiteSpace(query))
            return null;

        bool sameCity = string.Equals(_cachedCityQuery, query, StringComparison.OrdinalIgnoreCase);

        if (!force && sameCity && _cachedWeather is not null &&
            (DateTime.Now - _cachedWeather.FetchedAt).TotalMinutes < Math.Clamp(refreshMinutes, 5, 180))
        {
            return _cachedWeather;
        }

        try
        {
            if (!sameCity || _cachedGeo is null)
            {
                var geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(query)}&count=1&language=ru&format=json";
                var geoJson = await Http.GetStringAsync(geoUrl).ConfigureAwait(false);
                using var geoDoc = JsonDocument.Parse(geoJson);
                if (!geoDoc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
                    return _cachedWeather;

                var first = results[0];
                double lat = first.GetProperty("latitude").GetDouble();
                double lon = first.GetProperty("longitude").GetDouble();
                string name = first.TryGetProperty("name", out var n) ? n.GetString() ?? query : query;

                _cachedCityQuery = query;
                _cachedGeo = (lat, lon, name);
            }

            var (gLat, gLon, gName) = _cachedGeo.Value;
            var wxUrl = string.Create(
                CultureInfo.InvariantCulture,
                $"https://api.open-meteo.com/v1/forecast?latitude={gLat:F4}&longitude={gLon:F4}&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=3");

            var wxJson = await Http.GetStringAsync(wxUrl).ConfigureAwait(false);
            using var wxDoc = JsonDocument.Parse(wxJson);
            var root = wxDoc.RootElement;

            var cur = root.GetProperty("current");
            int temp = (int)Math.Round(cur.GetProperty("temperature_2m").GetDouble());
            int feels = (int)Math.Round(cur.GetProperty("apparent_temperature").GetDouble());
            int wind = (int)Math.Round(cur.GetProperty("wind_speed_10m").GetDouble());
            int code = cur.GetProperty("weather_code").GetInt32();
            var (cond, glyph) = DescribeWmo(code);

            var days = new List<WeatherDayForecast>();
            if (root.TryGetProperty("daily", out var daily))
            {
                var times = daily.GetProperty("time");
                var codes = daily.GetProperty("weather_code");
                var mins = daily.GetProperty("temperature_2m_min");
                var maxs = daily.GetProperty("temperature_2m_max");
                int count = Math.Min(3, times.GetArrayLength());

                for (int i = 0; i < count; i++)
                {
                    string label = i switch
                    {
                        0 => "Сегодня",
                        1 => "Завтра",
                        _ => FormatShortDay(times[i].GetString())
                    };
                    var (dCond, _) = DescribeWmo(codes[i].GetInt32());
                    days.Add(new WeatherDayForecast(
                        label,
                        (int)Math.Round(mins[i].GetDouble()),
                        (int)Math.Round(maxs[i].GetDouble()),
                        dCond));
                }
            }

            _cachedWeather = new WeatherSnapshot(
                CityDisplay: gName,
                TempC: temp,
                ApparentTempC: feels,
                WindKmh: wind,
                Condition: cond,
                IconGlyph: glyph,
                Forecast: days,
                FetchedAt: DateTime.Now);

            return _cachedWeather;
        }
        catch
        {
            return _cachedWeather;
        }
    }

    private static string FormatShortDay(string? isoDate)
    {
        if (DateTime.TryParse(isoDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt.ToString("ddd", CultureInfo.GetCultureInfo("ru-RU"));
        return "Послезавтра";
    }

    private static (string desc, string glyph) DescribeWmo(int code) => code switch
    {
        0 => ("Ясно", "☀"),
        1 => ("Преим. ясно", "🌤"),
        2 => ("Перем. облачно", "⛅"),
        3 => ("Пасмурно", "☁"),
        45 or 48 => ("Туман", "🌫"),
        51 or 53 or 55 or 56 or 57 => ("Морось", "🌦"),
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => ("Дождь", "🌧"),
        71 or 73 or 75 or 77 or 85 or 86 => ("Снег", "❄"),
        95 or 96 or 99 => ("Гроза", "⛈"),
        _ => ("Облачно", "☁")
    };
}
