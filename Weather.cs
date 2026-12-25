using System.Globalization;
using System.Text.Json;

namespace WallSwitch;

/// <summary>Météo actuelle de la ville choisie, d'après Open-Meteo (gratuit, sans compte). Seuls le nom de la ville puis ses coordonnées partent sur Internet.</summary>
static class Weather
{
    public static double? Temp { get; private set; }
    public static int Code { get; private set; } = -1;
    public static bool Day { get; private set; } = true;
    public static event Action? Changed;
    static DateTime at;
    static (double, double) where;
    static bool busy;

    /// <summary>À appeler souvent : ne va chercher la météo que toutes les 30 minutes, ou quand la ville change.</summary>
    public static async void Tick(Config c)
    {
        if (busy || c.WeatherCity == "") return;
        var w = (c.WeatherLat, c.WeatherLon);
        if (w == where && DateTime.Now - at < TimeSpan.FromMinutes(30)) return;
        busy = true;
        if (w != where && Temp != null) { Temp = null; Code = -1; Changed?.Invoke(); }      // autre ville : pas la température de l'ancienne sous le nouveau nom
        try
        {
            var url = string.Format(CultureInfo.InvariantCulture, "https://api.open-meteo.com/v1/forecast?latitude={0:0.####}&longitude={1:0.####}&current=temperature_2m,weather_code,is_day", w.Item1, w.Item2);
            using var doc = JsonDocument.Parse(await Core.Http.GetStringAsync(url));
            var cur = doc.RootElement.GetProperty("current");
            Temp = cur.GetProperty("temperature_2m").GetDouble(); Code = cur.GetProperty("weather_code").GetInt32(); Day = cur.GetProperty("is_day").GetInt32() == 1;
            where = w; at = DateTime.Now;
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Ex("Météo", ex); at = DateTime.Now - TimeSpan.FromMinutes(25); where = w; }      // hors ligne : on réessaie dans 5 minutes
        finally { busy = false; }
    }

    /// <summary>Cherche une ville : nom lisible et coordonnées, ou null si elle n'existe pas.</summary>
    public static async Task<(string Name, double Lat, double Lon)?> Find(string name)
    {
        var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name.Trim())}&count=1&format=json&language={(L.En ? "en" : "fr")}";
        using var doc = JsonDocument.Parse(await Core.Http.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0) return null;
        var x = r[0];
        string S(string k) => x.TryGetProperty(k, out var v) ? v.GetString() ?? "" : "";
        var label = string.Join(", ", new[] { S("name"), S("admin1"), S("country") }.Where(s => s != "").Distinct());
        return (label, x.GetProperty("latitude").GetDouble(), x.GetProperty("longitude").GetDouble());
    }

    /// <summary>Famille d'icône et texte d'après le code météo de l'OMM.</summary>
    public static (string Icon, string Text) Describe(int code) => code switch
    {
        0 => ("clear", "Ciel dégagé"),
        1 => ("clear", "Peu nuageux"),
        2 => ("part", "Partiellement nuageux"),
        3 => ("cloud", "Couvert"),
        45 or 48 => ("fog", "Brouillard"),
        >= 51 and <= 57 => ("rain", "Bruine"),
        >= 61 and <= 67 => ("rain", "Pluie"),
        >= 71 and <= 77 => ("snow", "Neige"),
        >= 80 and <= 82 => ("rain", "Averses"),
        85 or 86 => ("snow", "Averses de neige"),
        >= 95 => ("storm", "Orage"),
        _ => ("cloud", ""),
    };
}
