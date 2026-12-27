using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace WallSwitch;

public class Config
{
    public string Hotkey { get; set; } = "Ctrl+W";
    public string HotkeyNext { get; set; } = "Ctrl+Alt+N";     // fond suivant (sans ouvrir la galerie)
    public string HotkeyPrev { get; set; } = "Ctrl+Alt+B";     // fond précédent (historique)
    public string HotkeySettings { get; set; } = "Ctrl+Alt+S"; // ouvrir les paramètres
    public Dictionary<string, string> GalleryKeys { get; set; } = new();
    public Dictionary<string, int> Sort { get; set; } = new();          // tri de la galerie choisi pour chaque source (voir Overlay.Sorts)
    public string Language { get; set; } = "";
    public int UiScale { get; set; } = 100;           // échelle de l'interface en % (paramètres et barres de la galerie)       // "" = langue de Windows, "fr" ou "en"     // touches de la galerie changées (les autres gardent leur valeur par défaut)
    public string Folder { get; set; } = "";          // vide = pas encore de dossier
    public int Style { get; set; } = 4;                // Vitrine
    public bool Accent { get; set; } = true;
    public bool WindowsColors { get; set; } = true;
    public bool StartInBackground { get; set; }  // lancé avec Windows : seulement l'icône ; sinon les paramètres s'ouvrent      // le thème des paramètres impose à Windows le mode sombre / clair et l'accent
    public bool Startup { get; set; } = true;
    public string LiveVideo { get; set; } = "";      // fond vidéo en cours (lu par l'application elle-même), relancé au démarrage
    public string WeFolder { get; set; } = "";       // dossier de Wallpaper Engine (vide = détection automatique via Steam)
    public int Theme { get; set; }                    // thème graphique (0 = suit Windows)
    public int Blur { get; set; }                    // flou de l'arrière-plan : 0 aucun, 1 léger, 2 moyen, 3 fort (gardé pour les anciennes versions)
    public int? BlurPct { get; set; } = 10;            // flou en % (0 à 100) ; absent d'une ancienne config : déduit de Blur (voir Load)
    [System.Text.Json.Serialization.JsonIgnore] public int BlurLevel => BlurPct ?? Blur * 100 / 3;
    public bool FirstRunDone { get; set; }
    public bool PacksAsked { get; set; }               // la proposition de collections GitHub a déjà été faite
    public int Fit { get; set; }                       // ajustement de l'image : index dans Walls.FitNames (0 = remplir)

    // Rotation automatique
    public bool RotateOn { get; set; }
    public int RotateMinutes { get; set; } = 30;
    public int RotateSource { get; set; }              // 0 dossier de fonds, 1 favoris
    public bool RotateShuffle { get; set; } = true;
    public bool RotatePerMonitor { get; set; }         // une image différente sur chaque écran
    public string RotateAlbum { get; set; } = "";      // RotateSource 2 : album utilisé par la rotation
    public bool PauseFullscreen { get; set; } = true;   // pas de rotation pendant un jeu, une vidéo ou une présentation en plein écran
    public bool PauseOnBattery { get; set; }            // pas de rotation sur batterie
    public Dictionary<string, List<string>> Albums { get; set; } = new();     // albums perso : nom -> images (chemins)
    public Dictionary<string, int> FitFor { get; set; } = new();              // ajustement propre à une image (index dans Walls.FitNames) ; absente = Fit
    public int FitOf(string? file) => file != null && FitFor.TryGetValue(file, out var f) ? f : Fit;
    // Widgets du bureau (Widgets.cs)
    public bool WidgetsOn { get; set; }                // widgets affichés, icônes du bureau cachées
    public string WidgetPreset { get; set; } = "";     // préréglage en cours
    public Dictionary<string, List<WidgetDef>> WidgetPresets { get; set; } = new();
    public bool WidgetGrid { get; set; } = true;       // éditeur : aligner sur la grille
    public bool WidgetIconsHidden { get; set; }        // c'est nous qui avons caché les icônes : à rendre
    public int WidgetPalette { get; set; }             // 0 d'après le fond, 1 Catppuccin Mocha, 2 Tokyo Night, 3 Nord
    public int WidgetFill { get; set; } = 85;          // opacité du fond des widgets, en %
    public int WidgetRadius { get; set; } = 10;        // arrondi des coins, 0 à 24
    public bool WidgetCover { get; set; } = true;      // barres et lecteur aux couleurs de la pochette en cours (couleurs « d'après le fond » seulement)
    public int WidgetFont { get; set; }                // 0 chasse fixe, 1 police de l'app
    public string WeatherCity { get; set; } = "";      // ville tapée pour la météo (Weather.cs)
    public string WeatherPlace { get; set; } = "";     // nom complet trouvé
    public double WeatherLat { get; set; }
    public double WeatherLon { get; set; }
    // Jour / nuit : remplace la source de la rotation par un dossier selon l'heure (et change le fond au passage jour <-> nuit)
    public bool DayNightOn { get; set; }
    public string DayFolder { get; set; } = "";
    public string NightFolder { get; set; } = "";
    public string DayStart { get; set; } = "07:00";
    public string NightStart { get; set; } = "20:00";

    // Filtres des sources en ligne
    public int MinRes { get; set; } = 1;               // index dans Core.Resolutions (0 = aucune)
    public int Orientation { get; set; }               // 0 paysage, 1 portrait, 2 toutes

    public int CacheMB { get; set; } = 500;            // taille max du cache (miniatures + téléchargements)

    // Apparence (null = préréglage « Theme ») et fenêtre des paramètres
    public Look? Look { get; set; }
    public List<Look> MyThemes { get; set; } = new();
    public List<string> Hidden { get; set; } = new();     // images exclues de la rotation (gardées sur le disque et dans la galerie)  // thèmes perso nommés
    public int SettingsDesign { get; set; }            // ancien choix Colonne / Tuiles : lu, plus utilisé (chaque style a sa mise en page)
    public bool SameStyle { get; set; } = true;        // même style et thème pour la galerie et les paramètres
    public Look? GalleryLook { get; set; }             // thème de la galerie quand SameStyle est faux
    // Galerie : où on en était (source, couleur, page, fond sélectionné) pour y revenir à la réouverture
    public string GallerySource { get; set; } = "";
    public int GalleryColor { get; set; }
    public int GalleryPage { get; set; } = 1;
    public string GalleryAt { get; set; } = "";
    public int GalleryIndex { get; set; }
    public int ShuffleSeed { get; set; }            // ordre aléatoire retenu (0 = pas encore tiré) ; « Mélanger à nouveau » le change
    public bool SideCollapsed { get; set; }            // barre latérale rétrécie (paramètres et albums) : icônes seules
    int shape;
    public int Interface { get => shape; set { shape = value is >= 0 and <= 3 ? value : 0; if (value == 4) Ambiance = true; } }      // forme de l'application (MainWindow.Interfaces) : 0 classique, 1 onglets, 2 îlots, 3 dock ; 4 = ancienne « Ambiance »
    public bool Ambiance { get; set; }                 // fond d'écran flouté derrière l'interface, quelle que soit sa forme
    [JsonIgnore] public bool Mini => SideCollapsed && Interface is not (1 or 3);      // onglets et dock : pas de barre latérale à plier
    public bool Compact { get; set; }                  // faux par défaut : une nouvelle installation a les espaces normaux
    public bool Animations { get; set; } = true;      // fondus et transitions (paramètres et galerie)
    public bool Sounds { get; set; } = true;          // sons de l'interface (Sfx)
    public int SoundVolume { get; set; } = 100;       // volume des sons de l'interface, 0 à 100
    public int AnimSpeed { get; set; } = 1;           // vitesse des animations : 0 lente, 1 normale, 2 rapide
    public bool AnimCascade { get; set; } = true;     // blocs et cartes qui arrivent en cascade
    public bool AnimPress { get; set; } = true;       // boutons qui s'enfoncent à l'appui
    public bool AnimRecede { get; set; } = true;      // la galerie recule pour montrer le bureau quand un fond est appliqué
    public bool AnimWallFade { get; set; } = true;    // fondu enchaîné entre l'ancien et le nouveau fond d'écran
    public string InstallDir { get; set; } = "";      // dossier choisi dans l'assistant d'installation ("" = pas installé)

