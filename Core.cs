using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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
    public int Blur { get; set; } = 1;                // flou de l'arrière-plan : 0 aucun, 1 léger, 2 moyen, 3 fort
    public bool FirstRunDone { get; set; }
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

    static Core() { Http.DefaultRequestHeaders.UserAgent.ParseAdd("WallSwitch/1.0"); }

    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(int a, int b, string c, int d);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint m, UIntPtr w, string l, uint f, uint t, out UIntPtr r);

    // ---------- Dossier local ----------
    public static List<Item> ListImages(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder)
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

    public static List<string> ActiveSources(Config c)
    {
        var l = new List<string> { "Local", "Wallhaven" };
        foreach (var s in new[] { "Pexels", "Unsplash" })
            if (c.GetKey(s) != "") l.Add(s);
        return l;
    }

    // ---------- Windows ----------
    public static void SetWallpaper(string path) => SystemParametersInfo(20, 0, path, 3);

    static readonly object Gate = new();

    /// <summary>Applique le fond d'écran. Un seul changement à la fois ; si le choix a été annulé entre-temps, rien n'est fait.</summary>
    public static void Apply(string path, CancellationToken ct)
    {
        lock (Gate) { ct.ThrowIfCancellationRequested(); SetWallpaper(path); }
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
        if (it.Local == null)
        {
            var data = Http.GetByteArrayAsync(it.ThumbUrl, ct).GetAwaiter().GetResult();
            img = Decode(b => b.StreamSource = new MemoryStream(data));
        }
        else
        {
            var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(
                it.Local + File.GetLastWriteTimeUtc(it.Local).Ticks)));
            var cache = System.IO.Path.Combine(ThumbDir, key + ".jpg");
            if (File.Exists(cache)) img = Decode(b => b.UriSource = new Uri(cache));
            else
            {
                img = Decode(b => b.UriSource = new Uri(it.Local));
                Directory.CreateDirectory(ThumbDir);
                using var fs = File.Create(cache);
                var enc = new JpegBitmapEncoder { QualityLevel = 85 };
                enc.Frames.Add(BitmapFrame.Create(img));
                enc.Save(fs);
            }
        }
        return (img, MakeRefl(img));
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
