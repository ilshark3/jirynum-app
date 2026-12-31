using System.Globalization;
using System.Text.Json;

namespace WallSwitch;

/// <summary>Météo actuelle de la ville choisie, d'après Open-Meteo (gratuit, sans compte). Seuls le nom de la ville puis ses coordonnées partent sur Internet.</summary>
static class Weather
{
    public static double? Temp { get; private set; }
    public static int Code { get; private set; } = -1;
    public static bool Day { get; private set; } = true;
    /// <summary>Aujourd'hui et les jours suivants.</summary>
    public static IReadOnlyList<(DateTime Day, int Code, double Max, double Min)> Days { get; private set; } = Array.Empty<(DateTime, int, double, double)>();
    public static DateTime At => at;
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
        if (w != where && Temp != null) { Temp = null; Code = -1; Days = Array.Empty<(DateTime, int, double, double)>(); Changed?.Invoke(); }      // autre ville : pas la température de l'ancienne sous le nouveau nom
        try
        {
            var url = string.Format(CultureInfo.InvariantCulture, "https://api.open-meteo.com/v1/forecast?latitude={0:0.####}&longitude={1:0.####}&current=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=7&timezone=auto", w.Item1, w.Item2);
            using var doc = JsonDocument.Parse(await Core.Http.GetStringAsync(url));
            var cur = doc.RootElement.GetProperty("current"); var next = Read(doc.RootElement);
            Temp = cur.GetProperty("temperature_2m").GetDouble(); Code = cur.GetProperty("weather_code").GetInt32(); Day = cur.GetProperty("is_day").GetInt32() == 1; Days = next;
            where = w; at = DateTime.Now;
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Ex("Météo", ex); at = DateTime.Now - TimeSpan.FromMinutes(25); where = w; }      // hors ligne : on réessaie dans 5 minutes
        finally { busy = false; }
    }

    static List<(DateTime, int, double, double)> Read(JsonElement root)
    {
        var res = new List<(DateTime, int, double, double)>();
        if (!root.TryGetProperty("daily", out var d)) return res;
        JsonElement day = d.GetProperty("time"), code = d.GetProperty("weather_code"), max = d.GetProperty("temperature_2m_max"), min = d.GetProperty("temperature_2m_min");
        for (int i = 0; i < day.GetArrayLength(); i++)
            if (code[i].ValueKind == JsonValueKind.Number && max[i].ValueKind == JsonValueKind.Number && min[i].ValueKind == JsonValueKind.Number)      // un jour sans prévision est sauté
                res.Add((DateTime.Parse(day[i].GetString()!, CultureInfo.InvariantCulture), code[i].GetInt32(), max[i].GetDouble(), min[i].GetDouble()));
        return res;
    }

    /// <summary>Demande une ville, la cherche et la retient. Renvoie ce qu'il faut dire en cas d'échec, "" si c'est fait, null si on annule.</summary>
    public static async Task<string?> Choose(System.Windows.Window owner, Config c)
    {
        if (AlbumManager.Ask(owner, c, "Ville pour la météo", c.WeatherCity) is not { } city || city.Trim() == "") return null;
        try
        {
            if (await Find(city) is not { } f) return string.Format(L.T("Ville introuvable : {0}"), city);
            (c.WeatherCity, c.WeatherPlace, c.WeatherLat, c.WeatherLon) = (city.Trim(), f.Name, f.Lat, f.Lon);
            return "";
        }
        catch (Exception ex) { Log.Ex("Météo (ville)", ex); return L.T("Météo indisponible"); }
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
