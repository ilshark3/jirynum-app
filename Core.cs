using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace WallSwitch;

public class Config
{
    public string Hotkey { get; set; } = "Ctrl+Alt+W";
    public string Folder { get; set; } = "";          // vide = pas encore de dossier
    public int Style { get; set; }
    public bool Accent { get; set; } = true;
    public bool Startup { get; set; }
    public string LiveVideo { get; set; } = "";      // fond vidéo en cours (lu par l'application elle-même), relancé au démarrage
    public string WeFolder { get; set; } = "";       // dossier de Wallpaper Engine (vide = détection automatique via Steam)
    public int Theme { get; set; }                    // thème graphique (0 = suit Windows)
    public int Blur { get; set; } = 1;                // flou de l'arrière-plan : 0 aucun, 1 léger, 2 moyen, 3 fort
    public bool FirstRunDone { get; set; }
    public bool PacksAsked { get; set; }               // la proposition de collections GitHub a déjà été faite
    public Dictionary<string, string> Keys { get; set; } = new();   // clés API par source

    public string GetKey(string source) => Keys.TryGetValue(source, out var k) ? k : "";

    static string FilePath => System.IO.Path.Combine(Core.AppDir, "config.json");
    public static Config Load()
    {
        try { return JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(Core.AppDir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

public class Item
{
    public string? Local, ThumbUrl, FullUrl;
    public string? Project, Preview, Title, Type, Video;   // Wallpaper Engine : project.json, image d'aperçu, titre, type (video / scene / web / application)
    public string Id = "";
    public int Nav;   // 0 = fond d'écran, -1 = carte « page précédente », 1 = carte « page suivante »
}

public static class Core
{
    public static readonly string AppDir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WallSwitch");
    static string ThumbDir => System.IO.Path.Combine(AppDir, "thumbs");
    static string DlDir => System.IO.Path.Combine(AppDir, "downloads");
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    static readonly string[] Ext = { ".jpg", ".jpeg", ".png", ".bmp", ".webp" };

    // Sources en ligne proposées dans la page « Sources en ligne »
    public static readonly (string Name, string Desc, string Url)[] Sources =
    {
        ("Wallhaven", "Aucune clé requise : fonctionne déjà. Une clé est optionnelle.", "https://wallhaven.cc/settings/account"),
        ("Pexels",    "Photos libres de droits. Clé API gratuite requise.", "https://www.pexels.com/api/"),
        ("Unsplash",  "Photos libres de droits. Access Key gratuite requise.", "https://unsplash.com/oauth/applications"),
    };

    static readonly HttpClient Big = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };   // gros téléchargements : pas de délai global

    static Core()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("WallSwitch/1.0");
        Big.DefaultRequestHeaders.UserAgent.ParseAdd("WallSwitch/1.0");
    }

    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(int a, int b, string c, int d);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint m, UIntPtr w, string l, uint f, uint t, out UIntPtr r);

    // ---------- Dossier local ----------
    public static List<Item> ListImages(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(p => Ext.Contains(System.IO.Path.GetExtension(p).ToLowerInvariant()))
                .OrderBy(p => p).Select(p => new Item { Local = p }).ToList()
            : new();

    /// <summary>Code : 0 ok, 1 aucun dossier configuré, 2 dossier introuvable, 3 dossier vide.</summary>
    public static (int Code, int Count) FolderState(string f)
    {
        if (string.IsNullOrWhiteSpace(f)) return (1, 0);
        if (!Directory.Exists(f)) return (2, 0);
        int n = ListImages(f).Count;
        return (n == 0 ? 3 : 0, n);
    }

    // ---------- Collections de fonds d'écran (dépôts GitHub) ----------
    public static readonly string[] Packs = { "dharmx/walls", "vyrx-dev/Wallpapers" };

    /// <summary>Télécharge l'archive du dépôt (branche par défaut) en flux, puis n'extrait QUE les images dans destRoot\nom-du-dépôt.
    /// Relançable : les fichiers déjà présents et de même taille sont conservés. Retourne le nombre d'images.</summary>
    public static async Task<int> DownloadPack(string repo, string destRoot, Action<string> report, CancellationToken ct)
    {
        var name = repo.Split('/')[1];
        var dest = System.IO.Path.Combine(destRoot, name);
        Directory.CreateDirectory(dest);
        Directory.CreateDirectory(AppDir);
        var tmp = System.IO.Path.Combine(AppDir, name + ".zip.part");
        try
        {
            using (var res = await Big.GetAsync($"https://codeload.github.com/{repo}/zip/HEAD", HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? -1;
                await using var src = await res.Content.ReadAsStreamAsync(ct);
                await using var fs = File.Create(tmp);
                var buf = new byte[81920];
                long done = 0, last = 0; int n;
                var sw = Stopwatch.StartNew();
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if (sw.ElapsedMilliseconds - last > 400)
                    {
                        last = sw.ElapsedMilliseconds;
                        report($"{name} : téléchargement {done / 1048576} Mo" + (total > 0 ? $" / {total / 1048576} Mo" : ""));
                    }
                }
            }
            report(name + " : extraction des images…");
            return await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(tmp);
                int count = 0;
                foreach (var e in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (e.Name == "" || !Ext.Contains(System.IO.Path.GetExtension(e.Name).ToLowerInvariant())) continue;
                    var file = string.Concat(e.Name.Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));   // jamais de chemin issu de l'archive
                    var target = System.IO.Path.Combine(dest, file);
                    if (File.Exists(target))
                    {
                        if (new FileInfo(target).Length == e.Length) { count++; continue; }     // déjà là
                        var parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(e.FullName.Replace('/', '\\')) ?? "");
                        target = System.IO.Path.Combine(dest, parent + "_" + file);              // même nom dans un autre dossier du dépôt
                    }
                    e.ExtractToFile(target, true);
                    count++;
                }
                return count;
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

    public static List<string> ActiveSources(Config c)
    {
        var l = new List<string> { "Local" };
        if (FindWE(c) != null) l.Add(WE);
        l.Add("Wallhaven");
        foreach (var s in new[] { "Pexels", "Unsplash" })
            if (c.GetKey(s) != "") l.Add(s);
        return l;
    }

    // ---------- Windows ----------
    public static void SetWallpaper(string path) => SystemParametersInfo(20, 0, path, 3);

    static readonly object Gate = new();

    /// <summary>Applique le fond d'écran. Un seul changement à la fois ; si le choix a été annulé entre-temps, rien n'est fait.</summary>
    public static void Apply(string path, Config cfg, CancellationToken ct)
    {
        lock (Gate)
        {
            ct.ThrowIfCancellationRequested();
            QuitWE(cfg);          // fond ne venant pas de Wallpaper Engine : on le ferme, sinon son fond animé resterait affiché par-dessus
            SetWallpaper(path);
        }
    }

    /// <summary>Couleur d'accent Windows d'après l'image. À lancer en arrière-plan ; ne doit jamais bloquer ni faire échouer le fond.</summary>
    public static void Accent(string path)
    {
        lock (Gate) { try { var (r, g, b) = Dominant(path); SetAccent(r, g, b); } catch { } }
    }

    public static void SetStartup(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (!on) { k.DeleteValue("WallSwitch", false); return; }
        var exe = Environment.ProcessPath!;
        if (System.IO.Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            exe = System.IO.Path.ChangeExtension(Environment.GetCommandLineArgs()[0], ".exe");
        k.SetValue("WallSwitch", "\"" + exe + "\"");
    }

    public static (byte r, byte g, byte b) Dominant(string path)
    {
        var bi = new BitmapImage();
        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 64;
        bi.UriSource = new Uri(path); bi.EndInit();
        var fc = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
        int w = fc.PixelWidth, h = fc.PixelHeight;
        var px = new byte[w * h * 4];
        fc.CopyPixels(px, w * 4, 0);
        var acc = new Dictionary<int, double[]>();
        for (int i = 0; i < px.Length; i += 4)
        {
            int b = px[i], g = px[i + 1], r = px[i + 2];
            int k = (r >> 5) << 6 | (g >> 5) << 3 | (b >> 5);
            if (!acc.TryGetValue(k, out var a)) acc[k] = a = new double[4];
            a[0]++; a[1] += r; a[2] += g; a[3] += b;
        }
        (byte, byte, byte) best = (0, 120, 215);
        double bs = -1;
        foreach (var a in acc.Values)
        {
            double r = a[1] / a[0], g = a[2] / a[0], b = a[3] / a[0];
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            double s = mx < 1 ? 0 : (mx - mn) / mx, v = mx / 255;
            double sc = Math.Sqrt(a[0]) * s * Math.Min(1, v * 2) * (v > .15 ? 1 : 0);
            if (sc > bs) { bs = sc; best = ((byte)r, (byte)g, (byte)b); }
        }
        return best;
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
        SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, UIntPtr.Zero, "ImmersiveColorSet", 2, 200, out _);
    }

    // ---------- Miniatures (640 px max, cache disque) + reflet pré-calculé ----------
    static BitmapImage Decode(Action<BitmapImage> src)
    {
        var b = new BitmapImage();
        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 640;
        src(b); b.EndInit(); b.Freeze();
        return b;
    }

    // Reflet : moitié basse retournée, réduite, avec fondu intégré dans l'image
    // (évite les OpacityMask, très lents sur une fenêtre transparente).
    static BitmapSource MakeRefl(BitmapSource s)
    {
        int w = s.PixelWidth, h = s.PixelHeight;
        var crop = new CroppedBitmap(s, new System.Windows.Int32Rect(0, h / 2, w, h - h / 2));
        var flip = new TransformedBitmap(crop, new ScaleTransform(.5, -.5));
        var conv = new FormatConvertedBitmap(flip, PixelFormats.Pbgra32, null, 0);
        int rw = conv.PixelWidth, rh = conv.PixelHeight, stride = rw * 4;
        var px = new byte[stride * rh];
        conv.CopyPixels(px, stride, 0);
        for (int y = 0; y < rh; y++)
        {
            double f = .5 * (1 - (double)y / rh);
            for (int i = y * stride; i < (y + 1) * stride; i++) px[i] = (byte)(px[i] * f);
        }
        var res = BitmapSource.Create(rw, rh, 96, 96, PixelFormats.Pbgra32, null, px, stride);
        res.Freeze();
        return res;
    }

    public static (BitmapSource Img, BitmapSource Refl) Thumb(Item it, CancellationToken ct)
    {
        BitmapSource img;
        var file = it.Local ?? it.Preview;
        if (file == null)
        {
            var data = Http.GetByteArrayAsync(it.ThumbUrl, ct).GetAwaiter().GetResult();
            img = Decode(b => b.StreamSource = new MemoryStream(data));
        }
        else
        {
            var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(
                file + File.GetLastWriteTimeUtc(file).Ticks)));
            var cache = System.IO.Path.Combine(ThumbDir, key + ".jpg");
            if (File.Exists(cache)) img = Decode(b => b.UriSource = new Uri(cache));
            else
            {
                img = Decode(b => b.UriSource = new Uri(file));
                Directory.CreateDirectory(ThumbDir);
                using var fs = File.Create(cache);
                var enc = new JpegBitmapEncoder { QualityLevel = 85 };
                enc.Frames.Add(BitmapFrame.Create(img));
                enc.Save(fs);
            }
        }
        return (img, MakeRefl(img));
    }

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
        EnsureWE(ct);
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

