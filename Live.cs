using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WallSwitch;

/// <summary>
/// Fond d'écran vidéo intégré, sans Wallpaper Engine : une fenêtre collée derrière les icônes du bureau lit la vidéo en boucle (muette).
/// Elle se met en pause quand une fenêtre maximisée ou plein écran cache le bureau (économie de CPU / GPU).
/// </summary>
static class Live
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint cmd);

    static Window? win;
    static MediaElement? media;
    static DispatcherTimer? watch;
    static bool paused;

    /// <summary>Avertit d'un échec de lecture survenu après le démarrage (codec manquant, fichier illisible…).</summary>
    public static event Action<string>? Failed;

    /// <summary>Lance la vidéo et ATTEND qu'elle s'ouvre vraiment (sinon un codec manquant échouait sans que personne ne le voie).</summary>
    public static async Task<(bool Ok, string Error)> StartAsync(string video)
    {
        Stop();
        try
        {
            var name = System.IO.Path.GetFileName(video);
            var opened = new TaskCompletionSource<string?>();      // null = ouverture réussie, sinon message d'erreur
            var me = new MediaElement
            {
                LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual,
                IsMuted = true, Volume = 0, Stretch = Stretch.UniformToFill, Source = new Uri(video)
            };
            me.MediaOpened += (_, _) => opened.TrySetResult(null);
            me.MediaEnded += (_, _) => { me.Position = TimeSpan.Zero; me.Play(); };     // lecture en boucle
            me.MediaFailed += (_, ev) =>
            {
                var msg = "Impossible de lire « " + name + " » : " + ev.ErrorException.Message + " (codec manquant ? Installe les extensions vidéo VP9, AV1 et HEVC du Microsoft Store.)";
                Log.Write(msg);
                if (!opened.TrySetResult(msg) && ReferenceEquals(media, me)) { Stop(); Failed?.Invoke(msg); }   // échec survenu après le démarrage
            };

            var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Background = Brushes.Black, Content = me };
            var h = new WindowInteropHelper(w).EnsureHandle();
            var parent = FindDesktopParent();
            if (parent == IntPtr.Zero)
            {
                w.Close();
                const string noDesk = "Impossible d'intégrer le fond au bureau Windows.";
                Log.Write(noDesk);
                return (false, noDesk);
            }

            int st = GetWindowLong(h, -16);                                                   // GWL_STYLE : popup -> enfant du bureau
            SetWindowLong(h, -16, unchecked((int)(((uint)st & ~0x80000000u) | 0x40000000u)));
            SetParent(h, parent);
            w.Show();
            GetWindowRect(parent, out var pr);
            var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            SetWindowPos(h, new IntPtr(1), b.Left - pr.L, b.Top - pr.T, b.Width, b.Height, 0x0010 | 0x0040);   // derrière les icônes, sans prendre le focus
            me.Play();

            win = w; media = me;
            watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            watch.Tick += (_, _) =>
            {
                bool hidden = DesktopHidden();
                if (hidden && !paused) { me.Pause(); paused = true; }
                else if (!hidden && paused) { me.Play(); paused = false; }
            };
            watch.Start();

            var cls = new StringBuilder(64);
            GetClassName(parent, cls, 64);
            Log.Write("Fond vidéo : " + name + " | parent " + cls + " " + parent + " | fenêtre visible : " + IsWindowVisible(h) + " | zone " + pr.L + "," + pr.T + "," + pr.R + "," + pr.B);

            var done = await Task.WhenAny(opened.Task, Task.Delay(8000));
            string? failure = done == opened.Task ? opened.Task.Result : "Délai dépassé : la vidéo ne s'ouvre pas (codec non pris en charge ?)";
            if (failure != null)
            {
                if (ReferenceEquals(media, me)) Stop();     // si un autre fond a pris la place entre-temps, on n'y touche pas
                return (false, failure);
            }
            Log.Write("Fond vidéo ouvert : " + name);
            return (true, "");
        }
        catch (Exception ex) { Log.Ex("Fond vidéo", ex); Stop(); return (false, ex.Message); }
    }

    public static void Stop()
    {
        watch?.Stop(); watch = null; paused = false;
        if (media != null) { media.Stop(); media.Source = null; media.Close(); media = null; }
        win?.Close(); win = null;
    }

    /// <summary>Au démarrage de Windows le bureau n'est pas toujours prêt : on réessaie quelques secondes.</summary>
    public static async Task RestoreAsync(Config cfg)
    {
        var video = cfg.LiveVideo;
        if (video == "" || !File.Exists(video)) return;
        for (int i = 0; i < 8; i++)
        {
            await Task.Delay(2500);
            if (cfg.LiveVideo != video || media != null) return;      // un autre fond a été choisi entre-temps : on ne l'écrase pas
            if ((await StartAsync(video)).Ok) return;
        }
    }

    static Window? fadeWin;
    static Grid? fadeGrid;
    static int fadeVer;

    /// <summary>Fondu en cours : Revealed = le nouveau fond est entièrement visible ; Close = à appeler une fois le vrai fond posé.</summary>
    public sealed record Fade(Task Revealed, Func<Task> Close);

    /// <summary>Fondu enchaîné du fond d'écran (Windows le change d'un coup) : une fenêtre derrière les icônes montre l'ancien fond,
    /// le nouveau apparaît par-dessus pendant que Windows pose le vrai fond dessous, puis la fenêtre se retire. Retourne dès que la
    /// fenêtre couvre le bureau, ou null (animations coupées, fond vidéo, mosaïque ou image illisible : changement direct, comme avant).
    /// Un fondu demandé pendant le précédent reprend sa fenêtre : la nouvelle image apparaît par-dessus ce qui est affiché, sans retour à l'ancien fond.</summary>
    public static async Task<Fade?> Crossfade(string? from, string to, int pos)
    {
        var stretch = pos switch { 4 => Stretch.UniformToFill, 3 => Stretch.Uniform, 2 => Stretch.Fill, 0 => Stretch.None, _ => (Stretch?)null };
        if (!Motion.On || !Motion.WallFadeOn || media != null || stretch == null || from == null || !File.Exists(from) || string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) { Log.Write($"Fondu sauté (animations {Motion.On}, vidéo {media != null}, ajustement {pos}, ancien « {from} »)"); return null; }
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        static ImageSource? Load(string p, int w) { try { var bi = new System.Windows.Media.Imaging.BitmapImage(); bi.BeginInit(); bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.DecodePixelWidth = w; bi.UriSource = new Uri(p); bi.EndInit(); bi.Freeze(); return bi; } catch { return null; } }
        int ver = ++fadeVer;      // ce fondu prend la main tout de suite : le précédent ne fermera plus la fenêtre pendant le chargement
        void Drop() { if (ver == fadeVer) { fadeWin?.Close(); fadeWin = null; fadeGrid = null; } }
        bool reuse = fadeWin != null;
        var (a, n) = await Task.Run(() => (reuse ? null : Load(from, b.Width), Load(to, b.Width)));
        if (n == null || ver != fadeVer) { Drop(); return null; }
        Image Pic(ImageSource s) => new() { Source = s, Stretch = stretch.Value, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (fadeWin == null)      // (le fondu précédent a pu se fermer pendant le chargement)
        {
            a ??= await Task.Run(() => Load(from, b.Width));
            var progman = FindWindow("Progman", null);
            if (a == null || progman == IntPtr.Zero || ver != fadeVer) { Drop(); return null; }
            var grid = new Grid(); grid.Children.Add(Pic(a));
            // Montée hors de l'écran : Show() la met d'abord au-dessus des applis, elle ne doit jamais y être vue
            var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Background = Brushes.Black, Content = grid,
                Left = -32000, Top = -32000, Width = b.Width, Height = b.Height };
            var h = new WindowInteropHelper(w).EnsureHandle();
            // Fenêtre ordinaire posée juste au-dessus du bureau, sous toutes les autres : sous Windows 11 24H2, une fenêtre enfant
            // du bureau (Progman / WorkerW) ne s'affiche plus (pas de surface de rendu). Revers : elle couvre les icônes pendant le fondu.
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x20 | 0x8000000);      // outil (pas dans Alt+Tab), clics vers le bureau, jamais active
            var drawn = new TaskCompletionSource();
            w.ContentRendered += (_, _) => drawn.TrySetResult();
            w.Show();
            await Task.WhenAny(drawn.Task, Task.Delay(300));      // première image dessinée : pas d'éclair noir en arrivant à l'écran
            SetWindowPos(h, GetWindow(progman, 3), b.Left, b.Top, b.Width, b.Height, 0x0010);      // place et rang en un seul appel : GW_HWNDPREV, juste au-dessus du bureau
            fadeWin = w; fadeGrid = grid;
        }
        var top = Pic(n); top.Opacity = 0;
        fadeGrid!.Children.Add(top);
        var shown = new TaskCompletionSource();
        Motion.Run(top, UIElement.OpacityProperty, 0, 1, Motion.Reveal, () => shown.TrySetResult(), Motion.Flow);
        var revealed = Task.WhenAny(shown.Task, Task.Delay(1200));      // filet : une animation interrompue ne bloque jamais l'application
        return new Fade(revealed, async () =>      // à appeler une fois le vrai fond posé
        {
            // 800 ms : mesuré, Windows redessine le bureau jusqu'à ~500 ms après avoir accepté le fond, et il ne signale pas la fin
            await Task.WhenAll(revealed, Task.Delay(800));
            Drop();      // seulement si aucun fondu plus récent n'a repris la fenêtre : sinon c'est lui qui la fermera
        });
    }

    /// <summary>Liste des icônes du bureau (fille de Progman, ou d'un WorkerW selon la version de Windows).</summary>
    internal static IntPtr IconList()
    {
        IntPtr res = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            var view = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view != IntPtr.Zero) res = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
            return res == IntPtr.Zero;
        }, IntPtr.Zero);
        return res;
    }

    /// <summary>Fait partie du fond, en plus de Progman : notre fondu en cours, ou un WorkerW plein écran (selon la version de Windows).</summary>
    internal static bool Backdrop(IntPtr h)
    {
        if (fadeWin != null && new WindowInteropHelper(fadeWin).Handle == h) return true;
        var sb = new StringBuilder(16);
        if (!IsWindowVisible(h) || GetClassName(h, sb, 16) == 0 || sb.ToString() != "WorkerW") return false;
        GetWindowRect(h, out var r); var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        return r.R - r.L >= b.Width && r.B - r.T >= b.Height;
    }

    // Fenêtre « derrière les icônes » : WorkerW (méthode classique), ou son équivalent enfant de Progman (Windows 11 24H2).
    static IntPtr FindDesktopParent()
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return IntPtr.Zero;
        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out _);     // demande à Windows de créer le WorkerW
        IntPtr worker = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                worker = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);
        if (worker == IntPtr.Zero) worker = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
        return worker != IntPtr.Zero ? worker : progman;
    }

    // Une fenêtre au premier plan couvre tout l'écran (plein écran ou maximisée) : inutile d'animer le bureau.
    internal static bool DesktopHidden()
    {
        if (Overlay.Shown) return false;      // la galerie est plein écran mais transparente
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        var sb = new StringBuilder(64);
        GetClassName(fg, sb, 64);
        if (sb.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        GetWindowRect(fg, out var r);
        var a = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        return r.L <= a.Left + 8 && r.T <= a.Top + 8 && r.R >= a.Right - 8 && r.B >= a.Bottom - 8;
    }
}