    // Clés API : chiffrées pour l'utilisateur Windows (DPAPI) dans config.json. « Keys » n'est lu que pour migrer les anciens fichiers.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string>? Keys { get; set; }
    public string SecretKeys { get; set; } = "";
    Dictionary<string, string> keys = new();

    public string GetKey(string source) => keys.TryGetValue(source, out var k) ? k : "";
    public void SetKey(string source, string value) { if (value == "") keys.Remove(source); else keys[source] = value; }

    static string FilePath => System.IO.Path.Combine(Core.AppDir, "config.json");
    static readonly object SaveGate = new();
    public static Config Load()
    {
        Config c;
        try { var json = File.ReadAllText(FilePath); c = JsonSerializer.Deserialize<Config>(json) ?? new(); if (!json.Contains("\"BlurPct\"")) c.BlurPct = null; }
        catch (FileNotFoundException) { c = new(); }
        catch (DirectoryNotFoundException) { c = new(); }
        catch (Exception ex)
        {
            // Fichier abîmé : on le garde de côté au lieu de l'écraser (les réglages et clés ne sont pas perdus en silence)
            Log.Ex("Lecture de config.json (copie gardée dans config.bad.json)", ex);
            try { File.Copy(FilePath, FilePath.Replace("config.json", "config.bad.json"), true); } catch { }
            c = new();
        }
        c.keys = Secret.Unprotect(c.SecretKeys);
        if (c.Keys != null) foreach (var (k, v) in c.Keys) if (v != "") c.keys[k] = v;      // ancien format en clair
        if (c.Keys != null) { c.Keys = null; try { c.Save(); } catch { } }
        c.FitFor = new(c.FitFor, StringComparer.OrdinalIgnoreCase);
        foreach (var l in c.MyThemes.Append(c.Look).Append(c.GalleryLook)) WallSwitch.Theme.Fix(l);      // anciens thèmes sans style : rattachés à un style
        return c;
    }
    /// <summary>Écriture atomique (fichier temporaire puis remplacement) : une coupure pendant l'écriture ne vide plus la configuration.</summary>
    public void Save()
    {
        lock (SaveGate)
        {
            Directory.CreateDirectory(Core.AppDir);
            SecretKeys = Secret.Protect(keys);
            Keys = SecretKeys == "" && keys.Count > 0 ? new(keys) : null;      // chiffrement indisponible : on garde les clés plutôt que de les perdre
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true);
        }
    }
}

/// <summary>Chiffrement DPAPI (lié au compte Windows) pour les clés API, sans dépendance externe.</summary>
static class Secret
{
    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32", SetLastError = true)]
    static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr p);

    static byte[]? Run(byte[] data, bool protect)
    {
        var h = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var inp = new Blob { Size = data.Length, Data = h.AddrOfPinnedObject() };
            bool ok = protect ? CryptProtectData(ref inp, "WallSwitch", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out var o)
                              : CryptUnprotectData(ref inp, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out o);   // 1 = pas d'interface
            if (!ok) return null;
            var res = new byte[o.Size];
            Marshal.Copy(o.Data, res, 0, o.Size);
            LocalFree(o.Data);
            return res;
        }
        finally { h.Free(); }
    }

    public static string Protect(Dictionary<string, string> d)
    {
        if (d.Count == 0) return "";
        var enc = Run(JsonSerializer.SerializeToUtf8Bytes(d), true);
        return enc == null ? "" : Convert.ToBase64String(enc);
    }

    public static Dictionary<string, string> Unprotect(string s)
    {
        try
        {
            if (s == "") return new();
            var raw = Run(Convert.FromBase64String(s), false);
            return raw == null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(raw) ?? new();
        }
        catch { return new(); }
    }
}

public class Item
{
    public string? Local, ThumbUrl, FullUrl;
    public string? Project, Preview, Title, Type, Video;   // Wallpaper Engine : project.json, image d'aperçu, titre, type (video / scene / web / application)
    public string Id = "";
    public int Nav;   // 0 = fond d'écran, -1 = carte « page précédente », 1 = carte « page suivante »
    public int W, H;  // dimensions annoncées par la source en ligne (0 = inconnues)
    public long Size; // poids du fichier annoncé par la source (0 = inconnu)
    public string? OrigKey;        // fond venant des favoris / de l'historique : identité d'origine (ex. « wh-xxxx » pour une image Wallhaven)
    /// <summary>Identité stable du fond (favoris, historique) : projet Wallpaper Engine, fichier local ou identifiant en ligne.</summary>
    public string Key => OrigKey ?? Project ?? Local ?? Id;
}

public static class Core
{
    public static readonly string AppDir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WallSwitch");
    static string ThumbDir => System.IO.Path.Combine(AppDir, "thumbs");
    static string DlDir => System.IO.Path.Combine(AppDir, "downloads");
    internal static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    static readonly string[] Ext = { ".jpg", ".jpeg", ".png", ".bmp", ".webp" };

    // Sources en ligne proposées dans la page « Sources en ligne »
    public static readonly (string Name, string Desc, string Url)[] Sources =
    {
        ("Wallhaven", "Aucune clé requise : fonctionne déjà. Une clé est optionnelle.", "https://wallhaven.cc/settings/account"),
        ("Pexels",    "Photos libres de droits. Clé API gratuite requise.", "https://www.pexels.com/api/"),
    };

