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
    [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);

    static Window? win;
    static MediaElement? media;
    static DispatcherTimer? watch;
    static bool paused;

    /// <summary>Avertit d'un échec de lecture survenu après le démarrage (codec manquant, fichier illisible…).</summary>
    public static event Action<string>? Failed;

    public static bool Start(string video, out string error)
    {
        Stop();
        error = "";
        try
        {
            var me = new MediaElement
            {
                LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual,
                IsMuted = true, Volume = 0, Stretch = Stretch.UniformToFill, Source = new Uri(video)
            };
            me.MediaEnded += (_, _) => { me.Position = TimeSpan.Zero; me.Play(); };     // lecture en boucle
            me.MediaFailed += (_, e) =>
            {
                Stop();
                Failed?.Invoke("Impossible de lire « " + System.IO.Path.GetFileName(video) + " » (codec non pris en charge ?) : " + e.ErrorException.Message);
            };

            var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Background = Brushes.Black, Content = me };
            var h = new WindowInteropHelper(w).EnsureHandle();
            var parent = FindDesktopParent();
            if (parent == IntPtr.Zero) { w.Close(); error = "Impossible d'intégrer le fond au bureau Windows."; Log.Write(error); return false; }

            int st = GetWindowLong(h, -16);                                                   // GWL_STYLE : popup -> enfant du bureau
            SetWindowLong(h, -16, unchecked((int)(((uint)st & ~0x80000000u) | 0x40000000u)));
            SetParent(h, parent);
            w.Show();
            GetWindowRect(parent, out var pr);
            var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            SetWindowPos(h, new IntPtr(1), b.Left - pr.L, b.Top - pr.T, b.Width, b.Height, 0x0010 | 0x0040);   // derrière les icônes, sans prendre le focus
            me.Play();

            Log.Write("Fond vidéo lancé : " + video + " (parent bureau " + parent + ")");
            win = w; media = me;
            watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            watch.Tick += (_, _) =>
            {
                bool hidden = DesktopHidden();
                if (hidden && !paused) { me.Pause(); paused = true; }
                else if (!hidden && paused) { me.Play(); paused = false; }
            };
            watch.Start();
            return true;
        }
        catch (Exception ex) { error = ex.Message; Log.Ex("Fond vidéo", ex); Stop(); return false; }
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
        if (cfg.LiveVideo == "" || !File.Exists(cfg.LiveVideo)) return;
        for (int i = 0; i < 8; i++)
        {
            await Task.Delay(2500);
            if (Start(cfg.LiveVideo, out _)) return;
        }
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
    static bool DesktopHidden()
    {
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
