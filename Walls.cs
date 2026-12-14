using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace WallSwitch;

/// <summary>Un fond d'écran mémorisé (historique, favoris) : de quoi le réappliquer sans repasser par sa source.</summary>
public class Entry
{
    public string Key { get; set; } = "";       // identité d'origine (Item.Key) : sert à reconnaître un favori dans les listes
    public string? Image { get; set; }          // fichier image (local, téléchargé ou copié dans les favoris)
    public string? Project { get; set; }        // Wallpaper Engine : project.json
    public string? Preview { get; set; }
    public string? Title { get; set; }
    public string? Type { get; set; }
    public string? Video { get; set; }
    public string? Monitor { get; set; }        // écran ciblé (null = tous)
    public DateTime When { get; set; }

    public static Entry From(Item it, string? image) => new()
    {
        Key = it.Key, Image = it.Project == null ? image : null, Project = it.Project, Preview = it.Preview,
        Title = it.Title, Type = it.Type, Video = it.Video, When = DateTime.Now
    };

    public Item ToItem() => new() { Id = Key, OrigKey = Key, Local = Project == null ? Image : null, Project = Project, Preview = Preview, Title = Title, Type = Type, Video = Video };

    /// <summary>Le fichier existe encore (fond supprimé, désabonné du Workshop, cache vidé…).</summary>
    public bool Exists => Project != null ? File.Exists(Project) : Image != null && File.Exists(Image);

    public string Name => Title ?? (Image != null ? Path.GetFileNameWithoutExtension(Image) : Key);
}

/// <summary>Historique et favoris, enregistrés dans %APPDATA%\WallSwitch (history.json, favorites.json). À utiliser depuis le thread de l'interface.</summary>
static class Library
{
    static string HistFile => Path.Combine(Core.AppDir, "history.json");
    static string FavFile => Path.Combine(Core.AppDir, "favorites.json");
    public const int MaxHistory = 200;

    public static readonly List<Entry> History = Load(HistFile);
    public static readonly List<Entry> Favorites = Load(FavFile);
    static readonly HashSet<string> favKeys = new(Favorites.Select(f => f.Key), StringComparer.OrdinalIgnoreCase);

    /// <summary>Position dans l'historique pour « fond précédent » (-1 = au bout, sur le dernier fond appliqué).</summary>
    static int cursor = -1;
    static Entry? shown;      // fond réellement affiché (peut être ancien après « fond précédent »)

    static List<Entry> Load(string f)
    {
        try { return File.Exists(f) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(f)) ?? new() : new(); }
        catch (Exception ex) { Log.Ex("Lecture de " + Path.GetFileName(f), ex); return new(); }
    }

    static void Save(string f, List<Entry> l)
    {
        try
        {
            Directory.CreateDirectory(Core.AppDir);
            File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(l));
            File.Move(f + ".tmp", f, true);
        }
        catch (Exception ex) { Log.Ex("Écriture de " + Path.GetFileName(f), ex); }
    }

    public static event Action? Changed;

    public static void AddHistory(Entry e)
    {
        History.RemoveAll(h => h.Key == e.Key && h.Monitor == e.Monitor);
        History.Add(e);
        if (History.Count > MaxHistory) History.RemoveRange(0, History.Count - MaxHistory);
        cursor = -1; shown = e;
        Save(HistFile, History);
        Changed?.Invoke();
    }

    /// <summary>Fond actuellement affiché.</summary>
    public static Entry? Current => shown ?? (History.Count > 0 ? History[^1] : null);

    /// <summary>Recule dans l'historique (sans le réécrire), en sautant les fonds qui n'existent plus.</summary>
    public static Entry? Back()
    {
        int i = (cursor < 0 ? History.Count - 1 : cursor) - 1;
        for (; i >= 0; i--) if (History[i].Exists) { cursor = i; shown = History[i]; return History[i]; }
        return null;
    }

    public static bool IsFavorite(string key) => favKeys.Contains(key);

    public static void AddFavorite(Entry e)
    {
        if (!favKeys.Add(e.Key)) return;
        Favorites.Add(e);
        Save(FavFile, Favorites);
        Changed?.Invoke();
    }

    public static void RemoveFavorite(string key)
    {
        if (!favKeys.Remove(key)) return;
        Favorites.RemoveAll(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
        Save(FavFile, Favorites);
        Changed?.Invoke();
    }

    /// <summary>Ajoute le fond aux favoris ou l'en retire ; renvoie le nouvel état. Une image en ligne est d'abord téléchargée
    /// puis copiée dans <dossier>\Favoris, pour la garder même si le cache est vidé.</summary>
    public static async Task<bool> ToggleFavorite(Item it, Config cfg)
    {
        if (IsFavorite(it.Key)) { RemoveFavorite(it.Key); return false; }
        string? image = it.Local;
        bool inCache = image != null && image.StartsWith(Core.AppDir, StringComparison.OrdinalIgnoreCase);     // image en ligne déjà téléchargée (source Récents)
        if (it.Project == null && (image == null || inCache))
        {
            var dl = image ?? await Core.Download(it, CancellationToken.None);
            var dir = Path.Combine(cfg.Folder, "Favoris");
            Directory.CreateDirectory(dir);
            image = Path.Combine(dir, Path.GetFileName(dl));
            if (!File.Exists(image)) File.Copy(dl, image);
        }
        AddFavorite(Entry.From(it, image));
        return true;
    }

    /// <summary>Un fichier a été supprimé ou déplacé : on l'oublie partout.</summary>
    public static void Forget(string path)
    {
        bool h = History.RemoveAll(x => string.Equals(x.Image, path, StringComparison.OrdinalIgnoreCase)) > 0;
        var fk = Favorites.Where(x => string.Equals(x.Image, path, StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).ToList();
        foreach (var k in fk) favKeys.Remove(k);
        bool f = Favorites.RemoveAll(x => string.Equals(x.Image, path, StringComparison.OrdinalIgnoreCase)) > 0;
        if (shown != null && string.Equals(shown.Image, path, StringComparison.OrdinalIgnoreCase)) shown = null;
        if (h) { cursor = -1; Save(HistFile, History); }
        if (f) Save(FavFile, Favorites);
        if (h || f) Changed?.Invoke();
    }

    /// <summary>Fichiers à ne jamais effacer en vidant le cache.</summary>
    public static HashSet<string> Protected()
    {
        var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Favorites) if (e.Image != null) s.Add(e.Image);
        foreach (var e in History.TakeLast(10)) if (e.Image != null) s.Add(e.Image);
        return s;
    }
}

