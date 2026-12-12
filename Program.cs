using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace WallSwitch;

sealed class HotkeyHost : IDisposable
{
    readonly HwndSource src = new(0, 0, 0, 0, 0, "WallSwitchHK", IntPtr.Zero);
    string current = "";
    bool suspended;
    public event Action? Pressed;
    public HotkeyHost() { src.AddHook(Hook); }

    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);

    IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        if (m == 0x0312 && w.ToInt32() == 1) { Pressed?.Invoke(); handled = true; }
        return IntPtr.Zero;
    }

    static bool Parse(string s, out uint mod, out uint vk)
    {
        mod = 0; vk = 0;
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
        if (mod == 0 || key == null) return false;      // au moins un modificateur obligatoire
        mod |= 0x4000;                                  // MOD_NOREPEAT
        vk = (uint)KeyInterop.VirtualKeyFromKey(key.Value);
        return vk != 0;
    }

    bool Apply(string s) => Parse(s, out var m, out var v) && RegisterHotKey(src.Handle, 1, m, v);

    /// <summary>Enregistre un nouveau raccourci. En cas d'échec, l'ancien reste actif.</summary>
    public bool Register(string s)
    {
        UnregisterHotKey(src.Handle, 1);
        if (Apply(s)) { current = s; suspended = false; return true; }
        if (!suspended && current != "") Apply(current);
        return false;
    }

    // Pendant la saisie d'un nouveau raccourci, on libère l'ancien : sinon Windows le "mange"
    // et le champ de saisie ne reçoit jamais la combinaison.
    public void Suspend() { suspended = true; UnregisterHotKey(src.Handle, 1); }
    public void Resume() { suspended = false; UnregisterHotKey(src.Handle, 1); if (current != "") Apply(current); }

    public void Dispose() { UnregisterHotKey(src.Handle, 1); src.Dispose(); }
}

static class Program
{
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);

    // Attend que Ctrl / Alt / Maj / Win du raccourci soient relâchés avant d'ouvrir la galerie (max ~0,8 s).
    static async Task WaitModifiersUp()
    {
        for (int i = 0; i < 40 && (GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x10) < 0
                                   || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0); i++)
            await Task.Delay(20);
    }

    [DllImport("kernel32")] static extern bool SetProcessWorkingSetSize(IntPtr h, IntPtr min, IntPtr max);

    // Après la fermeture d'une fenêtre : nettoie la mémoire .NET et rend la RAM à Windows (quelques Mo au repos).
    static void Trim()
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
    }

    [STAThread]
    static void Main()
    {
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "WallSwitch.Show");
        using var mutex = new Mutex(true, "WallSwitch.Single", out bool first);
        if (!first) { show.Set(); return; }   // 2e lancement : ouvre la page de l'app déjà active

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Log.Ex("Erreur interface", e.Exception); e.Handled = true; };   // l'appli continue, mais l'erreur est notée
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Erreur fatale : " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Ex("Tâche", e.Exception); e.SetObserved(); };
        var cfg = Config.Load();
        Log.Write("Démarrage de WallSwitch");
        Core.EnsureFolder(cfg);       // dossier de fonds par défaut : C:\Users\<nom>\wallpapers
        var hk = new HotkeyHost();
        var tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Visible = true, Text = "WallSwitch" };
        Overlay? ov = null;
        MainWindow? main = null;

        bool Bind(bool quiet = false)
        {
            bool ok = hk.Register(cfg.Hotkey);
            Log.Write("Raccourci " + cfg.Hotkey + (ok ? " enregistré" : " REFUSÉ (déjà utilisé ?)"));
            if (!ok && !quiet)
                tray.ShowBalloonTip(3000, "WallSwitch", "Raccourci invalide ou déjà utilisé : " + cfg.Hotkey, Forms.ToolTipIcon.Warning);
            return ok;
        }

        void ShowMain(string page = "Général")
        {
            if (main != null) { main.Activate(); return; }
            var w = new MainWindow(cfg, hk, page);
            main = w;
            w.Closed += (_, _) => { main = null; Trim(); };
            w.Show(); w.Activate();
        }

        bool opening = false;
        async void Toggle()
        {
            if (ov != null) { ov.Close(); return; }
            if (opening) return;
            opening = true;
            try
            {
                await WaitModifiersUp();
                var w = new Overlay(cfg, () => { ov?.Close(); ShowMain("Fonds d'écran"); });
                ov = w;
                w.Closed += (_, _) => { ov = null; Trim(); };
                w.Show(); w.Activate();
            }
            catch (Exception ex) { Log.Ex("Ouverture de la galerie", ex); ov = null; }
            finally { opening = false; }
        }

        hk.Pressed += Toggle;
        Bind();
        Live.Failed += msg => { Log.Write(msg); tray.ShowBalloonTip(4000, "WallSwitch", msg, Forms.ToolTipIcon.Warning); };
        _ = app.Dispatcher.InvokeAsync(() => Live.RestoreAsync(cfg));       // relance le fond vidéo d'avant
        // Au repos (ni galerie ni paramètres ouverts), on rend régulièrement la mémoire inutilisée à Windows.
        var idle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        idle.Tick += (_, _) => { if (ov == null && main == null) Trim(); };
        idle.Start();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Ouvrir la galerie", null, (_, _) => Toggle());
        menu.Items.Add("Paramètres", null, (_, _) => ShowMain());
        menu.Items.Add("Quitter", null, (_, _) => { Live.Stop(); tray.Visible = false; hk.Dispose(); app.Shutdown(); });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowMain();

        new Thread(() =>
        {
            try { while (show.WaitOne()) app.Dispatcher.InvokeAsync(() => ShowMain()); } catch { }
        }) { IsBackground = true }.Start();

        // Premier lancement : propose d'abord les collections de fonds d'écran, puis ouvre la page de l'application
        if (!cfg.PacksAsked) _ = app.Dispatcher.InvokeAsync(() => new PackWindow(cfg).Show());
        if (!cfg.FirstRunDone) ShowMain("Fonds d'écran");

        app.Run();
    }
}