    internal static readonly HttpClient Big = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };   // gros téléchargements : pas de délai global

    static Core()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Jirynum/1.0");
        Big.DefaultRequestHeaders.UserAgent.ParseAdd("Jirynum/1.0");
    }

    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint m, UIntPtr w, string l, uint f, uint t, out UIntPtr r);

    // ---------- Dossier local ----------
    public static bool IsImage(string p) => Ext.Contains(System.IO.Path.GetExtension(p).ToLowerInvariant());

    public static IEnumerable<string> ImageFiles(string folder) =>
        Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(IsImage);

    public static List<string> ImagePaths(string folder)
    {
        try { return Directory.Exists(folder) ? ImageFiles(folder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList() : new(); }
        catch (Exception ex) { Log.Ex("Lecture du dossier " + folder, ex); return new(); }
    }

    public static List<Item> ListImages(string folder) => ImagePaths(folder).Select(p => new Item { Local = p }).ToList();

    /// <summary>Code : 0 ok, 1 aucun dossier configuré, 2 dossier introuvable, 3 dossier vide. Un seul parcours du dossier.</summary>
    public static (int Code, int Count) FolderState(string f)
    {
        if (string.IsNullOrWhiteSpace(f)) return (1, 0);
        if (!Directory.Exists(f)) return (2, 0);
        int n;
        try { n = ImageFiles(f).Count(); } catch { n = 0; }
        return (n == 0 ? 3 : 0, n);
    }

    // ---------- Collections de fonds d'écran (dépôts GitHub) ----------
    public static readonly string[] Packs = { "dharmx/walls", "vyrx-dev/Wallpapers", "D3Ext/aesthetic-wallpapers", "linuxdotexe/nordic-wallpapers", "orangci/walls-catppuccin-mocha",
        "DenverCoder1/minimalistic-wallpaper-collection", "AngelJumbo/gruvbox-wallpapers", "rose-pine/wallpapers", "dracula/wallpaper" };
    public const int DefaultPacks = 2;
    /// <summary>Taille des images de chaque collection, mesurée le 13/12/2026 (même ordre que Packs) : les dépôts évoluent, c'est un ordre de grandeur.</summary>
    public static readonly long[] PackSizes = { 3_132_822_235, 997_952_366, 638_714_931, 688_306_364, 413_917_662, 277_635_804, 1_641_136_872, 339_658_294, 98_298_798 };
    /// <summary>Nom du dossier d'une collection : le nom du dépôt, préfixé du propriétaire s'il est déjà pris par une collection précédente (Windows ignore la casse).</summary>
    public static string PackFolder(string repo)
    {
        var name = repo.Split('/')[1];
        bool taken = Packs.TakeWhile(p => p != repo).Any(p => p.Split('/')[1].Equals(name, StringComparison.OrdinalIgnoreCase));
        return taken ? repo.Replace('/', '-') : name;
    }      // cochées d'office à la première proposition ; les autres au choix

    /// <summary>État d'un téléchargement de collection, pour la barre de progression.</summary>
    public record PackProgress(string Name, bool Extracting, long Done, long Total, bool Estimated, double BytesPerSec);

    /// <summary>Taille approximative du dépôt (API GitHub, en octets) : codeload n'annonce souvent pas la taille de l'archive.</summary>
    static async Task<long> RepoSize(string repo, CancellationToken ct)
    {
        try
        {
            using var d = await Json($"https://api.github.com/repos/{repo}", ct);
            return d.RootElement.TryGetProperty("size", out var sz) ? sz.GetInt64() * 1024 : -1;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return -1; }
    }

    /// <summary>Télécharge l'archive du dépôt (branche par défaut) en flux, puis n'extrait QUE les images dans destRoot\nom-du-dépôt.
    /// Relançable : les fichiers déjà présents et identiques sont conservés. Retourne le nombre d'images.</summary>
    public static async Task<int> DownloadPack(string repo, string destRoot, Action<PackProgress> report, CancellationToken ct)
    {
        var name = PackFolder(repo);
        var dest = System.IO.Path.Combine(destRoot, name);
        Directory.CreateDirectory(dest);
        Directory.CreateDirectory(AppDir);
        var tmp = System.IO.Path.Combine(AppDir, name + ".zip.part");
        try
        {
            report(new(name, false, 0, -1, false, 0));
            var estimate = RepoSize(repo, ct);
            using (var res = await Big.GetAsync($"https://codeload.github.com/{repo}/zip/HEAD", HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? -1;
                bool estimated = false;
                if (total <= 0) { total = await estimate; estimated = total > 0; }
                await using var src = await res.Content.ReadAsStreamAsync(ct);
                await using var fs = File.Create(tmp);
                var buf = new byte[81920];
                long done = 0, last = 0; int n;
                var sw = Stopwatch.StartNew();
                var samples = new Queue<(long T, long B)>();     // vitesse sur les ~3 dernières secondes
                samples.Enqueue((0, 0));
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    long now = sw.ElapsedMilliseconds;
                    if (now - last > 250)
                    {
                        last = now;
                        samples.Enqueue((now, done));
                        while (samples.Count > 2 && now - samples.Peek().T > 3000) samples.Dequeue();
                        var (t0, b0) = samples.Peek();
                        double speed = now > t0 ? (done - b0) * 1000.0 / (now - t0) : 0;
                        if (estimated && done > total) total = (long)(done * 1.05);      // estimation dépassée : on la repousse
                        report(new(name, false, done, total, estimated, speed));
                    }
                }
            }
            return await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(tmp);
                var entries = zip.Entries.Where(e => e.Name != "" && IsImage(e.Name)).ToList();
                int count = 0, added = 0;
                var sw = Stopwatch.StartNew();
                long last = -1000;
                foreach (var e in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (sw.ElapsedMilliseconds - last > 200) { last = sw.ElapsedMilliseconds; report(new(name, true, count, entries.Count, false, 0)); }
                    var file = string.Concat(e.Name.Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));   // jamais de chemin issu de l'archive
                    var target = System.IO.Path.Combine(dest, file);
                    if (File.Exists(target) && new FileInfo(target).Length != e.Length)
                    {
                        var parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(e.FullName.Replace('/', '\\')) ?? "");
                        target = System.IO.Path.Combine(dest, parent + "_" + file);              // même nom dans un autre dossier du dépôt
                    }
                    count++;
                    if (File.Exists(target) && new FileInfo(target).Length == e.Length) continue;     // déjà là (relance, mise à jour)
                    e.ExtractToFile(target, true);
                    added++;
                }
                report(new(name, true, count, entries.Count, false, 0));
                return added;
            }, ct);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>Dossier de base des fonds locaux : C:\Users\&lt;nom&gt;\wallpapers</summary>
    public static string DefaultFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "wallpapers");

    /// <summary>Au premier démarrage (ou si aucun dossier n'est choisi) : le dossier par défaut est sélectionné et créé.
    /// Un dossier choisi par l'utilisateur n'est jamais créé ni modifié.</summary>
    public static void EnsureFolder(Config cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.Folder)) { cfg.Folder = DefaultFolder; cfg.Save(); }
        try
        {
            if (string.Equals(cfg.Folder, DefaultFolder, StringComparison.OrdinalIgnoreCase)) Directory.CreateDirectory(cfg.Folder);
        }
        catch (Exception ex) { Log.Ex("Création du dossier de fonds d'écran", ex); }
    }

    public static void OpenFolder(string folder)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Ex("Ouverture du dossier", ex); }
    }

    public const string Fav = "Favoris", Recent = "Récents";
    /// <summary>Sources sans pagination ni appel réseau (filtrage instantané).</summary>
    public static bool IsOffline(string src) => src is "Local" or WE or Fav or Recent || src.StartsWith(AlbumPrefix);
    public const string AlbumPrefix = "Album · ";      // sources « Album · Nom » de la galerie

    public static void OpenUrl(string url) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    public static List<string> ActiveSources(Config c)
    {
        var l = new List<string> { "Local" };
        if (Library.Favorites.Count > 0) l.Add(Fav);
        if (Library.History.Count > 0) l.Add(Recent);
        foreach (var a in c.Albums.Where(a => a.Value.Count > 0).Select(a => a.Key).OrderBy(a => a)) l.Add(AlbumPrefix + a);
        if (FindWE(c) != null) l.Add(WE);
        foreach (var s in Sources) l.Add(s.Name);      // sans clé : proposée quand même, la galerie dit qu'elle n'est pas initialisée
        return l;
    }

    // ---------- Windows ----------
    static readonly object Gate = new();

    /// <summary>Applique le fond d'écran (monitor : identifiant d'écran, null = tous). Un seul changement à la fois ;
    /// si le choix a été annulé entre-temps, rien n'est fait.</summary>
    public static void Apply(string path, Config cfg, string? monitor, CancellationToken ct)
    {
        var file = Walls.Compatible(path);      // webp & co : converti en jpg si Windows ne sait pas l'afficher
        lock (Gate)
        {
            ct.ThrowIfCancellationRequested();
            QuitWE(cfg);          // fond ne venant pas de Wallpaper Engine : on le ferme, sinon son fond animé resterait affiché par-dessus
            Walls.SetWallpaper(file, monitor, cfg.FitOf(path));
        }
    }

    /// <summary>Couleur d'accent Windows d'après l'image. À lancer en arrière-plan ; ne doit jamais bloquer ni faire échouer le fond.</summary>
    public static void Accent(string path)
    {
        lock (Gate) { try { var (r, g, b) = Dominant(path); SetAccent(r, g, b); } catch { } }
    }

    /// <summary>Raccourci .lnk vers WallSwitch (Bureau, menu Démarrer), créé par l'objet COM WScript.Shell de Windows.</summary>
    public static void MakeShortcut(string lnk, string icon, string? exe = null)      // exe : l'installateur vise l'exe installé, pas lui-même
    {
        exe ??= Environment.ProcessPath!;
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic s = sh.CreateShortcut(lnk);
        s.TargetPath = exe; s.WorkingDirectory = System.IO.Path.GetDirectoryName(exe); s.Description = "Jirynum"; s.IconLocation = icon;
        s.Save();
    }

    /// <summary>Cible d'un raccourci .lnk ("" s'il est illisible).</summary>
    public static string ShortcutTarget(string lnk)
    {
        try { dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; return (string)sh.CreateShortcut(lnk).TargetPath; } catch { return ""; }
    }

    public static void SetStartup(bool on, string? installed = null)
    {
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (!on) { k.DeleteValue("WallSwitch", false); return; }
        k.SetValue("WallSwitch", "\"" + (installed ?? Exe) + "\" --demarrage");      // --demarrage : lancé par Windows (voir StartInBackground)
    }
    static string Exe => System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath!).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
        ? System.IO.Path.ChangeExtension(Environment.GetCommandLineArgs()[0], ".exe") : Environment.ProcessPath!;

    const string DesktopMenuKey = @"Software\Classes\DesktopBackground\Shell\Jirynum";
    /// <summary>Clic droit sur le bureau : « Modifier les widgets ». Réécrit à chaque lancement (exe déplacé, langue changée).</summary>
    public static void DesktopMenu()
    {
        if (Environment.GetEnvironmentVariable("WALLSWITCH_SANS_REGISTRE") == "1") return;
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(DesktopMenuKey);
            k.SetValue("MUIVerb", L.T("Modifier les widgets")); k.SetValue("Icon", MainWindow.LogoIco());
            using var c = k.CreateSubKey("command");
            c.SetValue("", "\"" + Exe + "\" --widgets");
        }
        catch (Exception ex) { Log.Ex("Menu du bureau", ex); }
    }
    /// <summary>Désinstallation : l'entrée est retirée si elle vise cet exe.</summary>
    public static void RemoveDesktopMenu(string exe)
    {
        using (var c = Registry.CurrentUser.OpenSubKey(DesktopMenuKey + @"\command"))
            if (c?.GetValue("") is not string v || !v.Contains(exe, StringComparison.OrdinalIgnoreCase)) return;
        Registry.CurrentUser.DeleteSubKeyTree(DesktopMenuKey, false);
    }

    /// <summary>Démarrage automatique qui vise un exe disparu (renommé ou déplacé) : repointé sur celui-ci.</summary>
    public static void RepairStartup(Config c)
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (c.Startup && k?.GetValue("WallSwitch") is string v && v.Split('"') is { Length: > 1 } parts && !System.IO.File.Exists(parts[1])) SetStartup(true);
    }

    // Couleurs d'une image réduite (w px), regroupées par teinte proche : [nombre, somme R, somme G, somme B]
    static Dictionary<int, double[]> Buckets(string path, int w) => Buckets(Pixels(path, w));
    static byte[] Pixels(string path, int w)      // BGRA
    {
        var bi = new BitmapImage();
        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = w;
        bi.UriSource = new Uri(path); bi.EndInit();
        var fc = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
        var px = new byte[fc.PixelWidth * fc.PixelHeight * 4];
        fc.CopyPixels(px, fc.PixelWidth * 4, 0);
        return px;
    }
    static Dictionary<int, double[]> Buckets(byte[] px)
    {
        var acc = new Dictionary<int, double[]>();
        for (int i = 0; i < px.Length; i += 4)
        {
            int k = (px[i + 2] >> 5) << 6 | (px[i + 1] >> 5) << 3 | (px[i] >> 5);
            if (!acc.TryGetValue(k, out var a)) acc[k] = a = new double[4];
            a[0]++; a[1] += px[i + 2]; a[2] += px[i + 1]; a[3] += px[i];
        }
        return acc;
    }

    // La couleur vive la plus étendue (et sa saturation), et la plus présente
    static (double[] Vivid, double S, double[] Most) Pick(Dictionary<int, double[]> acc)
    {
        double[] vivid = null!, most = null!; double bs = -1, bestS = 0;
        foreach (var a in acc.Values)
        {
            double r = a[1] / a[0], g = a[2] / a[0], b = a[3] / a[0], mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            double s = mx < 1 ? 0 : (mx - mn) / mx, v = mx / 255, sc = Math.Sqrt(a[0]) * s * Math.Min(1, v * 2) * (v > .15 ? 1 : 0);
            if (sc > bs) { bs = sc; bestS = s; vivid = a; }
            if (most == null || a[0] > most[0]) most = a;
        }
        return (vivid, bestS, most);
    }

    /// <summary>Couleur vive d'une pochette, ou null si elle est presque sans couleur.</summary>
    public static Color? Vivid(BitmapSource img)
    {
        var fc = new FormatConvertedBitmap(new TransformedBitmap(img, new ScaleTransform(48.0 / img.PixelWidth, 48.0 / img.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var px = new byte[fc.PixelWidth * fc.PixelHeight * 4]; fc.CopyPixels(px, fc.PixelWidth * 4, 0);
        var (a, s, _) = Pick(Buckets(px));
        return s < .15 ? null : Color.FromRgb((byte)(a[1] / a[0]), (byte)(a[2] / a[0]), (byte)(a[3] / a[0]));
    }
    public static (byte r, byte g, byte b) Dominant(string path) => Dominant(Buckets(path, 64));
    static (byte r, byte g, byte b) Dominant(Dictionary<int, double[]> acc)
    {
        if (acc.Count == 0) return (0, 120, 215);
        var (vivid, s, most) = Pick(acc);
        var a = s < .15 ? most : vivid;      // image presque sans couleur (noir et blanc…) : la couleur la plus présente, pas une teinte au hasard
        return ((byte)(a[1] / a[0]), (byte)(a[2] / a[0]), (byte)(a[3] / a[0]));
    }

    /// <summary>Couleurs principales d'une image : la plus vive d'abord (celle de Dominant), puis les plus présentes, assez différentes entre elles.</summary>
    public static Color[] Palette(string path, int n)
    {
        var acc = Buckets(path, 64);
        var (r0, g0, b0) = Dominant(acc);
        var res = new List<Color> { Color.FromRgb(r0, g0, b0) };
        static double D(Color x, Color y) => Math.Sqrt((x.R - y.R) * (x.R - y.R) + (x.G - y.G) * (x.G - y.G) + (x.B - y.B) * (x.B - y.B));
        foreach (var a in acc.Values.OrderByDescending(a => a[0]))
        {
            var c = Color.FromRgb((byte)(a[1] / a[0]), (byte)(a[2] / a[0]), (byte)(a[3] / a[0]));
            if (res.All(x => D(x, c) > 48)) res.Add(c);
            if (res.Count == n) break;
        }
        return res.ToArray();
    }

    static (Color, bool)? lastWin;
    /// <summary>Couleurs de Windows d'après le thème des paramètres : mode sombre ou clair, et couleur d'accent. Rien n'est écrit si elles n'ont pas changé.</summary>
    public static void WindowsColors(Config c)
    {
        if (!c.Accent) return;      // « Adapter au thème Windows » coupé : Windows n'est jamais modifié
        var t = System.Windows.Application.Current.Dispatcher.Invoke(() => Theme.From(Theme.SettingsLook(c)));
        if (lastWin == (t.Accent, t.Dark)) return;
        lastWin = (t.Accent, t.Dark);
        Task.Run(() =>
        {
            lock (Gate)
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    { k.SetValue("AppsUseLightTheme", t.Dark ? 0 : 1, RegistryValueKind.DWord); k.SetValue("SystemUsesLightTheme", t.Dark ? 0 : 1, RegistryValueKind.DWord); }
                    SetAccent(t.Accent.R, t.Accent.G, t.Accent.B);      // prévient aussi Windows (ImmersiveColorSet)
                }
                catch (Exception ex) { Log.Ex("Couleurs de Windows", ex); }
            }
        });
    }

    /// <summary>Après un changement de fond : couleurs du thème si elles pilotent Windows, sinon l'accent tiré de l'image (si activé).</summary>
    public static event Action? WallpaperChanged;      // les paramètres ouverts mettent à jour l'aperçu et les thèmes tirés du fond
    public static void SyncAccent(Config c, string? path)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        WallpaperChanged?.Invoke();
        Motion.Step("WallpaperChanged", sw);
        if (!c.Accent) return;
        if (c.WindowsColors) { WindowsColors(c); Motion.Step("couleurs de Windows", sw); }
        else if (path != null) _ = Task.Run(() => Accent(path));
    }

    // ---------- Couleur des images locales (filtre de couleur de la galerie), gardée dans colors.json ----------
    static Dictionary<string, int[]>? colorCache;      // « chemin|taille|date » -> couleur la plus vive (r, g, b) puis la plus présente
    static string ColorFile => System.IO.Path.Combine(AppDir, "colors.json");

    static int[] ImageColors(string path)
    {
        var fi = new FileInfo(path);
        var key = path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
        lock (colorCache!) if (colorCache.TryGetValue(key, out var c) && c.Length >= 9) return c;      // moins de 9 valeurs : ancien format, refait
        var px = Pixels(path, 32);
        var (vivid, _, most) = Pick(Buckets(px));      // même choix que Dominant : la couleur vive la plus étendue
        int[] P(double[] a) => new[] { (int)(a[1] / a[0]), (int)(a[2] / a[0]), (int)(a[3] / a[0]) };
        int Share(Func<double, double, double, bool> f)      // % de pixels qui vérifient f(r, g, b)
        {
            int k = 0;
            for (int i = 0; i < px.Length; i += 4) if (f(px[i + 2], px[i + 1], px[i])) k++;
            return 100 * k / Math.Max(1, px.Length / 4);
        }
        var res = P(vivid).Concat(P(most)).Append(Share((r, g, b) => Math.Max(r, Math.Max(g, b)) < 48))      // % de pixels presque noirs
            .Append(Share((r, g, b) => Math.Min(r, Math.Min(g, b)) > 205))                                     // % de pixels presque blancs
            .Append(Share((r, g, b) => { double mx = Math.Max(r, Math.Max(g, b)); return mx >= 60 && (mx - Math.Min(r, Math.Min(g, b))) / mx > .4; })).ToArray();      // % de pixels de couleur vive
        lock (colorCache) colorCache[key] = res;
        return res;
    }

    /// <summary>Images du dossier de la couleur Colors[color] (couleur vive ou la plus présente). Lent la première fois : le résultat est gardé.</summary>
    public static List<Item> FilterByColor(List<Item> items, int color, Action<int> progress, CancellationToken ct)
    {
        if (colorCache == null)
        {
            try { colorCache = File.Exists(ColorFile) ? JsonSerializer.Deserialize<Dictionary<string, int[]>>(File.ReadAllText(ColorFile)) ?? new() : new(); }
            catch { colorCache = new(); }
        }
        int done = 0, before = colorCache.Count;
        var keep = new bool[items.Count];
        Parallel.For(0, items.Count, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
        {
            try
            {
                var c = ImageColors(items[i].Local!);
                keep[i] = Colors[color].Name switch      // noir / blanc : l'image doit l'être en majorité, pas seulement son fond
                {
                    "Noir" => c[6] >= 70 && c[8] < 10, "Blanc" => c[7] >= 50 && c[8] < 10,
                    _ => ColorMatch(c[0], c[1], c[2], color) || ColorMatch(c[3], c[4], c[5], color)
                };
            }
            catch { }      // image illisible : simplement pas gardée
            int d = Interlocked.Increment(ref done);
            if (d % 25 == 0) progress(d);
        });
        if (colorCache.Count != before)
            try { lock (colorCache) File.WriteAllText(ColorFile, JsonSerializer.Serialize(colorCache)); } catch (Exception ex) { Log.Ex("Couleurs des images", ex); }
        return items.Where((_, i) => keep[i]).ToList();
    }

    /// <summary>Une couleur correspond-elle à la teinte Colors[i] ? (noir et blanc : voir FilterByColor)</summary>
    static bool ColorMatch(int r, int g, int b, int i)
    {
        double mx = Math.Max(r, Math.Max(g, b)) / 255.0, mn = Math.Min(r, Math.Min(g, b)) / 255.0, l = (mx + mn) / 2, d = mx - mn;
        double s = d < 1e-6 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        var name = Colors[i].Name;
        if (s < .25 || l < .15 || l > .9) return false;
        double h = d < 1e-6 ? 0 : mx == r / 255.0 ? 60 * (((g - b) / 255.0 / d) % 6) : mx == g / 255.0 ? 60 * ((b - r) / 255.0 / d + 2) : 60 * ((r - g) / 255.0 / d + 4);
        h = (h + 360) % 360;
        return name switch
        {
            "Rouge" => h < 15 || h >= 345, "Orange" => h >= 15 && h < 42, "Jaune" => h >= 42 && h < 70, "Vert" => h >= 70 && h < 160,
            "Turquoise" => h >= 160 && h < 195, "Bleu" => h >= 195 && h < 255, "Violet" => h >= 255 && h < 290, "Rose" => h >= 290 && h < 345, _ => true
        };
    }

    public static void SetAccent(byte r, byte g, byte b)
    {
        int abgr = unchecked((int)(0xFF000000u | (uint)b << 16 | (uint)g << 8 | r));
        int argb = unchecked((int)(0xFF000000u | (uint)r << 16 | (uint)g << 8 | b));
        static void Put(string key, string n, int v)
        {
            using var k = Registry.CurrentUser.CreateSubKey(key);
            k.SetValue(n, v, RegistryValueKind.DWord);
        }
        const string dwm = @"Software\Microsoft\Windows\DWM";
        Put(dwm, "AccentColor", abgr);
        Put(dwm, "ColorizationColor", argb);
        Put(dwm, "ColorizationAfterglow", argb);
        Put(dwm, "ColorPrevalence", 1);
        Put(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentColorMenu", abgr);
        Put(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "ColorPrevalence", 1);
        // Windows 11 ne relit pas ces valeurs : la préférence de couleur (uxtheme, non documentée) régénère la palette et l'applique tout de suite
        var pref = new ColorPref { Start = (uint)(r | g << 8 | b << 16), Accent = (uint)(r | g << 8 | b << 16) };
        try { SetUserColorPreference(ref pref, true); } catch (Exception ex) { Log.Ex("Préférence de couleur", ex); }
        SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, UIntPtr.Zero, "ImmersiveColorSet", 2, 200, out _);
    }
    [StructLayout(LayoutKind.Sequential)] struct ColorPref { public uint Start, Accent; }      // COLORREF : 0x00BBGGRR
    [DllImport("uxtheme.dll", EntryPoint = "#122")] static extern int SetUserColorPreference(ref ColorPref p, bool commit);

    // ---------- Miniatures (640 px max, cache disque) ----------
    public static BitmapImage Load(string path, int w) => Decode(b => b.UriSource = new Uri(path), w);      // image réduite à w px de large, utilisable sur tout thread
    static BitmapImage Decode(Action<BitmapImage> src, int w = 640)
    {
        var b = new BitmapImage();
        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = w;
        src(b); b.EndInit(); b.Freeze();
        return b;
    }

    public static BitmapSource Thumb(Item it, CancellationToken ct)
    {
        // gardée sur le disque : en ligne, moins de requêtes en repassant sur une page ; en local, pas de gros décodage à chaque ouverture
        var file = it.Local ?? it.Preview;
        var cache = System.IO.Path.Combine(ThumbDir, (file == null ? "u" + Hash(it.ThumbUrl!) : Hash(file + File.GetLastWriteTimeUtc(file).Ticks)) + ".jpg");
        if (File.Exists(cache))
            try { return Decode(b => b.UriSource = new Uri(cache)); }
            catch { try { File.Delete(cache); } catch { } }      // miniature abîmée (coupure pendant l'écriture) : refaite
        byte[]? data = file == null ? Http.GetByteArrayAsync(it.ThumbUrl, ct).GetAwaiter().GetResult() : null;
        var img = data != null ? Decode(b => b.StreamSource = new MemoryStream(data)) : Decode(b => b.UriSource = new Uri(file!));
        try      // écrite à côté puis renommée : jamais de fichier à moitié écrit, même si la galerie et les favoris la demandent ensemble
        {
            Directory.CreateDirectory(ThumbDir);
            var tmp = cache + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var fs = File.Create(tmp))
                if (data != null) fs.Write(data);
                else { var enc = new JpegBitmapEncoder { QualityLevel = 85 }; enc.Frames.Add(BitmapFrame.Create(img)); enc.Save(fs); }
            File.Move(tmp, cache, true);
        }
        catch { }      // cache facultatif : la miniature s'affiche quand même
        return img;
    }
    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)));

    // ---------- Wallpaper Engine ----------
    // On ne dessine rien nous-mêmes : on lit les fonds installés (Steam) et on demande à Wallpaper Engine de les ouvrir
    // en ligne de commande. Tous les types (vidéo, scène, web, application) sont donc pris en charge.
    public const string WE = "Wallpaper Engine";
    static string J(params string[] p) => System.IO.Path.Combine(p);

    /// <summary>Roots : dossiers des fonds (Workshop Steam, projets Wallpaper Engine). Exe : programme Wallpaper Engine, null s'il n'est pas installé
    /// (les fonds vidéo restent alors lisibles par l'application elle-même).</summary>
    public static (string? Exe, List<string> Roots)? FindWE(Config cfg)
    {
        try
        {
            var libs = new List<string>();      // dossiers « steamapps » des bibliothèques Steam
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam && steam != "")
            {
                steam = steam.Replace('/', '\\');
                libs.Add(J(steam, "steamapps"));
                var vdf = J(steam, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libs.Add(J(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps"));
            }
            var installs = new List<string>();
            if (!string.IsNullOrWhiteSpace(cfg.WeFolder)) installs.Add(cfg.WeFolder);
            installs.AddRange(libs.Select(l => J(l, "common", "wallpaper_engine")));
            var dir = installs.FirstOrDefault(d => File.Exists(J(d, "wallpaper64.exe")) || File.Exists(J(d, "wallpaper32.exe")));
            string? exe = dir == null ? null : File.Exists(J(dir, "wallpaper64.exe")) ? J(dir, "wallpaper64.exe") : J(dir, "wallpaper32.exe");
            var roots = new List<string>();
            if (dir != null) { roots.Add(J(dir, "projects", "myprojects")); roots.Add(J(dir, "projects", "defaultprojects")); }
            roots.AddRange(libs.Select(l => J(l, "workshop", "content", "431960")));      // 431960 = Wallpaper Engine
            roots = roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return roots.Count == 0 ? null : (exe, roots);
        }
        catch { return null; }
    }

    public static List<Item> ListWE(Config cfg, string q)
    {
        var list = new List<Item>();
        var we = FindWE(cfg);
        if (we == null) return list;
        foreach (var root in we.Value.Roots)
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var pj = J(dir, "project.json");
                if (!File.Exists(pj)) continue;
                try
                {
                    using var d = JsonDocument.Parse(File.ReadAllText(pj));
                    var r = d.RootElement;
                    var title = r.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                    var type = r.TryGetProperty("type", out var ty) ? (ty.GetString() ?? "").ToLowerInvariant() : "";
                    var prev = r.TryGetProperty("preview", out var p) ? J(dir, p.GetString() ?? "") : null;
                    if (prev == null || !File.Exists(prev)) prev = Directory.EnumerateFiles(dir, "preview.*").FirstOrDefault();
                    if (title == "") title = System.IO.Path.GetFileName(dir);
                    if (q != "" && !(title + " " + type).Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                    var file = r.TryGetProperty("file", out var f) ? f.GetString() : null;
                    var video = type == "video" && file != null && File.Exists(J(dir, file)) ? J(dir, file) : null;   // lisible sans Wallpaper Engine
                    list.Add(new Item { Id = "we-" + System.IO.Path.GetFileName(dir), Project = pj, Preview = prev, Title = title, Type = type, Video = video });
                }
                catch { }       // project.json illisible : on l'ignore
            }
        Log.Write("Wallpaper Engine : " + list.Count + " fond(s), programme " + (we.Value.Exe ?? "absent"));
        return list.OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase).Take(1000).ToList();   // plafond : évite des milliers de cartes en mémoire
    }

    // Scènes, pages web et applications : seul Wallpaper Engine sait les afficher, on lui demande donc de les ouvrir.
    public static void ApplyWE(Config cfg, string project, CancellationToken ct)
    {
        var exe = FindWE(cfg)?.Exe ?? throw new Exception("Ce type de fond (scène, web, application) nécessite Wallpaper Engine, introuvable ici");
        EnsureWE(exe, ct);
        lock (Gate)
        {
            ct.ThrowIfCancellationRequested();
            RunWE(exe, $"-control openWallpaper -file \"{project}\"");
        }
    }

    static void RunWE(string exe, string args)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args)
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe)! });
        if (p == null) { Log.Write("Wallpaper Engine : lancement impossible (" + exe + ")"); return; }
        p.WaitForExit(2000);
        Log.Write("Wallpaper Engine " + args + " -> " + (p.HasExited ? "code " + p.ExitCode : "toujours en cours"));
    }

    // Si Wallpaper Engine tourne, on arrête son fond (il couvrirait sinon notre image ou notre fenêtre vidéo).
    public static void StopWE(Config cfg)
    {
        var exe = WeRunning() ? FindWE(cfg)?.Exe : null;
        if (exe == null) return;
        RunWE(exe, "-control stop");
        Thread.Sleep(400);      // laisse à Wallpaper Engine le temps de rendre la main au bureau
    }

    public static bool WeRunning()
    {
        bool on = false;
        foreach (var n in new[] { "wallpaper64", "wallpaper32" })
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(n)) { on = true; p.Dispose(); }
        return on;
    }


    // Lance Wallpaper Engine s'il ne tourne pas, et attend (20 s max) qu'il soit prêt à recevoir des commandes.
    // Le programme est lancé directement : « steam://rungameid » ouvre la fenêtre de choix de lancement de Steam.
    static void EnsureWE(string exe, CancellationToken ct)
    {
        if (WeRunning()) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(exe)! })?.Dispose();
        for (int i = 0; i < 40 && !WeRunning(); i++) { ct.ThrowIfCancellationRequested(); Thread.Sleep(500); }
        Thread.Sleep(2000);
    }

    /// <summary>Bouton « Boutique » : lance Wallpaper Engine s'il ne tourne pas, puis ouvre le Workshop Steam
    /// (les fonds auxquels on s'abonne s'installent tout seuls dans Wallpaper Engine).</summary>
    public static void OpenStore()
    {
        if (!WeRunning()) OpenUrl("steam://rungameid/431960");
        OpenUrl("steam://url/SteamWorkshopPage/431960");
    }

    // Ferme Wallpaper Engine (moteur, interface, rendu web) pour qu'il ne couvre plus le bureau.
    public static void QuitWE(Config cfg)
    {
        var exe = FindWE(cfg)?.Exe;
        // Fermeture propre : tué de force, Wallpaper Engine croit avoir planté et affiche « Démarrage en sécurité » au lancement suivant
        if (exe != null && WeRunning()) { RunWE(exe, "-control closeWallpaper"); Thread.Sleep(400); return; }
        var dir = exe == null ? null : System.IO.Path.GetDirectoryName(exe);
        bool any = false;
        foreach (var n in new[] { "wallpaper64", "wallpaper32", "webwallpaper32", "webwallpaper64", "ui32", "ui64", "launcher" })
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(n))
            {
                try
                {
                    // « launcher » est un nom trop générique : on vérifie qu'il vient bien du dossier de Wallpaper Engine
                    if (n == "launcher" && (dir == null || !(p.MainModule?.FileName ?? "").StartsWith(dir, StringComparison.OrdinalIgnoreCase))) continue;
                    p.Kill(true); p.WaitForExit(1500); any = true;
                }
                catch { }
                finally { p.Dispose(); }
            }
        if (any) Thread.Sleep(300);
    }

    // ---------- Sources en ligne ----------
    public const int PerPage = 24;   // Pexels. Wallhaven fixe lui-même (24, 32 ou 64 selon le compte).

    static async Task<JsonDocument> Json(string url, CancellationToken ct, string? auth = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (auth != null) req.Headers.TryAddWithoutValidation("Authorization", auth);
        using var res = await Http.SendAsync(req, ct);
        int code = (int)res.StatusCode;
        if (!res.IsSuccessStatusCode)
            throw new Exception(code switch
            {
                401 or 403 => "clé API invalide ou refusée",
                429 => "trop de requêtes, réessaie dans un moment",
                _ => $"erreur {code} ({res.ReasonPhrase})"
            });
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Une page de résultats + indique s'il existe une page suivante (selon les infos de chaque API).</summary>
    // Filtres : résolution minimale et orientation (réglages), couleur (bouton de la galerie)
    public static readonly (string Name, int W, int H)[] Resolutions = { ("Aucune", 0, 0), ("1920 × 1080", 1920, 1080), ("2560 × 1440", 2560, 1440), ("3840 × 2160 (4K)", 3840, 2160) };
    public static readonly string[] Orientations = { "Paysage", "Portrait", "Toutes" };
    //                                    nom affiché,  Wallhaven (palette imposée), Pexels
    public static readonly (string Name, string Wh, string Px)[] Colors =
    {
        ("Toutes", "", ""),
        ("Rouge", "cc0000", "red"), ("Orange", "ff9900", "orange"), ("Jaune", "ffff00", "yellow"),
        ("Vert", "669900", "green"), ("Turquoise", "66cccc", "turquoise"), ("Bleu", "0066cc", "blue"),
        ("Violet", "663399", "violet"), ("Rose", "ea4c88", "pink"), ("Noir", "000000", "black"),
        ("Blanc", "ffffff", "white"),
    };

    public static async Task<(List<Item> Items, bool HasNext)> Online(string src, string q, int page, int color, Config cfg, CancellationToken ct)
    {
        var key = cfg.GetKey(src);
        var e = Uri.EscapeDataString(q);
        var (_, minW, minH) = Resolutions[Math.Clamp(cfg.MinRes, 0, Resolutions.Length - 1)];
        int orient = Math.Clamp(cfg.Orientation, 0, 2);
        if (orient == 1) (minW, minH) = (minH, minW);              // portrait : la plus grande dimension en hauteur
        var col = Colors[Math.Clamp(color, 0, Colors.Length - 1)];
        bool Fits(Item i) => i.W == 0 || (i.W >= minW && i.H >= minH && (orient == 2 || (orient == 0) == (i.W >= i.H)));
        bool filtered = color > 0 || minW > 0;
        switch (src)
        {
            case "Wallhaven":
            {
                var url = $"https://wallhaven.cc/api/v1/search?q={e}&sorting={(cfg.Sort.GetValueOrDefault("Wallhaven") switch { 1 => "date_added", 2 => "views", 3 => "favorites", 4 => "hot", _ => q == "" ? "toplist" : "relevance" })}&purity=100&page={page}"
                          + (orient == 2 ? "" : orient == 0 ? "&ratios=landscape" : "&ratios=portrait")
                          + (minW > 0 ? $"&atleast={minW}x{minH}" : "")
                          + (col.Wh != "" ? "&colors=" + col.Wh + "&topRange=1y" : "")      // le top du mois par défaut n'a qu'une page par couleur
                          + (key == "" ? "" : $"&apikey={Uri.EscapeDataString(key)}");
                using var d = await Json(url, ct);
                var items = d.RootElement.GetProperty("data").EnumerateArray().Select(x => new Item
                {
                    Id = "wh-" + x.GetProperty("id").GetString(),
                    Title = "Wallhaven" + (x.TryGetProperty("category", out var cat) ? cat.GetString() switch { "anime" => " · Anime", "people" => L.T(" · Personnes"), "general" => L.T(" · Général"), _ => "" } : ""),
                    FullUrl = x.GetProperty("path").GetString(),
                    ThumbUrl = x.GetProperty("thumbs").GetProperty("large").GetString(),
                    W = x.TryGetProperty("dimension_x", out var dx) ? dx.GetInt32() : 0,
                    H = x.TryGetProperty("dimension_y", out var dy) ? dy.GetInt32() : 0,
                    Size = x.TryGetProperty("file_size", out var fs) ? fs.GetInt64() : 0,
                }).ToList();
                int last = d.RootElement.TryGetProperty("meta", out var m) && m.TryGetProperty("last_page", out var lp) ? lp.GetInt32() : page;
                return (items, page < last);
            }
            case "Pexels":
            {
                // « curated » n'accepte aucun filtre : avec un filtre et sans mot-clé, on cherche « wallpaper »
                var query = q != "" ? e : filtered || orient != 2 ? "wallpaper" : "";
                var url = (query == "" ? $"https://api.pexels.com/v1/curated?per_page={PerPage}"
                                       : $"https://api.pexels.com/v1/search?query={query}&per_page={PerPage}"
                                         + (orient == 2 ? "" : orient == 0 ? "&orientation=landscape" : "&orientation=portrait")
                                         + (col.Px != "" ? "&color=" + col.Px : "")) + $"&page={page}";
                using var d = await Json(url, ct, key);
                var items = d.RootElement.GetProperty("photos").EnumerateArray().Select(x => new Item
                {
                    Id = "px-" + x.GetProperty("id").GetInt64(),
                    Title = x.TryGetProperty("photographer", out var ph) ? "Pexels · photo de " + ph.GetString() : "Pexels",
                    FullUrl = x.GetProperty("src").GetProperty("original").GetString(),
                    ThumbUrl = x.GetProperty("src").GetProperty("large").GetString(),
                    W = x.TryGetProperty("width", out var w) ? w.GetInt32() : 0,
                    H = x.TryGetProperty("height", out var h) ? h.GetInt32() : 0,
                }).Where(Fits).ToList();
                return (items, d.RootElement.TryGetProperty("next_page", out _));
            }
            default: return (new List<Item>(), false);
        }
    }

    /// <summary>Téléchargement en flux vers un fichier .part (pas de gros tampon en RAM), annulable, avec délai max.</summary>
    public static async Task<string> Download(Item it, CancellationToken ct)
    {
        var ext = System.IO.Path.GetExtension(new Uri(it.FullUrl!).AbsolutePath).ToLowerInvariant();
        if (!Ext.Contains(ext)) ext = ".jpg";
        var dest = System.IO.Path.Combine(DlDir, it.Id + ext);
        if (File.Exists(dest)) return dest;
        Directory.CreateDirectory(DlDir);
        var tmp = dest + "." + Guid.NewGuid().ToString("N")[..8] + ".part";      // aperçu net et application peuvent télécharger la même image en même temps
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            using var res = await Http.GetAsync(it.FullUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            res.EnsureSuccessStatusCode();
            await using (var fs = File.Create(tmp)) await res.Content.CopyToAsync(fs, cts.Token);
            File.Move(tmp, dest);
        }
        catch { try { File.Delete(tmp); } catch { } if (!File.Exists(dest)) throw; }     // l'autre téléchargement a fini avant : son fichier sert
        return dest;
    }
}
