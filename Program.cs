using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace WallSwitch;

sealed class HotkeyHost : IDisposable
{
    readonly HwndSource src = new(0, 0, 0, 0, 0, "WallSwitchHK", IntPtr.Zero);
    public event Action? Pressed;
    public HotkeyHost() { src.AddHook(Hook); }

    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);

    IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        if (m == 0x0312 && w.ToInt32() == 1) { Pressed?.Invoke(); handled = true; }
        return IntPtr.Zero;
    }

    public bool Register(string s)
    {
        UnregisterHotKey(src.Handle, 1);
        uint mod = 0x4000; // MOD_NOREPEAT
        Key? key = null;
        foreach (var p in s.Split('+', StringSplitOptions.TrimEntries))
            switch (p.ToLowerInvariant())
            {
                case "ctrl": mod |= 2; break;
                case "alt": mod |= 1; break;
                case "shift": mod |= 4; break;
                case "win": mod |= 8; break;
                default: if (Enum.TryParse<Key>(p, true, out var k)) key = k; break;
            }
        return key != null && RegisterHotKey(src.Handle, 1, mod, (uint)KeyInterop.VirtualKeyFromKey(key.Value));
    }

    public void Dispose() { UnregisterHotKey(src.Handle, 1); src.Dispose(); }
}

static class Program
{
    [STAThread]
    static void Main()
    {
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "WallSwitch.Show");
        using var mutex = new Mutex(true, "WallSwitch.Single", out bool first);
        if (!first) { show.Set(); return; }   // 2e lancement : ouvre la page de l'app déjà active

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => e.Handled = true;
        var cfg = Config.Load();
        var hk = new HotkeyHost();
        var tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Visible = true, Text = "WallSwitch" };
        Overlay? ov = null;
        MainWindow? main = null;

        bool Bind(bool quiet = false)
        {
            bool ok = hk.Register(cfg.Hotkey);
            if (!ok && !quiet)
                tray.ShowBalloonTip(3000, "WallSwitch", "Raccourci invalide ou déjà utilisé : " + cfg.Hotkey, Forms.ToolTipIcon.Warning);
            return ok;
        }

        void ShowMain(string page = "Général")
        {
            if (main != null) { main.Activate(); return; }
            var w = new MainWindow(cfg, () => Bind(true), page);
            main = w;
            w.Closed += (_, _) => { main = null; GC.Collect(2, GCCollectionMode.Forced, true, true); };
            w.Show(); w.Activate();
        }

        void Toggle()
        {
            if (ov != null) { ov.Close(); return; }
            var w = new Overlay(cfg, () => { ov?.Close(); ShowMain("Fonds d'écran"); });
            ov = w;
            w.Closed += (_, _) => { ov = null; GC.Collect(2, GCCollectionMode.Forced, true, true); };
            w.Show(); w.Activate();
        }

        hk.Pressed += Toggle;
        Bind();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Ouvrir la galerie", null, (_, _) => Toggle());
        menu.Items.Add("Paramètres", null, (_, _) => ShowMain());
        menu.Items.Add("Quitter", null, (_, _) => { tray.Visible = false; hk.Dispose(); app.Shutdown(); });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowMain();

        new Thread(() =>
        {
            try { while (show.WaitOne()) app.Dispatcher.InvokeAsync(() => ShowMain()); } catch { }
        }) { IsBackground = true }.Start();

        // Premier lancement : ouvre directement la page de l'application
        if (!cfg.FirstRunDone) ShowMain(cfg.Folder == "" ? "Fonds d'écran" : "Général");

        app.Run();
    }
}
