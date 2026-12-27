using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace WallSwitch;

/// <summary>Raccourcis clavier globaux. Identifiants : 1 galerie, 2 fond suivant, 3 fond précédent, 4 paramètres.</summary>
sealed class HotkeyHost : IDisposable
{
    public const int Gallery = 1, Next = 2, Prev = 3, Settings = 4;
    readonly HwndSource src = new(0, 0, 0, 0, 0, "WallSwitchHK", IntPtr.Zero);
    readonly Dictionary<int, string> current = new();
    bool suspended;
    public event Action<int>? Pressed;
    public HotkeyHost() { src.AddHook(Hook); }

    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);

    IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        if (m == 0x0312 && current.ContainsKey(w.ToInt32())) { Pressed?.Invoke(w.ToInt32()); handled = true; }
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

    bool Apply(int id, string s) => Parse(s, out var m, out var v) && RegisterHotKey(src.Handle, id, m, v);

    /// <summary>Enregistre un raccourci (vide = désactivé). En cas d'échec, l'ancien reste actif.</summary>
    public bool Register(int id, string s)
    {
        UnregisterHotKey(src.Handle, id);
        if (s == "") { current.Remove(id); return true; }
        if (suspended ? Parse(s, out _, out _) && Apply(id, s) && UnregisterHotKey(src.Handle, id) : Apply(id, s)) { current[id] = s; return true; }
        if (!suspended && current.TryGetValue(id, out var old)) Apply(id, old);
        return false;
    }

    // Pendant la saisie d'un nouveau raccourci, on libère tous les raccourcis : sinon Windows les "mange"
    // et le champ de saisie ne reçoit jamais la combinaison.
    public void Suspend() { suspended = true; foreach (var id in current.Keys) UnregisterHotKey(src.Handle, id); }
    public void Resume()
    {
        suspended = false;
        foreach (var (id, s) in current) { UnregisterHotKey(src.Handle, id); Apply(id, s); }
    }

    public void Dispose() { foreach (var id in current.Keys) UnregisterHotKey(src.Handle, id); src.Dispose(); }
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
    static void Trim() => System.Windows.Application.Current.Dispatcher.BeginInvoke(TrimNow, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    static void TrimNow()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
    }

    /// <summary>Icône de la zone de notification : le logo de l'appli (MainWindow.LogoImage) en 32 px.</summary>
    static System.Drawing.Icon MakeIcon(Config cfg)
    {
        try
        {
            var rt = MainWindow.LogoBitmap();
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rt));
            using var ms = new System.IO.MemoryStream(); enc.Save(ms); ms.Position = 0;
            using var bmp = new System.Drawing.Bitmap(ms);
            var h = bmp.GetHicon();
            var ico = (System.Drawing.Icon)System.Drawing.Icon.FromHandle(h).Clone();
            DestroyIcon(h);
            return ico;
        }
        catch (Exception ex) { Log.Ex("Icône", ex); return System.Drawing.SystemIcons.Application; }
    }

    [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);      // -1 : l'app déjà active peut passer au premier plan

    [STAThread]
    static void Main()
    {
        // Auto-contrôle des thèmes intégrés (contraste ≥ 4,5:1) : WallSwitch.exe --verifier-themes ; code de sortie = nombre d'échecs, détail dans le journal
        if (Environment.GetCommandLineArgs().Contains("--verifier-themes"))
        {
            var bad = Theme.Check();
            Log.Write($"Vérification des thèmes : {Theme.Builtins.Count()} thèmes, {bad.Count} échec(s)" + string.Concat(bad.Select(b => "\n  " + b)));
            Environment.Exit(bad.Count);
        }
        // Assistant d'installation : exe publié lancé hors de son dossier d'installation, ou --installer ; --desinstaller depuis « Applications installées »
        var args = Environment.GetCommandLineArgs();
        if (args.Contains("--mettre-a-jour")) { Setup.SelfUpdate(Config.Load()); return; }      // exe téléchargé par « Mettre à jour »
        if (args.Contains("--desinstaller") || args.Contains("--installer") || Setup.Needed(Config.Load()))
        {
            var sc = Config.Load();
            try { L.WriteTexts(); } catch (Exception ex) { Log.Ex("Textes", ex); }
            L.Set(sc.Language);
            var sa = new Application();
            sa.DispatcherUnhandledException += (_, e) => { Log.Ex("Installation", e.Exception); e.Handled = true; };
            if (args.Contains("--desinstaller")) Setup.Uninstall(sc); else sa.Run(new Setup(sc));
            return;
        }
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "WallSwitch.Show");
        using var edit = new EventWaitHandle(false, EventResetMode.AutoReset, "WallSwitch.Widgets");
        using var mutex = new Mutex(true, "WallSwitch.Single", out bool first);
        bool widgets = args.Contains("--widgets");      // clic droit sur le bureau (Core.DesktopMenu)
        if (!first) { AllowSetForegroundWindow(-1); (widgets ? edit : show).Set(); return; }   // 2e lancement : ouvre la page (ou l'éditeur des widgets) de l'app déjà active

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Log.Ex("Erreur interface", e.Exception); e.Handled = true; };   // l'appli continue, mais l'erreur est notée
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Erreur fatale : " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Ex("Tâche", e.Exception); e.SetObserved(); };
        var cfg = Widgets.Cfg = Config.Load();
        try { L.WriteTexts(); } catch (Exception ex) { Log.Ex("Textes", ex); }
        L.Set(cfg.Language); Motion.Apply(cfg); Sfx.On = cfg.Sounds; Sfx.Volume = cfg.SoundVolume / 100.0; Sfx.HookClicks(); Motion.HookPress();
        Log.Write("Démarrage de Jirynum");
        Motion.Watchdog();
        Core.DesktopMenu();
        try { Core.RepairStartup(cfg); } catch (Exception ex) { Log.Ex("Démarrage automatique", ex); }
        Core.EnsureFolder(cfg);       // dossier de fonds par défaut : C:\Users\<nom>\wallpapers
        var hk = new HotkeyHost();
        var tray = new Forms.NotifyIcon { Icon = MakeIcon(cfg), Visible = true, Text = "Jirynum" };
        if (System.IO.File.Exists(System.IO.Path.Combine(Core.AppDir, "WallSwitch.ico"))) try { MainWindow.LogoIco(); } catch (Exception ex) { Log.Ex("Icône des raccourcis", ex); }      // raccourcis existants : nouveau logo
        var rot = new Rotation(cfg);
        Overlay? ov = null;
        MainWindow? main = null;

        void Bind()
        {
            foreach (var (id, combo) in new[] { (HotkeyHost.Gallery, cfg.Hotkey), (HotkeyHost.Next, cfg.HotkeyNext), (HotkeyHost.Prev, cfg.HotkeyPrev), (HotkeyHost.Settings, cfg.HotkeySettings) })
            {
                bool ok = hk.Register(id, combo);
                Log.Write("Raccourci " + combo + (ok ? " enregistré" : " REFUSÉ (déjà utilisé ?)"));
                if (!ok && id == HotkeyHost.Gallery)
                    tray.ShowBalloonTip(3000, "Jirynum", L.T("Raccourci invalide ou déjà utilisé : " + combo), Forms.ToolTipIcon.Warning);
            }
        }

        void ShowMain(string page = "Général")
        {
            if (main != null) { main.Activate(); return; }
            var w = new MainWindow(cfg, hk, rot, page);
            main = w;
            w.Closed += (_, _) => { main = null; Trim(); };
            w.Show(); w.Activate();
        }

        MainWindow.Reopen = p => ShowMain(p);
        bool opening = false;
        MainWindow.OpenGallery = () => { if (ov == null) Toggle(); };
        MainWindow.ChooseInGallery = f => { if (ov == null) Toggle(f); };
        async void Toggle(Func<string, Task>? choose = null)
        {
            if (ov != null) { ov.Close(); return; }
            if (opening) return;
            opening = true;
            try
            {
                await WaitModifiersUp();
                var w = new Overlay(cfg, () => { ov?.Close(); ShowMain("Fonds d'écran"); }, choose);
                ov = w;
                w.Closed += (_, _) => { ov = null; Trim(); };
                w.Show(); w.Activate();
            }
            catch (Exception ex) { Log.Ex("Ouverture de la galerie", ex); ov = null; }
            finally { opening = false; }
        }

        hk.Pressed += id =>
        {
            if (id == HotkeyHost.Gallery) Toggle();
            else if (id == HotkeyHost.Settings) { ov?.Close(); ShowMain(); }
            else if (ov == null) _ = id == HotkeyHost.Next ? rot.Next() : rot.Previous();     // galerie ouverte : elle a ses propres touches
        };
        Bind();
        rot.Notify += msg => tray.ShowBalloonTip(3000, "Jirynum", L.T(msg), Forms.ToolTipIcon.Info);
        rot.Applied += path => Core.SyncAccent(cfg, path);
        // Cache : réduit en arrière-plan au démarrage (favoris et derniers fonds gardés)
        var keep = Library.Protected();
        _ = Task.Run(() =>
        {
            try { var (n, b) = Walls.TrimCache(Math.Max(50, cfg.CacheMB) * 1048576L, keep); if (n > 0) Log.Write($"Cache réduit : {n} fichier(s), {Walls.Mo(b)}"); }
            catch (Exception ex) { Log.Ex("Nettoyage du cache", ex); }
        });
        Live.Failed += msg => { Log.Write(msg); tray.ShowBalloonTip(4000, "Jirynum", L.T(msg), Forms.ToolTipIcon.Warning); };
        _ = app.Dispatcher.InvokeAsync(() => Live.RestoreAsync(cfg));       // relance le fond vidéo d'avant
        _ = app.Dispatcher.InvokeAsync(() => Widgets.Init(cfg));
        // Au repos (ni galerie ni paramètres ouverts), on rend régulièrement la mémoire inutilisée à Windows.
        var idle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        idle.Tick += (_, _) => { if (ov == null && main == null) Trim(); };
        idle.Start();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Ouvrir la galerie", null, (_, _) => Toggle());
        menu.Items.Add("Fond suivant", null, (_, _) => _ = rot.Next());
        menu.Items.Add("Fond précédent", null, (_, _) => _ = rot.Previous());
        var fav = new Forms.ToolStripMenuItem("Ajouter le fond actuel aux favoris");
        fav.Click += (_, _) =>
        {
            var cur = Library.Current;
            if (cur == null) return;
            if (Library.IsFavorite(cur.Key)) Library.RemoveFavorite(cur.Key);
            else Library.AddFavorite(new Entry { Key = cur.Key, Image = cur.Image, Project = cur.Project, Preview = cur.Preview, Title = cur.Title, Type = cur.Type, Video = cur.Video, When = DateTime.Now });
        };
        menu.Items.Add(fav);
        var rotItem = new Forms.ToolStripMenuItem("Rotation automatique");
        rotItem.Click += (_, _) => { cfg.RotateOn = !cfg.RotateOn; rot.Restart(); try { cfg.Save(); } catch { } };
        menu.Items.Add(rotItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Paramètres", null, (_, _) => ShowMain());
        void Quit() { Widgets.Stop(); Live.Stop(); tray.Visible = false; hk.Dispose(); app.Shutdown(); }
        menu.Items.Add("Quitter", null, (_, _) => Quit());
        Setup.Quit = Quit;
        // Mise à jour trouvée : une notification (un clic dessus lance la mise à jour) et les paramètres ouverts affichent tout de suite la section
        bool updTip = false;
        Setup.Found += () => app.Dispatcher.BeginInvoke(() =>
        {
            tray.ShowBalloonTip(8000, "Jirynum", string.Format(L.T("Version {0} disponible : clique ici pour mettre à jour."), Setup.Available), Forms.ToolTipIcon.Info);
            updTip = true;
            main?.Refresh();
        });
        tray.BalloonTipClicked += (_, _) => { if (updTip) { updTip = false; _ = Setup.Apply(); } };
        tray.BalloonTipClosed += (_, _) => updTip = false;
        var update = new Forms.ToolStripMenuItem("") { Visible = false };
        update.Click += (_, _) => _ = Setup.Apply();
        menu.Items.Insert(0, update);
        menu.Opening += (_, _) =>
        {
            TrayRenderer.Apply(menu, cfg);
            var cur = Library.Current;
            fav.Enabled = cur != null;
            foreach (var it in menu.Items.OfType<Forms.ToolStripMenuItem>()) if (it.Tag is string fr) it.Text = L.T(fr);      // la langue a pu changer
            fav.Text = L.T(cur != null && Library.IsFavorite(cur.Key) ? "Retirer le fond actuel des favoris" : "Ajouter le fond actuel aux favoris");
            update.Visible = Setup.Available != null;
            // pas « update.Visible » : WinForms répond false tant que le menu n'est pas affiché, et la ligne restait sans texte
            if (Setup.Available != null) update.Text = L.T("Mettre à jour vers " + Setup.Available);
            rotItem.Checked = cfg.RotateOn;
            rotItem.Text = L.T(cfg.RotateOn ? (cfg.RotateMinutes <= 1 ? "Rotation automatique (chaque minute)" : $"Rotation automatique (toutes les {cfg.RotateMinutes} min)") : "Rotation automatique");
        };
        foreach (var it in menu.Items.OfType<Forms.ToolStripMenuItem>()) { it.Tag = it.Text; it.Text = L.T(it.Text ?? ""); }
        tray.ContextMenuStrip = menu;
        // Mises à jour : 30 s après le démarrage, puis toutes les 6 h (rien depuis bin\Debug)
        if (Setup.Installed(cfg))
        {
            var upd = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            upd.Tick += (_, _) => { upd.Interval = TimeSpan.FromHours(6); if (Setup.Available == null) _ = Setup.Check(cfg); };
            upd.Start();
        }
        tray.DoubleClick += (_, _) => ShowMain();

        new Thread(() =>
        {
            try { while (true) if (WaitHandle.WaitAny(new WaitHandle[] { show, edit }) == 0) app.Dispatcher.InvokeAsync(() => ShowMain()); else app.Dispatcher.InvokeAsync(EditWidgets); } catch { }
        }) { IsBackground = true }.Start();
        void EditWidgets() { ov?.Close(); Widgets.Edit(); }

        // Premier lancement : propose d'abord les collections de fonds d'écran, puis ouvre la page de l'application
        if (!cfg.PacksAsked) _ = app.Dispatcher.InvokeAsync(() => new PackWindow(cfg).Show());
        if (cfg.WindowsColors) _ = app.Dispatcher.InvokeAsync(() => Core.WindowsColors(cfg));      // au lancement aussi : le fond a pu changer sans WallSwitch
        if (args.Contains("--mis-a-jour")) { ShowMain(); _ = app.Dispatcher.InvokeAsync(() => { if (main != null) Setup.ShowUpdated(main, cfg); }, System.Windows.Threading.DispatcherPriority.ApplicationIdle); }      // relancé par la mise à jour
        else if (widgets) _ = app.Dispatcher.InvokeAsync(EditWidgets);
        else if (!cfg.FirstRunDone) ShowMain("Fonds d'écran");
        else if (!cfg.StartInBackground && Environment.GetCommandLineArgs().Contains("--demarrage")) ShowMain();
        else Trim();      // démarrage en arrière-plan : rend tout de suite la RAM du chargement

        app.Run();
    }
}

