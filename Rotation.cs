using System.IO;
using System.Windows.Threading;

namespace WallSwitch;

/// <summary>
/// Rotation automatique (toutes les X minutes, depuis le dossier ou les favoris), jour / nuit, et actions « fond suivant / précédent »
/// utilisables sans ouvrir la galerie (raccourcis, menu de l'icône). Tout se passe sur le thread de l'interface.
/// </summary>
sealed class Rotation
{
    readonly Config cfg;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(20) };
    DateTime last = DateTime.Now;
    bool? lastDay;
    bool busy;
    CancellationTokenSource? cts;
    readonly Random rnd = new();
    readonly Queue<string> bag = new();       // mode aléatoire : chaque image passe une fois avant de revenir

    public bool Paused { get; set; }
    public event Action<string>? Notify;       // message à afficher (bulle de l'icône)
    public event Action<string?>? Applied;     // image appliquée (pour la couleur d'accent)

    public Rotation(Config c)
    {
        cfg = c;
        timer.Tick += async (_, _) => await Tick();
        timer.Start();
    }

    public void Restart() { last = DateTime.Now; bag.Clear(); lastDay = null; }

    static TimeSpan ParseTime(string s, TimeSpan def) => TimeSpan.TryParse(s, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : def;

    public bool IsDay(DateTime now)
    {
        var d = ParseTime(cfg.DayStart, TimeSpan.FromHours(7));
        var n = ParseTime(cfg.NightStart, TimeSpan.FromHours(20));
        var t = now.TimeOfDay;
        return d <= n ? t >= d && t < n : t >= d || t < n;      // gère aussi une « journée » qui passe minuit
    }

    /// <summary>Le jeu de fonds dont la rotation tire ses images. Les favoris sont lus sur le thread de l'interface, le dossier en arrière-plan.</summary>
    async Task<List<Entry>> Pool(CancellationToken ct)
    {
        string folder = cfg.Folder;
        if (cfg.DayNightOn)
        {
            folder = IsDay(DateTime.Now) ? cfg.DayFolder : cfg.NightFolder;
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) folder = cfg.Folder;
        }
        else if (cfg.RotateSource == 1)
        {
            var favs = Library.Favorites.Select(Clone).ToList();
            return await Task.Run(() => favs.Where(e => e.Exists && !cfg.Hidden.Contains(e.Image ?? "", StringComparer.OrdinalIgnoreCase)).ToList(), ct);
        }
        var hidden = new HashSet<string>(cfg.Hidden, StringComparer.OrdinalIgnoreCase);      // « exclure de la rotation » (Ctrl+H dans la galerie)
        return await Task.Run(() => Core.ImagePaths(folder).Where(p => !hidden.Contains(p)).Select(p => new Entry { Key = p, Image = p }).ToList(), ct);
    }

    static Entry Clone(Entry e) => new() { Key = e.Key, Image = e.Image, Project = e.Project, Preview = e.Preview, Title = e.Title, Type = e.Type, Video = e.Video };

    async Task Tick()
    {
        if (Paused || busy) return;
        var now = DateTime.Now;
        bool phaseChange = false;
        if (cfg.DayNightOn)
        {
            bool day = IsDay(now);
            phaseChange = lastDay != null && lastDay != day;
            lastDay = day;
        }
        else lastDay = null;
        var since = Library.Current?.When is DateTime w && w > last && w <= now ? w : last;     // un fond choisi dans la galerie relance le compte à rebours
        bool due = cfg.RotateOn && now - since >= TimeSpan.FromMinutes(Math.Max(1, cfg.RotateMinutes));
        if (due || phaseChange) await Next(quiet: true);
    }

    /// <summary>Choisit l'image suivante (au hasard sans répétition, ou dans l'ordre après le fond actuel).</summary>
    Entry? Pick(List<Entry> pool, HashSet<string> exclude)
    {
        var cand = pool.Where(e => !exclude.Contains(e.Key)).ToList();
        if (cand.Count == 0) cand = pool;
        if (cand.Count == 0) return null;
        if (cfg.RotateShuffle)
        {
            var keys = new HashSet<string>(cand.Select(c => c.Key));
            while (bag.Count > 0 && !keys.Contains(bag.Peek())) bag.Dequeue();
            if (bag.Count == 0)
            {
                var cur = Library.Current?.Key;
                foreach (var k in cand.Select(c => c.Key).Where(k => k != cur).OrderBy(_ => rnd.Next())) bag.Enqueue(k);
                if (bag.Count == 0) bag.Enqueue(cand[0].Key);
            }
            var key = bag.Dequeue();
            return cand.First(c => c.Key == key);
        }
        var curKey = Library.Current?.Key;
        int i = pool.FindIndex(e => e.Key == curKey);
        for (int j = 1; j <= pool.Count; j++)
        {
            var e = pool[(i + j + pool.Count) % pool.Count];
            if (!exclude.Contains(e.Key)) return e;
        }
        return pool[(i + 1 + pool.Count) % pool.Count];
    }

    /// <summary>Fond suivant (raccourci, menu, minuterie). Avec « un fond par écran », chaque écran reçoit une image différente.</summary>
    public async Task Next(bool quiet = false)
    {
        if (busy) return;
        busy = true;
        cts?.Cancel();
        var ct = (cts = new CancellationTokenSource()).Token;
        try
        {
            var pool = await Pool(ct);
            if (pool.Count == 0)
            {
                if (!quiet) Notify?.Invoke(cfg.RotateSource == 1 && !cfg.DayNightOn ? "Aucun favori pour l'instant (Ctrl+D dans la galerie)." : "Aucune image dans le dossier de fonds d'écran.");
                return;
            }
            var monitors = cfg.RotatePerMonitor ? Walls.Monitors() : new();
            string? accent = null;
            if (monitors.Count > 1)
            {
                var used = new HashSet<string>();
                foreach (var (id, _) in monitors)
                {
                    var e = Pick(pool.Where(p => p.Image != null).ToList(), used);
                    if (e == null) break;
                    used.Add(e.Key);
                    e.Monitor = id; e.When = DateTime.Now;
                    accent ??= await Walls.ApplyAsync(e, cfg, ct);
                }
            }
            else
            {
                var e = Pick(pool, new HashSet<string>());
                if (e == null) return;
                e.When = DateTime.Now;
                accent = await Walls.ApplyAsync(e, cfg, ct);
            }
            Applied?.Invoke(accent);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Ex("Rotation", ex);
            if (!quiet) Notify?.Invoke("Impossible de changer de fond : " + ex.Message);
        }
        finally { busy = false; last = DateTime.Now; }
    }

    /// <summary>Fond précédent : remonte l'historique sans le réécrire.</summary>
    public async Task Previous()
    {
        if (busy) return;
        var e = Library.Back();
        if (e == null) { Notify?.Invoke("Pas de fond précédent dans l'historique."); return; }
        busy = true;
        cts?.Cancel();
        var ct = (cts = new CancellationTokenSource()).Token;
        try { Applied?.Invoke(await Walls.ApplyAsync(e, cfg, ct, remember: false)); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Ex("Fond précédent", ex); Notify?.Invoke("Impossible de revenir au fond précédent : " + ex.Message); }
        finally { busy = false; last = DateTime.Now; }
    }
}