static class Walls
{
    // ---------- Écrans et ajustement (interface IDesktopWallpaper de Windows 8+) ----------
    // Ordre = valeurs de DESKTOP_WALLPAPER_POSITION réordonnées pour l'affichage
    public static readonly (string Name, int Pos)[] Fits =
        { ("Remplir", 4), ("Ajuster", 3), ("Étirer", 2), ("Centrer", 0), ("Mosaïque", 1), ("Étendre sur tous les écrans", 5) };
    public static string[] FitNames => Fits.Select(f => f.Name).ToArray();

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(int position);
        int GetPosition();
        void SetSlideshow(IntPtr items);
        IntPtr GetSlideshow();
        void SetSlideshowOptions(int options, uint slideshowTick);
        void GetSlideshowOptions(out int options, out uint slideshowTick);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, int direction);
        int GetStatus();
        void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaperClass { }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SystemParametersInfo(int a, int b, string c, int d);

    /// <summary>L'objet COM du bureau est utilisé sur un thread STA (créé au besoin) : depuis un thread de tâche (MTA),
    /// Windows devrait sinon passer par un mandataire, pas toujours disponible.</summary>
    static T WithDw<T>(Func<IDesktopWallpaper, T> f)
    {
        T Run()
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            try { return f(dw); }
            finally { Marshal.ReleaseComObject(dw); }
        }
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return Run();
        T res = default!; Exception? err = null;
        var t = new Thread(() => { try { res = Run(); } catch (Exception ex) { err = ex; } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (err != null) throw err;
        return res;
    }

    /// <summary>Écrans actifs : (identifiant, rectangle). Vide si l'interface n'est pas disponible.</summary>
    public static List<(string Id, RECT Rect)> Monitors()
    {
        try
        {
            return WithDw(dw =>
            {
                var l = new List<(string, RECT)>();
                uint n = dw.GetMonitorDevicePathCount();
                for (uint i = 0; i < n; i++)
                {
                    try
                    {
                        var id = dw.GetMonitorDevicePathAt(i);
                        var r = dw.GetMonitorRECT(id);          // échoue pour un écran débranché
                        if (r.Right > r.Left) l.Add((id, r));
                    }
                    catch { }
                }
                return l.OrderBy(m => m.Item2.Left).ThenBy(m => m.Item2.Top).ToList();
            });
        }
        catch (Exception ex) { Log.Ex("Liste des écrans", ex); return new(); }
    }

    /// <summary>Change le fond (monitor null = tous les écrans) avec l'ajustement choisi. Lève une exception claire en cas d'échec
    /// (avant, un échec de Windows passait inaperçu : rien ne changeait et aucun message ne s'affichait).</summary>
    /// <summary>Fond affiché en ce moment (même image sur tous les écrans), ou null.</summary>
    public static string? Current()
    {
        try { return WithDw(dw => dw.GetWallpaper(null)) is { Length: > 0 } p ? p : null; }
        catch { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string; }
    }

    /// <summary>Change l'ajustement du fond actuel, tout de suite (Paramètres › Fonds d'écran › Ajustement).</summary>
    public static void SetFit(int fit)
    {
        int pos = Fits[Math.Clamp(fit, 0, Fits.Length - 1)].Pos;
        WithDw(dw => { dw.SetPosition(pos); return 0; });
    }

    public static void SetWallpaper(string file, string? monitor, int fit)
    {
        int pos = Fits[Math.Clamp(fit, 0, Fits.Length - 1)].Pos;
        try
        {
            WithDw(dw => { dw.SetPosition(pos); dw.SetWallpaper(monitor, file); return 0; });
            return;
        }
        catch (Exception ex) { Log.Ex("IDesktopWallpaper (repli sur SystemParametersInfo)", ex); }
        if (!SystemParametersInfo(20, 0, file, 3))     // SPI_SETDESKWALLPAPER, tous les écrans
            throw new Exception("Windows a refusé ce fond d'écran (code " + Marshal.GetLastWin32Error() + ").");
    }

    // ---------- Écran de verrouillage : API WinRT (LockScreen) appelée directement par ses interfaces COM, sans paquet ----------
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
    [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr h, out uint len);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PtrOut(IntPtr self, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PtrInOut(IntPtr self, IntPtr arg, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int IntOut(IntPtr self, out int result);
    const string LockCls = "Windows.System.UserProfile.LockScreen", LockIid = "3EE9D3AD-B607-40AE-B426-7631D9821269";      // ILockScreenStatics

    /// <summary>Méthode n° i de l'interface COM p (0-2 IUnknown, 3-5 IInspectable, puis celles de l'interface, dans l'ordre des métadonnées de Windows).</summary>
    static T Slot<T>(IntPtr p, int i) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(p), i * IntPtr.Size));
    static void Hr(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    static IntPtr HStr(string s) { Hr(WindowsCreateString(s, s.Length, out var h)); return h; }
    static IntPtr Factory(string cls, string iid)
    {
        var h = HStr(cls); var g = new Guid(iid);
        try { Hr(RoGetActivationFactory(h, ref g, out var f)); return f; } finally { WindowsDeleteString(h); }
    }
    /// <summary>Attend la fin d'une opération WinRT en lisant son état (IAsyncInfo), sans rappel à implémenter.</summary>
    static async Task Done(IntPtr op)
    {
        var g = new Guid("00000036-0000-0000-C000-000000000046");
        Hr(Marshal.QueryInterface(op, in g, out var info));
        try
        {
            int st;
            while (true) { Hr(Slot<IntOut>(info, 7)(info, out st)); if (st != 0) break; await Task.Delay(20); }      // 0 en cours, 1 fini, 2 annulé, 3 erreur
            if (st != 1) { Slot<IntOut>(info, 8)(info, out int err); Marshal.ThrowExceptionForHR(err < 0 ? err : unchecked((int)0x80004004)); }
        }
        finally { Marshal.Release(info); }
    }

    /// <summary>Image actuelle de l'écran de verrouillage, si c'est un fichier lisible (sinon null).</summary>
    public static string? LockScreenFile()
    {
        IntPtr ls = IntPtr.Zero, uri = IntPtr.Zero, s = IntPtr.Zero;
        try
        {
            ls = Factory(LockCls, LockIid);
            Hr(Slot<PtrOut>(ls, 6)(ls, out uri));      // OriginalImageFile
            if (uri == IntPtr.Zero) return null;
            Hr(Slot<PtrOut>(uri, 6)(uri, out s));      // IUriRuntimeClass.AbsoluteUri
            var text = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(s, out uint n), (int)n);
            return Uri.TryCreate(text, UriKind.Absolute, out var u) && u.IsFile && File.Exists(u.LocalPath) ? u.LocalPath : null;
        }
        catch (Exception ex) { Log.Ex("Écran de verrouillage", ex); return null; }
        finally { if (s != IntPtr.Zero) WindowsDeleteString(s); foreach (var p in new[] { ls, uri }) if (p != IntPtr.Zero) Marshal.Release(p); }
    }

    /// <summary>Met une image locale (jpg, png…) sur l'écran de verrouillage. À appeler depuis le fil de l'interface (COM déjà prêt).</summary>
    public static async Task SetLockScreen(string file)
    {
        file = await Task.Run(() => Compatible(file));
        IntPtr sf = IntPtr.Zero, op = IntPtr.Zero, sfile = IntPtr.Zero, ls = IntPtr.Zero, act = IntPtr.Zero;
        try
        {
            sf = Factory("Windows.Storage.StorageFile", "5984C710-DAF2-43C8-8BB4-A4D3EACFD03F");      // IStorageFileStatics
            var h = HStr(file);
            try { Hr(Slot<PtrInOut>(sf, 6)(sf, h, out op)); } finally { WindowsDeleteString(h); }      // GetFileFromPathAsync
            await Done(op);
            Hr(Slot<PtrOut>(op, 8)(op, out sfile));      // IAsyncOperation<StorageFile>.GetResults
            ls = Factory(LockCls, LockIid);
            Hr(Slot<PtrInOut>(ls, 8)(ls, sfile, out act));      // SetImageFileAsync
            await Done(act);
            Log.Write("Écran de verrouillage : " + file);
        }
        finally { foreach (var p in new[] { sf, op, sfile, ls, act }) if (p != IntPtr.Zero) Marshal.Release(p); }
    }

    /// <summary>Windows n'affiche de façon fiable que jpg, png et bmp : les autres formats (webp…) sont convertis en jpg dans le cache.</summary>
    public static string Compatible(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp") return path;
        var dir = Path.Combine(Core.AppDir, "converted");
        var key = Convert.ToHexString(SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(path + File.GetLastWriteTimeUtc(path).Ticks)));
        var dest = Path.Combine(dir, key + ".jpg");
        if (File.Exists(dest)) return dest;
        Directory.CreateDirectory(dir);
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(path); bi.EndInit();
            using var fs = File.Create(dest + ".tmp");
            var enc = new JpegBitmapEncoder { QualityLevel = 95 };
            enc.Frames.Add(BitmapFrame.Create(bi));
            enc.Save(fs);
        }
        catch (Exception ex)
        {
            try { File.Delete(dest + ".tmp"); } catch { }
            throw new Exception("Format d'image non pris en charge par Windows (" + ext + "). Installe l'extension « Images WebP » du Microsoft Store.", ex);
        }
        File.Move(dest + ".tmp", dest, true);
        return dest;
    }

    // ---------- Application commune (galerie, rotation, raccourcis) ----------
    /// <summary>Applique un fond mémorisé. À appeler depuis le thread de l'interface (le fond vidéo y vit).
    /// Retourne l'image servant à la couleur d'accent (ou null).</summary>
    public static async Task<string?> ApplyAsync(Entry e, Config cfg, CancellationToken ct, Action<string>? status = null, bool remember = true)
    {
        if (e.Video != null)      // vidéo : lue par WallSwitch lui-même, sans Wallpaper Engine
        {
            await Task.Run(() => Core.StopWE(cfg), ct);
            ct.ThrowIfCancellationRequested();
            status?.Invoke("Chargement de la vidéo…");
            var (ok, err) = await Live.StartAsync(e.Video);      // attend que la vidéo s'ouvre vraiment
            if (!ok) throw new Exception(err);
            cfg.LiveVideo = e.Video;
        }
        else if (e.Project != null)
        {
            Live.Stop(); cfg.LiveVideo = "";
            if (!Core.WeRunning()) status?.Invoke("Démarrage de Wallpaper Engine…");     // lancement par Steam : jusqu'à ~20 s
            await Task.Run(() => Core.ApplyWE(cfg, e.Project, ct), ct);
        }
        else
        {
            if (e.Image == null || !File.Exists(e.Image)) throw new Exception("Fichier introuvable : " + e.Image);
            Live.Fade? fade = null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (e.Monitor == null) try { fade = await Live.Crossfade(Current(), e.Image, Fits[Math.Clamp(cfg.FitOf(e.Image), 0, Fits.Length - 1)].Pos); } catch (Exception ex) { Log.Ex("Fondu du fond d'écran", ex); }
            Motion.Step("fondu monté", sw);
            try
            {
                await Task.Run(() => Core.Apply(e.Image, cfg, e.Monitor, ct), ct);      // pendant l'apparition : le fondu cache le changement
                Motion.Step("Core.Apply", sw);
                if (fade != null) await fade.Revealed;      // la suite (accent, retour de la galerie) attend la fin de l'apparition
                Motion.Step("fondu prêt", sw);
            }
            finally { if (fade != null) _ = fade.Close().ContinueWith(_ => Motion.Step("fondu fermé", sw)); }
            Live.Stop(); cfg.LiveVideo = "";       // seulement une fois l'image posée : pas d'écran noir si l'application échoue
        }
        var sw2 = System.Diagnostics.Stopwatch.StartNew();
        try { cfg.Save(); } catch (Exception ex) { Log.Ex("Enregistrement de la configuration", ex); }
        if (remember) Library.AddHistory(e);
        Motion.Step("config + historique", sw2);
        Log.Write("Fond appliqué : " + e.Name + (e.Monitor != null ? " (un écran)" : ""));
        return e.Project != null ? e.Preview : e.Image;
    }

    // ---------- Fichiers ----------
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd; public uint wFunc;
        public string pFrom; public string? pTo;
        public ushort fFlags; public bool fAnyOperationsAborted;
        public IntPtr hNameMappings; public string? lpszProgressTitle;
    }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    /// <summary>Met des fichiers à la corbeille (récupérables). Retourne true si tout s'est bien passé. Utilisable hors du thread de l'interface.</summary>
    public static bool Recycle(IEnumerable<string> files)
    {
        var list = files.ToList();
        if (list.Count == 0) return true;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = 3,                                                 // FO_DELETE
            pFrom = string.Join("\0", list) + "\0\0",                  // liste terminée par un double zéro
            fFlags = 0x0040 | 0x0010 | 0x0004 | 0x0400,               // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI
        };
        int r = SHFileOperation(ref op);
        if (r != 0 || op.fAnyOperationsAborted) { Log.Write("Corbeille : échec (code " + r + ")"); return false; }
        return true;      // l'appelant fait Library.Forget depuis le thread de l'interface
    }

    /// <summary>Ouvre l'Explorateur sur le fichier (sélectionné).</summary>
    public static void Reveal(string file)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + file + "\"") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Ex("Explorateur", ex); }
    }

    /// <summary>Groupes de fichiers identiques (même taille puis même empreinte SHA-256). Le premier de chaque groupe est l'original.</summary>
    public static List<List<string>> Duplicates(string folder, Action<int, int>? progress, CancellationToken ct)
    {
        var groups = new List<List<string>>();
        var bySize = Core.ImagePaths(folder).GroupBy(p => { try { return new FileInfo(p).Length; } catch { return -1L; } })
                                            .Where(g => g.Key > 0 && g.Count() > 1).ToList();
        int total = bySize.Sum(g => g.Count()), done = 0;
        foreach (var g in bySize)
        {
            foreach (var byHash in g.GroupBy(p =>
            {
                ct.ThrowIfCancellationRequested();
                progress?.Invoke(++done, total);
                try { using var fs = File.OpenRead(p); return Convert.ToHexString(SHA256.HashData(fs)); }
                catch { return p; }      // illisible : jamais considéré comme doublon
            }))
                if (byHash.Count() > 1) groups.Add(byHash.OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToList());
        }
        return groups;
    }

    // ---------- Cache (miniatures, téléchargements, conversions) ----------
    static readonly string[] CacheDirs = { "thumbs", "downloads", "converted" };

    public static long CacheSize()
    {
        long n = 0;
        foreach (var d in CacheDirs)
        {
            var p = Path.Combine(Core.AppDir, d);
            if (!Directory.Exists(p)) continue;
            foreach (var f in new DirectoryInfo(p).EnumerateFiles()) n += f.Length;
        }
        return n;
    }

    /// <summary>Réduit le cache sous maxBytes en supprimant les fichiers les plus anciens (0 = tout vider).
    /// Les favoris et les derniers fonds appliqués sont gardés.</summary>
    public static (int Files, long Bytes) TrimCache(long maxBytes, HashSet<string> keep)
    {
        var files = CacheDirs.Select(d => Path.Combine(Core.AppDir, d)).Where(Directory.Exists)
            .SelectMany(d => new DirectoryInfo(d).EnumerateFiles()).OrderBy(f => f.LastWriteTimeUtc).ToList();
        long size = files.Sum(f => f.Length);
        int n = 0; long freed = 0;
        foreach (var f in files)
        {
            if (size <= maxBytes) break;
            if (keep.Contains(f.FullName)) continue;
            try { long l = f.Length; f.Delete(); size -= l; freed += l; n++; } catch { }
        }
        return (n, freed);
    }

    public static string Mo(long bytes) => bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0") + (L.En ? " GB" : " Go") : (bytes / 1048576.0).ToString("0") + (L.En ? " MB" : " Mo");
}