/// <summary>Menu de l'icône de notification aux couleurs du thème des paramètres : fond plein, survol arrondi, pas de bordure.</summary>
sealed class TrayRenderer : Forms.ToolStripProfessionalRenderer
{
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    readonly System.Drawing.Color bg, hover, text, text2, line, accent;
    readonly int radius;

    TrayRenderer(Theme t)
    {
        static System.Drawing.Color C(System.Windows.Media.Color c) => System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        bg = C(t.Background); hover = C(Theme.Over(t.FieldHover, t.Background)); text = C(t.Text); text2 = C(t.Text2);
        line = C(Theme.Over(t.Border, t.Background)); accent = C(t.Accent);
        radius = (int)Math.Clamp(t.ButtonRadius, 2, 12);
        RoundedEdges = false;
    }

    /// <summary>Reprend le thème actuel ; appelé à chaque ouverture (le thème a pu changer).</summary>
    public static void Apply(Forms.ContextMenuStrip m, Config cfg)
    {
        var t = Theme.From(Theme.SettingsLook(cfg));
        m.Renderer = new TrayRenderer(t);
        m.ShowImageMargin = false; m.ShowCheckMargin = true;
        m.Padding = new Forms.Padding(6, 8, 6, 8);
        try { m.Font = new System.Drawing.Font(t.Font.Source.Split(',')[0].Trim(), (float)(t.FontSize * .75)); } catch { }
        foreach (Forms.ToolStripItem it in m.Items) if (it is Forms.ToolStripMenuItem) it.Padding = new Forms.Padding(4, 7, 12, 7);
        int round = 2;      // DWMWA_WINDOW_CORNER_PREFERENCE = arrondi (Windows 11)
        DwmSetWindowAttribute(m.Handle, 33, ref round, 4);
    }

    protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e) => e.Graphics.Clear(bg);
    protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e) { }
    protected override void OnRenderImageMargin(Forms.ToolStripRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        int x = e.Item.Bounds.X;      // coordonnées de l'élément : on garde la même marge des deux côtés du menu
        var r = new System.Drawing.Rectangle(4, 1, e.ToolStrip!.ClientSize.Width - 2 * x - 8, e.Item.Height - 2);
        using var p = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var b = new System.Drawing.SolidBrush(hover);
        e.Graphics.FillPath(b, p);
    }

    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        // centré sur toute la hauteur de la ligne (comme le surlignage), pas dans la zone de texte calculée par Windows
        var r = new System.Drawing.Rectangle(e.TextRectangle.X, 0, e.Item.Width - e.TextRectangle.X, e.Item.Height);
        Forms.TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, r, e.Item.Enabled ? text : text2,
            Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPrefix | Forms.TextFormatFlags.NoPadding);
    }

    protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
    {
        using var f = new System.Drawing.Font("Segoe Fluent Icons", 10f);
        Forms.TextRenderer.DrawText(e.Graphics, "", f, e.ImageRectangle, accent, Forms.TextFormatFlags.HorizontalCenter | Forms.TextFormatFlags.VerticalCenter);
    }

    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new System.Drawing.Pen(line);
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }
}