    static bool WeRunning()
    {
        bool on = false;
        foreach (var n in new[] { "wallpaper64", "wallpaper32" })
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(n)) { on = true; p.Dispose(); }
        return on;
    }

    static void OpenUri(string uri) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();

    // Lance Wallpaper Engine (via Steam) s'il ne tourne pas, et attend (20 s max) qu'il soit prêt à recevoir des commandes.
    static void EnsureWE(CancellationToken ct)
    {
        if (WeRunning()) return;
        OpenUri("steam://rungameid/431960");
        for (int i = 0; i < 40 && !WeRunning(); i++) { ct.ThrowIfCancellationRequested(); Thread.Sleep(500); }
        Thread.Sleep(2000);
    }

    /// <summary>Bouton « Boutique » : lance Wallpaper Engine s'il ne tourne pas, puis ouvre le Workshop Steam
    /// (les fonds auxquels on s'abonne s'installent tout seuls dans Wallpaper Engine).</summary>
    public static void OpenStore()
    {
        if (!WeRunning()) OpenUri("steam://rungameid/431960");
        OpenUri("steam://url/SteamWorkshopPage/431960");
    }

    // Ferme Wallpaper Engine (moteur, interface, rendu web) pour qu'il ne couvre plus le bureau.
    public static void QuitWE(Config cfg)
    {
        var exe = FindWE(cfg)?.Exe;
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
    public const int PerPage = 24;   // Pexels / Unsplash. Wallhaven fixe lui-même (24, 32 ou 64 selon le compte).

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
    public static async Task<(List<Item> Items, bool HasNext)> Online(string src, string q, int page, Config cfg, CancellationToken ct)
    {
        var key = cfg.GetKey(src);
        var e = Uri.EscapeDataString(q);
        switch (src)
        {
            case "Wallhaven":
            {
                var url = $"https://wallhaven.cc/api/v1/search?q={e}&sorting={(q == "" ? "toplist" : "relevance")}&purity=100&page={page}"
                          + (key == "" ? "" : $"&apikey={key}");
                using var d = await Json(url, ct);
                var items = d.RootElement.GetProperty("data").EnumerateArray().Select(x => new Item
                {
                    Id = "wh-" + x.GetProperty("id").GetString(),
                    FullUrl = x.GetProperty("path").GetString(),
                    ThumbUrl = x.GetProperty("thumbs").GetProperty("large").GetString()
                }).ToList();
                int last = d.RootElement.TryGetProperty("meta", out var m) && m.TryGetProperty("last_page", out var lp) ? lp.GetInt32() : page;
                return (items, page < last);
            }
            case "Pexels":
            {
                var url = (q == "" ? $"https://api.pexels.com/v1/curated?per_page={PerPage}"
                                   : $"https://api.pexels.com/v1/search?query={e}&per_page={PerPage}&orientation=landscape") + $"&page={page}";
                using var d = await Json(url, ct, key);
                var items = d.RootElement.GetProperty("photos").EnumerateArray().Select(x => new Item
                {
                    Id = "px-" + x.GetProperty("id").GetInt64(),
                    FullUrl = x.GetProperty("src").GetProperty("original").GetString(),
                    ThumbUrl = x.GetProperty("src").GetProperty("large").GetString()
                }).ToList();
                return (items, d.RootElement.TryGetProperty("next_page", out _));
            }
            case "Unsplash":
            {
                var url = (q == "" ? $"https://api.unsplash.com/photos?per_page={PerPage}&client_id={key}"
                                   : $"https://api.unsplash.com/search/photos?query={e}&per_page={PerPage}&orientation=landscape&client_id={key}") + $"&page={page}";
                using var d = await Json(url, ct);
                var arr = q == "" ? d.RootElement : d.RootElement.GetProperty("results");
                var items = arr.EnumerateArray().Select(x => new Item
                {
                    Id = "us-" + x.GetProperty("id").GetString(),
                    FullUrl = x.GetProperty("urls").GetProperty("full").GetString(),
                    ThumbUrl = x.GetProperty("urls").GetProperty("small").GetString()
                }).ToList();
                bool next = d.RootElement.TryGetProperty("total_pages", out var tp) ? page < tp.GetInt32() : items.Count == PerPage;
                return (items, next);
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
        var tmp = dest + ".part";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            using var res = await Http.GetAsync(it.FullUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            res.EnsureSuccessStatusCode();
            await using (var fs = File.Create(tmp)) await res.Content.CopyToAsync(fs, cts.Token);
            File.Move(tmp, dest, true);
        }
        catch { try { File.Delete(tmp); } catch { } throw; }
        return dest;
    }
}
