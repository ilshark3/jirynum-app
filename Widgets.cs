using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WallSwitch;

/// <summary>Un widget d'un préréglage : place et taille en unités WPF, depuis le coin haut gauche de l'écran principal.</summary>
public class WidgetDef
{
    public string Type { get; set; } = "";      // Widgets.Types
    public int Style { get; set; }              // Widgets.Styles : 0 et 1 de l'horloge restent chiffres et fleur
    public bool Auto { get; set; }              // horloge : placée toute seule dans la zone la plus calme du fond
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    // Réglages propres à ce widget ; null = ceux de Paramètres › Widgets
    public int? Palette { get; set; }
    public int? Font { get; set; }
    public int? Fill { get; set; }
    public int? Radius { get; set; }
    public int Hide { get; set; }               // Système : tuiles cachées (bit 0 processeur, 1 mémoire, 2 température, 3 disque)
    public int Side { get; set; }               // Barres : côté d'où elles partent (0 bas, 1 haut, 2 gauche, 3 droite)
    internal Rect Rect => new(X, Y, W, H);
    internal (CalmMap Map, Rect At)? Calm;      // horloge automatique : place déjà trouvée sur ce fond, gardée tant qu'elle reste libre
    internal (Rect Now, Point Home)? Styled;    // place donnée par un changement de style, et centre choisi avant : parcourir les styles ne le fait pas dériver
}

/// <summary>Widgets du bureau : une petite fenêtre transparente par widget, posée juste au-dessus du bureau et sous toutes les applications.
/// Les clics passent au travers. Écran principal seulement.</summary>
static class Widgets
{
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    delegate void WinEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEvent cb, uint pid, uint thread, uint flags);
    static readonly WinEvent switched = (_, _, _, _, _, _, _) => Sink();      // gardé ici : Windows l'appelle tant que l'application tourne
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetLong(IntPtr h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetLong(IntPtr h, int i, IntPtr v);

    internal record Kind(string Id, string Name, string Glyph, double W, double H);
    internal static readonly Kind[] Types =
    {
        new("clock", "Horloge", "", 520, 200), new("bars", "Barres musicales", "", 640, 120),
        new("date", "Date", "", 320, 120), new("system", "Système", "", 320, 230), new("media", "Lecteur", "\uE768", 560, 96), new("weather", "Météo", "\uE753", 340, 200),
    };

    /// <summary>Styles proposés par type, et la taille que prend le widget quand on en change.</summary>
    internal static readonly Dictionary<string, (string Name, double W, double H)[]> Styles = new()
    {
        ["clock"] = new[] { ("Chiffres", 520.0, 200.0), ("Fleur", 240, 240), ("Classique", 320, 120), ("Material", 320, 120), ("Badge", 320, 120), ("Pilule", 240, 80) },
        ["bars"] = new[] { ("Barres", 640.0, 120.0), ("Barres en vague", 640, 120), ("Vague", 640, 120) },
        ["date"] = new[] { ("Carte", 320.0, 120.0), ("Material", 320, 120) },
        ["system"] = new[] { ("Carte", 320.0, 230.0), ("Vague", 320, 320), ("Cercle", 320, 320), ("Courbe", 370, 270) },
        ["weather"] = new[] { ("Simple", 280.0, 100.0), ("Détaillé", 420, 120), ("Ciel", 340, 200) },
        ["media"] = new[] { ("Classique", 560.0, 96.0), ("Ambiance", 560, 96), ("Mini", 360, 64), ("Pochette", 320, 320) },
    };
    /// <summary>Donné dès le lancement : les aperçus des paramètres peuvent être dessinés avant Init.</summary>
    internal static Config Cfg { get => cfg; set => cfg = value; }
    static Config cfg = null!;
    static readonly List<(Window Win, WidgetView View)> shown = new();
    static IntPtr desk;
    static WidgetEditor? editor;
    static DispatcherTimer? clock, frames;
    static int ver;
    static long retried;
    /// <summary>Widgets activés, préréglage ou liste changés : la page des paramètres se met à jour.</summary>
    public static event Action? Changed;
    public static bool Active => shown.Count > 0 || editor != null;

    public static void Init(Config c)
    {
        cfg = c;
        Core.WallpaperChanged += () => Application.Current.Dispatcher.BeginInvoke(Sync);
        Media.Changed += () => { if (clock is { IsEnabled: true }) Second(); };      // aussi l'animation : la vague part et s'arrête avec la musique
        Weather.Changed += () => { foreach (var x in Views) x.Second(); };
        SetWinEventHook(3, 3, IntPtr.Zero, switched, 0, 0, 0);      // autre fenêtre au premier plan : fin de Win+D, le bureau redescend sans les widgets
        Sync();
    }

    /// <summary>Préréglage en cours ; le premier est créé s'il n'y en a aucun.</summary>
    public static List<WidgetDef> Current(Config c)
    {
        if (c.WidgetPresets.Count == 0)
        {
            var a = Area;
            c.WidgetPresets[L.T("Essentiel")] = new()
            {
                new() { Type = "clock", Auto = true, W = 520, H = 200, X = a.X + (a.Width - 520) / 2, Y = a.Y + a.Height * .2 },
                new() { Type = "bars", W = 640, H = 120, X = a.X + (a.Width - 640) / 2, Y = a.Bottom - 160 },
                new() { Type = "date", W = 320, H = 120, X = a.Right - 360, Y = a.Y + 40 },
                new() { Type = "system", W = 320, H = 230, X = a.Right - 360, Y = a.Y + 176 },
            };
        }
        if (!c.WidgetPresets.ContainsKey(c.WidgetPreset)) c.WidgetPreset = c.WidgetPresets.Keys.OrderBy(k => k).First();
        return c.WidgetPresets[c.WidgetPreset];
    }
    internal static Rect Area => SystemParameters.WorkArea;      // l'écran principal sans la barre des tâches
    internal static Rect Clamp(Rect r)
    {
        var a = Area; double w = Math.Min(r.Width, a.Width), h = Math.Min(r.Height, a.Height);
        return new(Math.Clamp(r.X, a.X, a.Right - w), Math.Clamp(r.Y, a.Y, a.Bottom - h), w, h);
    }

    internal static void Save() { try { cfg.Save(); } catch (Exception ex) { Log.Ex("Widgets", ex); } }

    /// <summary>Ouvre l'éditeur ; à sa fermeture les widgets s'affichent, puisqu'on vient de les placer.</summary>
    public static void Edit()
    {
        if (editor != null) { editor.Activate(); return; }
        Current(cfg);
        CloseAll();
        editor = new WidgetEditor(cfg);
        editor.Closed += (_, _) => { editor = null; cfg.WidgetsOn = true; Save(); Sync(); };
        Timers();
        editor.Show(); editor.Activate();
    }

    internal static int FitPos(Config c, string? path) => Walls.Fits[Math.Clamp(c.FitOf(path), 0, Walls.Fits.Length - 1)].Pos;

    /// <summary>Change le style d'un widget : il prend la forme de ce style, centré sur sa place, ou juste à côté si un autre widget s'y trouve.</summary>
    public static void SetStyle(WidgetDef d, int s)
    {
        if (!Styles.TryGetValue(d.Type, out var styles) || s < 0 || s >= styles.Length || s == d.Style) return;
        var (_, w0, h0) = styles[Math.Clamp(d.Style, 0, styles.Length - 1)]; var (_, w, h) = styles[s];      // chaque style a sa forme : la fleur est ronde, la pilule basse
        if ((w0, h0) == (w, h)) (w, h) = (d.W, d.H);      // même forme : la taille choisie reste
        else { double k = Math.Max(1, Math.Min(d.W / w0, d.H / h0)); w = Math.Round(w * k); h = Math.Round(h * k); }      // agrandi : il le reste
        d.Style = s; var here = d.Rect;
        var c = d.Styled is { } was && was.Now == d.Rect ? was.Home : new Point(d.X + d.W / 2, d.Y + d.H / 2);
        var r = Free(Clamp(new Rect(c.X - w / 2, c.Y - h / 2, w, h)), Current(cfg).Where(o => o != d).Select(o => o.Auto && o.Calm is { } k ? k.At : Clamp(o.Rect)).Where(b => Rect.Intersect(b, here) is not { Width: > 0, Height: > 0 }).ToList());      // déjà superposés à la main : c'est voulu (bord à bord ne compte pas)
        d.X = r.X; d.Y = r.Y; d.W = r.Width; d.H = r.Height; d.Styled = (d.Rect, c);
    }
    /// <summary>Barres : passe au bord suivant de l'écran (bas, gauche, haut, droite), collées à lui, en gardant leur épaisseur et la même part de la longueur.</summary>
    public static void Turn(WidgetDef d)
    {
        var a = Area; bool flat = d.Side < 2;
        double thick = flat ? d.H : d.W, len = flat ? d.W / a.Width : d.H / a.Height, at = flat ? (d.X - a.X) / a.Width : (d.Y - a.Y) / a.Height;
        d.Side = d.Side switch { 0 => 2, 2 => 1, 1 => 3, _ => 0 };
        (d.W, d.H) = d.Side < 2 ? (Math.Round(len * a.Width), thick) : (thick, Math.Round(len * a.Height));
        d.X = d.Side switch { 2 => a.X, 3 => a.Right - d.W, _ => a.X + at * a.Width };
        d.Y = d.Side switch { 0 => a.Bottom - d.H, 1 => a.Y, _ => a.Y + at * a.Height };
        var r = Clamp(d.Rect); (d.X, d.Y, d.W, d.H) = (r.X, r.Y, r.Width, r.Height);
    }
    /// <summary>La place libre la plus proche : celle demandée, ou contre un voisin ou un bord ; celle demandée s'il n'y en a aucune.</summary>
    internal static Rect Free(Rect r, List<Rect> busy)
    {
        const double gap = 16; var a = Area;
        bool Ok(Rect q) => a.Contains(q) && !busy.Any(b => q.X < b.Right && b.X < q.Right && q.Y < b.Bottom && b.Y < q.Bottom);
        if (Ok(r)) return r;
        var xs = busy.SelectMany(b => new[] { b.X - gap - r.Width, b.Right + gap }).Append(r.X).Append(a.X).Append(a.Right - r.Width);
        var ys = busy.SelectMany(b => new[] { b.Y - gap - r.Height, b.Bottom + gap }).Append(r.Y).Append(a.Y).Append(a.Bottom - r.Height).ToList();
        return xs.SelectMany(x => ys.Select(y => new Rect(x, y, r.Width, r.Height))).Where(Ok).OrderBy(q => (q.X - r.X) * (q.X - r.X) + (q.Y - r.Y) * (q.Y - r.Y)).Append(r).First();
    }

    /// <summary>Met le bureau en accord avec les réglages : fenêtres créées, déplacées, repeintes ou fermées, icônes cachées ou rendues.</summary>

    public static async void Sync()
    {
        int v = ++ver;
        try
        {
            Changed?.Invoke();
            if (editor != null) { editor.Repaint(); return; }
            if (!cfg.WidgetsOn) { CloseAll(); Icons(false); Timers(); return; }
            var defs = Current(cfg).ToList();
            var path = Theme.WallpaperPath(); int pos = FitPos(cfg, path);
            var map = await Task.Run(() => CalmMap.Load(path, pos));
            if (v != ver || editor != null) return;
            var d = FindWindow("Progman", null);
            if (d == IntPtr.Zero) { Timers(); return; }      // Explorateur pas encore prêt : la minuterie réessaie
            if (d != desk || shown.Count != defs.Count || shown.Where((s, i) => s.View.Def != defs[i]).Any()) CloseAll();      // mêmes widgets : les fenêtres restent
            desk = d;
            var theme = Theme.From(Theme.SettingsLook(cfg));
            bool create = shown.Count == 0;
            for (int i = 0; i < defs.Count; i++)
            {
                var r = Place(defs[i], defs, map);
                if (create) shown.Add(Open(defs[i]));
                var (win, view) = shown[i];
                view.Paint(theme, map?.Mean(r) ?? 0, r);
                if (!create && (win.Width != r.Width || win.Height != r.Height))      // autre taille : posée d'un coup, glisser la ferait passer sur ses voisins
                {
                    win.BeginAnimation(Window.LeftProperty, null); win.BeginAnimation(Window.TopProperty, null);
                    win.Left = r.X; win.Top = r.Y;
                }
                win.Width = r.Width; win.Height = r.Height;
                if (create) { win.Left = r.X; win.Top = r.Y; if (Motion.On) Motion.Run(view, UIElement.OpacityProperty, 0, 1, Motion.Slow); continue; }
                if (win.Left != r.X) Motion.Run(win, Window.LeftProperty, win.Left, r.X, Motion.Slow, null, Motion.Flow);      // nouveau fond : l'horloge glisse vers sa nouvelle place
                if (win.Top != r.Y) Motion.Run(win, Window.TopProperty, win.Top, r.Y, Motion.Slow, null, Motion.Flow);
            }
            Icons(true);
            Timers();
        }
        catch (Exception ex) { Log.Ex("Widgets du bureau", ex); }
    }

    /// <summary>Place réelle d'un widget : la sienne, ou la zone la plus calme du fond pour l'horloge automatique.</summary>
    internal static Rect Place(WidgetDef d, List<WidgetDef> all, CalmMap? map)
    {
        if (!d.Auto || map == null) return Clamp(d.Rect);
        var busy = all.Where(o => o != d).Select(o => Clamp(o.Rect)).ToList();
        if (d.Calm is { } k && k.Map == map && k.At.Size == new Size(d.W, d.H) && Area.Contains(k.At) && !busy.Any(b => b.IntersectsWith(k.At))) return k.At;
        if (map.Calmest(d.W, d.H, busy) is not { } r) return Clamp(d.Rect);
        d.Calm = (map, r); return r;
    }

    static (Window, WidgetView) Open(WidgetDef d)
    {
        var view = new WidgetView(d) { Live = d.Type == "media", Desk = true };
        // Montée hors de l'écran : Show() la met d'abord au-dessus des applis, elle ne doit jamais y être vue
        var w = new Window { Title = "Jirynum – Widget", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Focusable = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, Width = d.W, Height = d.H, Content = view };
        var h = new WindowInteropHelper(w).EnsureHandle();
        SetLong(h, -20, (IntPtr)(GetLong(h, -20).ToInt64() | 0x80L | (d.Type == "media" ? 0L : 0x20L) | 0x8000000L));      // outil (pas dans Alt+Tab), clics vers le bureau (sauf les boutons du lecteur), jamais active
        SetLong(h, -8, desk);      // propriétaire = bureau : toujours juste au-dessus de lui, même quand on clique dessus
        w.Show();
        SetWindowPos(h, new IntPtr(1), 0, 0, 0, 0, 0x13);      // sous toutes les applications
        HwndSource.FromHwnd(h).AddHook(Stay);
        return (w, view);
    }

    // Windows remonte les fenêtres du bureau avec lui (clic dessus, Win+D), puis lui seul redescend : les widgets restaient devant les applis
    static IntPtr Stay(IntPtr h, int m, IntPtr wp, IntPtr lp, ref bool handled)
    {
        int at = 2 * IntPtr.Size + 16;      // WINDOWPOS.flags
        if (m == 0x46 && Marshal.ReadInt32(lp, at) is var f && (f & 4) == 0)      // WM_WINDOWPOSCHANGING qui change le rang : refusé
        {
            Marshal.WriteInt32(lp, at, f | 4);
            Application.Current?.Dispatcher.BeginInvoke(Sink);
        }
        return IntPtr.Zero;
    }

    /// <summary>Remet les widgets juste au-dessus du bureau, où qu'il soit : sous toutes les applications, ou devant elles pendant Win+D.</summary>
    static void Sink()
    {
        if (shown.Count == 0) return;
        var ours = shown.Select(s => new WindowInteropHelper(s.Win).Handle).ToList();
        IntPtr over = IntPtr.Zero; int placed = 0, n = 0;      // première fenêtre étrangère au-dessus du bureau, et widgets déjà entre les deux
        for (var h = GetWindow(desk, 3); h != IntPtr.Zero && n++ < 5000; h = GetWindow(h, 3))      // du bas vers le haut
            if (Live.Backdrop(h)) { over = IntPtr.Zero; placed = 0; }
            else if (over == IntPtr.Zero) { if (ours.Contains(h)) placed++; else over = h; }
        if (placed == ours.Count) return;
        if ((GetLong(over, -20).ToInt64() & 8) != 0) over = IntPtr.Zero;      // seulement des fenêtres « toujours visibles » au-dessus : en tête des autres, sans le devenir
        for (int i = ours.Count - 1; i >= 0; i--) SetWindowPos(ours[i], over, 0, 0, 0, 0, 0x613);      // ni activées, ni le bureau déplacé avec elles, ni refusé par Stay
    }

    static void CloseAll() { foreach (var (w, _) in shown) try { w.Close(); } catch { } shown.Clear(); }

    /// <summary>Fermeture de l'application : les icônes du bureau reviennent.</summary>
    public static void Stop() { ver++; clock?.Stop(); frames?.Stop(); Audio.Stop(); Media.Stop(); CloseAll(); Icons(false); }

    // ---------- Icônes du bureau ----------
    static void Icons(bool hide)
    {
        if (!hide) { if (RestoreIcons(cfg)) Save(); return; }
        var list = Live.IconList();
        if (list == IntPtr.Zero || !IsWindowVisible(list)) return;      // déjà cachées (par nous, ou par l'utilisateur dans Windows)
        if (!cfg.WidgetIconsHidden) { cfg.WidgetIconsHidden = true; Save(); }      // retenu sur le disque avant : même après un arrêt brutal, on sait qu'il faut les rendre
        ShowWindow(list, 0);
    }
    /// <summary>Rend les icônes si c'est nous qui les avons cachées (sauf si Windows est réglé pour ne pas les montrer).</summary>
    public static bool RestoreIcons(Config c)
    {
        if (!c.WidgetIconsHidden) return false;
        var list = Live.IconList();
        if (list != IntPtr.Zero && Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideIcons", 0) is not 1) ShowWindow(list, 5);
        c.WidgetIconsHidden = false;
        return true;
    }

    // ---------- Minuteries : une par seconde (heure, processeur, surveillance), une par image pour les barres ----------
    static IEnumerable<WidgetView> Views => editor != null ? editor.Views : shown.Select(s => s.View);
    static void Timers()
    {
        if (!cfg.WidgetsOn && editor == null) { clock?.Stop(); frames?.Stop(); Sync60(false); Audio.Stop(); Media.Stop(); return; }
        if (clock == null)
        {
            clock = new DispatcherTimer(); clock.Tick += (_, _) => Second();
            frames = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            frames.Tick += (_, _) => { if (!synced) Step(); };
        }
        Second();
    }
    static bool synced; static long stepped;
    static void Step() { bool play = false; foreach (var x in Views) play |= x.Frame(); Sync60(play); }
    /// <summary>Tant que des barres bougent, une image sur l'affichage de l'écran (60 par seconde, régulières) ; la minuterie seule en saute une sur trois.</summary>
    static void Sync60(bool on)
    {
        if (on == synced) return;
        synced = on;
        if (on) CompositionTarget.Rendering += OnScreen; else CompositionTarget.Rendering -= OnScreen;
    }
    static void OnScreen(object? s, EventArgs e)
    {
        long n = System.Diagnostics.Stopwatch.GetTimestamp();
        if ((n - stepped) * 1000.0 / System.Diagnostics.Stopwatch.Frequency < (Overlay.Shown ? 28 : 11)) return;      // écran à 144 Hz et plus : une image sur deux ou trois ; galerie ouverte : 30 par seconde, elle reste fluide
        stepped = n; Step();
    }
    static void Second()
    {
        clock!.Interval = TimeSpan.FromMilliseconds(1005 - DateTime.Now.Millisecond); clock.Start();      // calé sur le changement de seconde
        if (editor == null && !IsWindow(desk))      // Explorateur redémarré : ses fenêtres ont emporté les nôtres
        {
            CloseAll();
            if (Environment.TickCount64 - retried > 3000) { retried = Environment.TickCount64; Sync(); }
            return;
        }
        Sink();
        bool hidden = editor == null && !Overlay.Shown && (Live.DesktopHidden() || Rotation.Fullscreen());      // bureau caché ou jeu en plein écran : tout se repose
        bool bars = !hidden && Views.Any(x => x.Def.Type == "bars");
        if (!hidden) foreach (var x in Views) x.Tint();
        if (bars) Audio.Start(); else Audio.Stop();
        if (bars || !hidden && Motion.On && Views.Any(x => x.Def.Type == "system" || x.Waves || x.Fading || x.Falls)) frames!.Start(); else { frames!.Stop(); Sync60(false); }
        if (hidden)      // les barres se posent au lieu de rester figées en l'air, et le retour au bureau est vu tout de suite
        {
            foreach (var x in Views) if (x.Def.Type == "bars") x.Frame();
            clock.Interval = TimeSpan.FromMilliseconds(250);
        }
        if (Views.Any(x => x.Def.Type == "media" || cfg.WidgetCover && x.Def.Type == "bars")) Media.Start(); else Media.Stop();
        if (Views.Any(x => x.Def.Type == "weather")) Weather.Tick(cfg);
        if (!hidden) foreach (var x in Views) x.Second();
    }
}

/// <summary>Luminosité du fond d'écran en petit, tel qu'il est affiché : sert à trouver la zone la plus calme et à choisir une encre claire ou foncée.</summary>
sealed class CalmMap
{
    readonly int w, h; readonly double[] s, s2;      // sommes cumulées (valeurs et carrés) : moyenne et variance d'une zone en quatre lectures
    readonly double sw = SystemParameters.PrimaryScreenWidth, sh = SystemParameters.PrimaryScreenHeight;

    internal CalmMap(byte[] gray, int w, int h)
    {
        this.w = w; this.h = h; s = new double[(w + 1) * (h + 1)]; s2 = new double[s.Length];
        for (int y = 0; y < h; y++)
        {
            double a = 0, b = 0;
            for (int x = 0; x < w; x++)
            {
                double v = gray[y * w + x] / 255.0; a += v; b += v * v;
                int i = (y + 1) * (w + 1) + x + 1;
                s[i] = s[i - w - 1] + a; s2[i] = s2[i - w - 1] + b;
            }
        }
    }

    static (string, int, DateTime, double, double, CalmMap)? last;      // même fond : la même carte, sans relire l'image
    public static CalmMap? Load(string? path, int pos)
    {
        if (path == null) return null;
        try
        {
            var (at, pw, ph) = (System.IO.File.GetLastWriteTimeUtc(path), SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            lock (typeof(CalmMap))
            {
                if (last is { } l && (l.Item1, l.Item2, l.Item3, l.Item4, l.Item5) == (path, pos, at, pw, ph)) return l.Item6;
                var map = Read(path, pos); last = (path, pos, at, pw, ph, map); return map;
            }
        }
        catch (Exception ex) { Log.Ex("Widgets : lecture du fond", ex); return null; }
    }
    static CalmMap Read(string path, int pos)
    {
            var img = Core.Load(path, 400);
            int w = 320, h = (int)Math.Round(w * SystemParameters.PrimaryScreenHeight / SystemParameters.PrimaryScreenWidth);
            double kx = w / (double)img.PixelWidth, ky = h / (double)img.PixelHeight;
            if (pos != 2) kx = ky = pos == 3 ? Math.Min(kx, ky) : Math.Max(kx, ky);      // ajusté : bandes noires ; étiré : déformé ; sinon remplit l'écran
            double iw = img.PixelWidth * kx, ih = img.PixelHeight * ky;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) { dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h)); dc.DrawImage(img, new Rect((w - iw) / 2, (h - ih) / 2, iw, ih)); }
            var rt = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rt.Render(dv);
            var g = new byte[w * h]; new FormatConvertedBitmap(rt, PixelFormats.Gray8, null, 0).CopyPixels(g, w, 0);
            return new CalmMap(g, w, h);
    }

    double Sum(double[] a, int x0, int y0, int x1, int y1) => a[y1 * (w + 1) + x1] - a[y0 * (w + 1) + x1] - a[y1 * (w + 1) + x0] + a[y0 * (w + 1) + x0];
    /// <summary>Luminosité moyenne de la zone (0 noir, 1 blanc).</summary>
    public double Mean(Rect r)
    {
        int x0 = Math.Clamp((int)(r.X / sw * w), 0, w - 1), y0 = Math.Clamp((int)(r.Y / sh * h), 0, h - 1), x1 = Math.Clamp((int)(r.Right / sw * w), x0 + 1, w), y1 = Math.Clamp((int)(r.Bottom / sh * h), y0 + 1, h);
        return Sum(s, x0, y0, x1, y1) / ((x1 - x0) * (y1 - y0));
    }
    /// <summary>Zone de cette taille la plus unie du fond, à distance des bords et des autres widgets ; null s'il n'y a pas la place.</summary>
    public Rect? Calmest(double rw, double rh, List<Rect> busy)
    {
        var a = Widgets.Area; const double pad = 40;
        double kx = sw / w, ky = sh / h, best = double.MaxValue; Rect? res = null;
        int cw = Math.Max(1, (int)(rw / kx)), ch = Math.Max(1, (int)(rh / ky));
        for (int y = (int)Math.Ceiling((a.Y + pad) / ky); y * ky + rh <= a.Bottom - pad && y + ch <= h; y += 2)
            for (int x = (int)Math.Ceiling((a.X + pad) / kx); x * kx + rw <= a.Right - pad && x + cw <= w; x += 2)
            {
                double n = cw * ch, m = Sum(s, x, y, x + cw, y + ch) / n, v = Sum(s2, x, y, x + cw, y + ch) / n - m * m;
                if (v >= best - 1e-6) continue;
                var r = new Rect(Math.Round(x * kx), Math.Round(y * ky), rw, rh);
                if (busy.Any(b => b.IntersectsWith(r))) continue;
                best = v; res = r;
            }
        return res;
    }
}

/// <summary>Dessin d'un widget, le même sur le bureau et dans l'éditeur. Les widgets posés à même le fond (chiffres, barres) prennent une encre
/// claire ou foncée selon ce fond ; les autres ont une carte aux couleurs du thème.</summary>
sealed class WidgetView : FrameworkElement
{
    public readonly WidgetDef Def;
    Theme? t;
    WidgetColors p = WidgetColors.Of(1, Colors.White);
    Brush panel = Brushes.Black, text = Brushes.White, text2 = Brushes.Gray, accent = Brushes.White, ink = Brushes.White, track = Brushes.Gray,
        mauve = Brushes.White, teal = Brushes.White, peach = Brushes.White, sep = Brushes.Gray, onAccent = Brushes.Black,
        onText = Brushes.White, onText2 = Brushes.Gray, onBlue = Brushes.White;      // par-dessus une pochette, toujours assombrie : jamais l'encre du fond d'écran
    FontFamily face = new("Consolas");
    static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    double fill = 1, corner = 10;
    TextAlignment align = TextAlignment.Center;
    string seen = "";
    bool light, bare;
    object? drawnAs;
    bool flat;      // barres déjà dessinées à plat : rien à refaire tant que rien ne joue
    /// <summary>Sur le bureau : les boutons du lecteur répondent aux clics (pas dans l'éditeur ni les aperçus).</summary>
    public bool Live { get => live; init { live = value; if (value) Cursor = System.Windows.Input.Cursors.Hand; } }
    readonly bool live;
    /// <summary>Sur le bureau : contre un bord, les barres disparaissent quand rien ne joue (l'éditeur et les aperçus les montrent toujours).</summary>
    public bool Desk { get; init; }
    bool wall;
    Rect prevR, playR, nextR;

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!live) return;
        Press(e.GetPosition(this)); e.Handled = true;
    }
    bool OnLine(Point q) => !lineAt.IsEmpty && lineAt.Width > 8 && q.X >= lineAt.X - 4 && q.X <= lineAt.Right + 4 && Math.Abs(q.Y - lineAt.Y - lineAt.Height / 2) <= Math.Max(8, lineAt.Height / 2);

    [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
    int wheel;
    /// <summary>Molette sur le lecteur : le volume, par les touches de volume de Windows (son indicateur s'affiche).</summary>
    protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
    {
        if (!live) return;
        e.Handled = true; wheel += e.Delta;
        for (; Math.Abs(wheel) >= 120; wheel -= 120 * Math.Sign(wheel)) { byte k = (byte)(wheel > 0 ? 0xAF : 0xAE); keybd_event(k, 0, 0, IntPtr.Zero); keybd_event(k, 0, 2, IntPtr.Zero); }
    }
    /// <summary>Bouton du lecteur, ou endroit de la progression, sous ce point.</summary>
    internal void Press(Point q) { if (prevR.Contains(q)) Media.Previous(); else if (nextR.Contains(q)) Media.Next(); else if (OnLine(q)) Media.Seek((q.X - lineAt.X) / lineAt.Width); else if (playR.Contains(q)) Media.Toggle(); }

    public WidgetView(WidgetDef d) { Def = d; AutomationProperties.SetName(this, L.T(Widgets.Types.FirstOrDefault(k => k.Id == d.Type)?.Name ?? d.Type)); }

    static Brush B(Color c, double a = 1) { var b = new SolidColorBrush(c) { Opacity = a }; b.Freeze(); return b; }
    // Barres et lecteur : la couleur de la pochette, en fondu d'un morceau à l'autre
    Color goal, shade, before; long tintAt; double lastMean; Rect lastAt;
    public bool Fading => shade != goal;
    Color Goal(Theme x) => Widgets.Cfg.WidgetCover && Def.Type is "bars" or "media" && (Def.Palette ?? Widgets.Cfg.WidgetPalette) == 0 && Media.Tint is { } c ? c : x.Accent;
    Color Fade(Color g)
    {
        long n = Environment.TickCount64;
        if (t == null || !Motion.On || Def.Type is not ("bars" or "media")) return goal = shade = g;
        if (g != goal) { before = shade; goal = g; tintAt = n; }
        double f = Math.Min(1, (n - tintAt) / 700.0); f = f * f * (3 - 2 * f);
        byte L(byte a, byte b) => (byte)Math.Round(a + (b - a) * f);
        return shade = f >= 1 ? goal : Color.FromRgb(L(before.R, goal.R), L(before.G, goal.G), L(before.B, goal.B));
    }
    public void Tint() { if (t != null && (Fading || Goal(t) != goal)) Paint(t, lastMean, lastAt); }

    public void Paint(Theme theme, double mean, Rect r)
    {
        var cf = Widgets.Cfg; (lastMean, lastAt) = (mean, r); var tone = Fade(Goal(theme));
        double c = r.X + r.Width / 2, w = SystemParameters.PrimaryScreenWidth;
        var side = c < w / 3 ? TextAlignment.Left : c > w * 2 / 3 ? TextAlignment.Right : TextAlignment.Center;      // près d'un bord, l'heure s'y aligne

        var a = Widgets.Area;
        wall = Desk && Math.Abs(Def.Side switch { 1 => r.Y - a.Y, 2 => r.X - a.X, 3 => r.Right - a.Right, _ => r.Bottom - a.Bottom }) < 2;
        var now = (tone, theme.Font.Source, mean < .5, side, (Def.Style, Def.Hide, Def.Side, wall), (Def.Palette ?? cf.WidgetPalette, Def.Fill ?? cf.WidgetFill, Def.Radius ?? cf.WidgetRadius, Def.Font ?? cf.WidgetFont));
        if (t != null && now.Equals(drawnAs)) return;      // rien n'a changé pour lui : il n'est pas redessiné
        drawnAs = now; t = theme; align = side;
        p = WidgetColors.Of(Def.Palette ?? cf.WidgetPalette, tone);
        fill = Math.Clamp(Def.Fill ?? cf.WidgetFill, 0, 100) / 100.0; corner = Math.Clamp(Def.Radius ?? cf.WidgetRadius, 0, 24);
        face = (Def.Font ?? cf.WidgetFont) == 1 ? new FontFamily(t.Font.Source.Replace("Variable Text", "Variable Display")) : new FontFamily("Cascadia Mono, Consolas");
        light = mean < .5; bare = fill < .3;      // presque sans fond : le texte prend l'encre du fond d'écran pour rester lisible
        panel = B(p.Surface0, fill); text = B(bare ? Theme.Ink(p.Text, light) : p.Text); text2 = B(bare ? Theme.Ink(p.Sub, light) : p.Sub);
        Color K(Color x) => bare ? Theme.Ink(x, light) : x;
        accent = B(K(p.Blue)); track = B(p.Surface1); mauve = B(K(p.Mauve)); teal = B(K(p.Teal)); peach = B(K(p.Peach)); sep = B(p.Surface2, .7); onAccent = B(p.Base);
        ink = B(Theme.Ink(tone, light)); onText = B(p.Text); onText2 = B(p.Sub); onBlue = B(p.Blue);
        Mix(); flat = false; InvalidateVisual();
    }

    /// <summary>Vrai tant que des barres bougent.</summary>
    public bool Frame()
    {
        if (Def.Type == "system") { if (Motion.On) Flow(); return false; }
        if (Def.Type is "bars" or "media") Tint();
        if (Def.Type == "weather") { if (Falls) Fall(); return false; }
        if (Def.Type == "media") { if (Motion.On && Waves) Ripple(); return false; }
        if (Def.Type != "bars") return false;
        bool still = Audio.Levels.All(v => v < .01f);
        if (still && flat) return false;
        flat = still; InvalidateVisual();
        return !still;
    }
    public void Second()
    {
        var n = DateTime.Now; Tint();
        if (Def.Type == "system") { Usage.Read(); Feed(); }
        var now = Def.Type switch { "clock" => n.ToString(Def.Style == 1 ? "HHmmss" : "yyyyMMddHHmm"), "date" => n.ToString("yyyyMMdd"), "system" => string.Join("/", Usage.Values.Take(4)) + (Def.Style == 3 ? "/" + Usage.At : ""), "media" => Media.Title + "|" + Media.Artist + "|" + Media.Playing + "|" + Media.Cover?.GetHashCode() + "|" + (int)Media.Position.TotalSeconds, "weather" => Weather.Temp + "|" + Weather.Code + "|" + Weather.Day + "|" + Weather.At + "|" + Widgets.Cfg.WeatherPlace, _ => "" };
        if (now == seen) return;
        seen = now; InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (t == null || w < 8 || h < 8) return;
        lineAt = Rect.Empty;
        switch (Def.Type, Def.Style)
        {
            case ("clock", 1): Flower(dc, w, h); break;
            case ("clock", 2): Carded(dc, w, h, 2, Classic); break;
            case ("clock", 3): Carded(dc, w, h, w < h * 1.2 ? 0 : 2, Material); break;
            case ("clock", 4): Carded(dc, w, h, 2, Badge); break;
            case ("clock", 5): Carded(dc, w, h, 2, PillClock, B(p.Blue)); break;
            case ("clock", _): Digits(dc, w, h); break;
            case ("bars", _):      // toujours dessinées partant du bas, puis tournées vers leur côté (graves en bas quand elles sont debout)
                if (wall && flat) break;      // rien ne joue
                bool up = Def.Side >= 2;
                dc.PushTransform(new MatrixTransform(Def.Side switch { 1 => new Matrix(1, 0, 0, -1, 0, h), 2 => new Matrix(0, -1, -1, 0, w, h), 3 => new Matrix(0, -1, 1, 0, 0, h), _ => Matrix.Identity }));
                if (Def.Style == 2) Wave(dc, up ? h : w, up ? w : h); else Bars(dc, up ? h : w, up ? w : h, Def.Style == 1);
                dc.Pop(); break;
            case ("date", 1): Carded(dc, w, h, w < h * 1.5 ? 0 : 2.2, DayMaterial); break;
            case ("date", _): Carded(dc, w, h, w < h * 1.5 ? 0 : 2.2, Day); break;
            case ("weather", 2): SkyCard(dc, w, h); break;
            case ("weather", _): Carded(dc, w, h, 2, Forecast); break;
            case ("media", 2): MediaMini(dc, w, h); break;
            case ("media", 3): MediaCover(dc, w, h); break;
            case ("media", _): MediaRow(dc, w, h, Def.Style == 1); break;
            case ("system", _): Tiles(dc, w, h); break;
        }
    }

    /// <summary>Rectangle jamais négatif : un widget très étroit perd un texte au lieu de ne plus se dessiner.</summary>
    static Rect Box(double x, double y, double w, double h) => new(x, y, Math.Max(0, w), Math.Max(0, h));
    static Rect Box(Point a, Point b) => new(a, b);
    static CultureInfo Lang => CultureInfo.GetCultureInfo(L.En ? "en-US" : "fr-FR");
    /// <summary>Texte aussi grand que possible dans « box », centré en hauteur sur ses capitales.</summary>
    void Write(DrawingContext dc, string s, Rect box, Brush b, FontWeight weight, TextAlignment al = TextAlignment.Center, FontFamily? fam = null)
    {
        if (box.Width <= 0 || box.Height <= 0) return;
        var tf = new Typeface(fam ?? face, FontStyles.Normal, weight, FontStretches.Normal);
        FormattedText F(string x) => new(x, Lang, FlowDirection.LeftToRight, tf, 100, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var f = F(s); var real = f.BuildGeometry(new Point()).Bounds;      // place réelle des lettres, sans les marges de la police
        if (real.IsEmpty) return;
        double cap = f.Baseline - F("0").BuildGeometry(new Point()).Bounds.Top, k = Math.Min(box.Width / real.Width, box.Height / cap);
        double x = al == TextAlignment.Left ? box.X : al == TextAlignment.Right ? box.Right - real.Width * k : box.X + (box.Width - real.Width * k) / 2;
        f.SetFontSize(100 * k);
        dc.DrawText(f, new Point(x - real.X * k, box.Y + (box.Height + cap * k) / 2 - f.Baseline));
    }
    /// <summary>Fond arrondi : l'arrondi réglé vaut pour une pilule de 30 de haut, comme dans Serpantinum, et grandit avec le widget.</summary>
    void Card(DrawingContext dc, double w, double h, Brush? b = null)
    {
        if (b == null && fill <= 0) return;
        double k = Math.Min(Math.Min(w, h) / 2, corner / 30 * Math.Min(w, h));
        dc.DrawRoundedRectangle(b ?? panel, null, Box(0, 0, w, h), k, k);
    }

    /// <summary>Carte, puis son contenu ; trop étroite pour sa hauteur (moins de « ratio »), le contenu garde ses proportions au milieu au lieu de déborder ou de disparaître.</summary>
    void Carded(DrawingContext dc, double w, double h, double ratio, Action<DrawingContext, double, double> draw, Brush? back = null)
    {
        Card(dc, w, h, back);
        double tall = ratio > 0 ? Math.Min(h, w / ratio) : h;
        dc.PushTransform(new TranslateTransform(0, (h - tall) / 2)); draw(dc, w, tall); dc.Pop();
    }
    /// <summary>Date sur une carte carrée ou debout : le jour en grand, le reste dessous.</summary>
    void DayStack(DrawingContext dc, double w, double h, string name, string month, Brush day, Brush a, Brush b, FontFamily? fam)
    {
        double m = w * .16, z = Math.Min(h, w * 1.2), y = (h - z) / 2;
        Write(dc, DateTime.Now.Day.ToString(), Box(m, y + z * .16, w - 2 * m, z * .36), day, FontWeights.Bold, TextAlignment.Center, fam);
        Write(dc, name, Box(m, y + z * .6, w - 2 * m, z * .1), a, FontWeights.Bold, TextAlignment.Center, fam);
        Write(dc, month, Box(m, y + z * .75, w - 2 * m, z * .09), b, FontWeights.Bold, TextAlignment.Center, fam);
    }

    void Digits(DrawingContext dc, double w, double h)
    {
        var n = DateTime.Now;
        Write(dc, n.ToString("HH:mm"), Box(0, h * .1, w, h * .8), ink, FontWeights.SemiBold, align);
    }

    void Flower(DrawingContext dc, double w, double h)
    {
        double r = Math.Min(w, h) / 2; var c = new Point(w / 2, h / 2);
        var g = new StreamGeometry();
        using (var x = g.Open())
            for (int i = 0; i < 240; i++)
            {
                double a = i * Math.PI / 120, d = r * (.955 + .04 * Math.Cos(12 * a)); var p = new Point(c.X + d * Math.Sin(a), c.Y - d * Math.Cos(a));
                if (i == 0) x.BeginFigure(p, true, true); else x.LineTo(p, true, true);
            }
        g.Freeze(); dc.DrawGeometry(panel, null, g);
        var n = DateTime.Now;
        Point At(double turn, double d) => new(c.X + d * r * Math.Sin(turn * 2 * Math.PI), c.Y - d * r * Math.Cos(turn * 2 * Math.PI));
        void Hand(double turn, double len, Brush b) => dc.DrawLine(new Pen(b, r * .13) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, c, At(turn, len));
        Hand((n.Hour % 12 + n.Minute / 60.0) / 12, .4, text);
        Hand((n.Minute + n.Second / 60.0) / 60, .62, accent);
        dc.DrawEllipse(text2, null, At(n.Second / 60.0, .8), r * .045, r * .045);
    }

    void Bars(DrawingContext dc, double w, double h, bool swell)
    {
        var l = Audio.Levels;
        int n = Math.Max(8, (int)(w / 12)); double step = w / n, bw = step * .6; var s = swell ? Swell(l, n) : null;
        for (int i = 0; i < n; i++)
        {
            double v = s?[i] ?? Sample(l, i, n), bh = Math.Max(bw, v * h);      // silence : une rangée de points
            if (wall)      // elles sortent du bord : leur pied arrondi reste caché derrière lui
            {
                if ((bh = v * h) < .5) continue;
                double r = Math.Min(bw, bh) / 2; var g = new StreamGeometry(); double x0 = i * step + (step - bw) / 2;
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(x0, h), true, true); c.LineTo(new Point(x0, h - bh + r), true, false);
                    c.ArcTo(new Point(x0 + bw, h - bh + r), new Size(bw / 2, r), 0, false, SweepDirection.Clockwise, true, false); c.LineTo(new Point(x0 + bw, h), true, false);
                }
                g.Freeze(); dc.DrawGeometry(ink, null, g); continue;
            }
            dc.DrawRoundedRectangle(ink, null, Box(i * step + (step - bw) / 2, h - bh, bw, bh), bw / 2, bw / 2);
        }
    }

    void Day(DrawingContext dc, double w, double h)
    {
        var n = DateTime.Now;
        if (w < h * 1.5) { DayStack(dc, w, h, n.ToString("dddd", Lang), n.ToString("MMMM yyyy", Lang), accent, text, text2, null); return; }
        double p = Math.Min(w, h) * .24, left = w * .34;
        Write(dc, n.Day.ToString(), Box(p, p, left - p, h - 2 * p), accent, FontWeights.SemiBold);
        var r = Box(left + p * .7, p, Math.Max(1, w - left - p * 1.7), h - 2 * p);
        Write(dc, n.ToString("dddd", Lang), Box(r.X, r.Y + r.Height * .1, r.Width, r.Height * .34), text, FontWeights.SemiBold, TextAlignment.Left);
        Write(dc, n.ToString("MMMM yyyy", Lang), Box(r.X, r.Y + r.Height * .68, r.Width, r.Height * .2), text2, FontWeights.Normal, TextAlignment.Left);
    }

    // ---------- Lecteur ----------
    static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    /// <summary>Textes déjà mis en forme, avec leur place réelle : une animation redessine 30 fois par seconde les mêmes.</summary>
    readonly Dictionary<(string, double, Brush, bool), (FormattedText Text, Rect Ink)> ready = new();
    (FormattedText Text, Rect Ink) Ready(string s, double size, Brush b, bool icon)
    {
        if (ready.TryGetValue((s, size, b, icon), out var r)) return r;
        if (ready.Count > 120) ready.Clear();      // les chiffres changent sans arrêt
        var f = new FormattedText(s, Lang, FlowDirection.LeftToRight, new Typeface(icon ? Icons : face, FontStyles.Normal, icon ? FontWeights.Normal : FontWeights.Bold, FontStretches.Normal), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        return ready[(s, size, b, icon)] = (f, icon ? f.BuildGeometry(new Point()).Bounds : default);
    }
    void Glyph(DrawingContext dc, string g, Rect box, double size, Brush b)
    {
        var (f, r) = Ready(g, size, b, true); if (r.IsEmpty) return;
        dc.DrawText(f, new Point(box.X + (box.Width - r.Width) / 2 - r.X, box.Y + (box.Height - r.Height) / 2 - r.Y));
    }
    /// <summary>Une ligne de texte à taille fixe, coupée par « … » si elle dépasse.</summary>
    void Line(DrawingContext dc, string s, double x, double y, double maxW, double size, Brush b, FontWeight weight)
    {
        if (maxW < 8 || s == "") return;
        var f = new FormattedText(s, Lang, FlowDirection.LeftToRight, new Typeface(face, FontStyles.Normal, weight, FontStretches.Normal), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = maxW, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(f, new Point(x, y));
    }
    void Thumb(DrawingContext dc, Rect r, double radius)
    {
        dc.DrawRoundedRectangle(track, null, r, radius, radius);
        if (Media.Cover is not { } c) { Glyph(dc, "\uE8D6", r, r.Height * .42, text2); return; }
        dc.PushClip(new RectangleGeometry(r, radius, radius));
        double k = Math.Max(r.Width / c.Width, r.Height / c.Height), cw = c.Width * k, ch = c.Height * k;      // remplit la case, comme une pochette rognée
        dc.DrawImage(c, Box(r.X + (r.Width - cw) / 2, r.Y + (r.Height - ch) / 2, cw, ch));
        dc.Pop();
    }

    /// <summary>Précédent, lecture, suivant, de « x » vers la droite.</summary>
    void Buttons(DrawingContext dc, double x, double y, double bs, double gap, double radius, Brush main, Brush soft, bool all = true)
    {
        prevR = nextR = Rect.Empty; playR = Box(all ? x + bs + gap : x, y, bs, bs);
        if (all) { prevR = Box(x, y, bs, bs); nextR = Box(x + 2 * (bs + gap), y, bs, bs); }
        var back = B(p.Surface1, .6); radius = Math.Min(bs / 2, radius);
        foreach (var r in new[] { prevR, playR, nextR }) if (!r.IsEmpty) dc.DrawRoundedRectangle(back, null, r, radius, radius);
        if (all) Glyph(dc, "\uE892", prevR, bs * .3, soft); if (all) Glyph(dc, "\uE893", nextR, bs * .3, soft); Glyph(dc, Media.Playing ? "\uE769" : "\uE768", playR, bs * .36, main);
    }
    /// <summary>Titre et artiste, centrés en hauteur entre « top » et « bottom » ; l'artiste s'efface s'il n'y a pas la place.</summary>
    void Titles(DrawingContext dc, double x, double top, double bottom, double maxW, double k, Brush main, Brush soft)
    {
        double a = 16 * k, b = 13 * k; bool two = Media.Artist != "" && bottom - top >= a * 1.25 + b * 1.2;
        if (Media.Title == "") a = Math.Max(1, Math.Min(a, maxW / 9.2));      // « Rien en lecture » en entier
        double y = (top + bottom - (two ? a * 1.2 + b * 1.25 : a * 1.2)) / 2;
        Line(dc, Media.Title == "" ? L.T("Rien en lecture") : Media.Title, x, y, maxW, a, main, FontWeights.Bold);
        if (two) Line(dc, Media.Artist, x, y + a * 1.25, maxW, b, soft, FontWeights.Bold);
    }

    /// <summary>Pochette, titre et artiste, puis précédent / lecture / suivant ; la progression sous le tout. Ambiance : la pochette floutée en fond.
    /// La même marge partout, mesurée au bord : la pochette remplit la hauteur et son arrondi suit celui de la carte.
    /// Rétréci, le texte garde une taille lisible : les boutons précédent / suivant s'effacent, puis la pochette ; presque carré, tout s'empile.</summary>
    void MediaRow(DrawingContext dc, double w, double h, bool ambient)
    {
        bool tall = h >= 110 && w < h * 2; double z = Math.Min(w, h);
        double k = tall ? Math.Clamp(Math.Min(w / 240, h / 180), .7, 1.6) : Math.Max(.7, Math.Min(h / 96, Math.Max(w / 420, h / 128))), m = Math.Clamp(z * .1, 6, 16), rad = Math.Min(z * (tall ? .24 : .5), corner / 30 * z);      // empilé : jamais un rond, ses coins mangeraient les boutons
        var (main, soft, played) = (text, text2, accent);
        if (ambient && Media.Blur is { } bl)
        {
            (main, soft, played) = (onText, onText2, onBlue);
            dc.PushClip(new RectangleGeometry(Box(0, 0, w, h), rad, rad));
            double s = Math.Max(w / bl.Width, h / bl.Height);
            dc.DrawImage(bl, Box((w - bl.Width * s) / 2, (h - bl.Height * s) / 2, bl.Width * s, bl.Height * s));
            dc.DrawRectangle(B(p.Base, .52), null, Box(0, 0, w, h));
            dc.Pop();
        }
        else if (fill > 0) dc.DrawRoundedRectangle(panel, null, Box(0, 0, w, h), rad, rad);
        double Round(double th) => Math.Min(th / 2, Math.Max(rad - m, Math.Min(4, corner)));
        bool timed = Media.Title != "" && Media.Length.TotalSeconds >= 1;
        double row = timed ? 16 * k : 0, gap = 4 * k, space = Math.Max(m, 10 * k);
        double Curve(double low) => low < rad ? rad - Math.Sqrt(rad * rad - (rad - low) * (rad - low)) + 4 : 0;      // carte très arrondie : une ligne près du bas s'arrête avant la courbe
        if (tall)
        {
            double b = 36 * k, wide = w - 2 * m, foot = h - m - b - (timed ? row + 8 * k : 6 * k), side = Math.Max(m, Curve(m + b + 8 * k));
            Buttons(dc, (w - (3 * b + 4 * gap)) / 2, h - m - b, b, 2 * gap, corner * k, main, soft);
            if (timed) Progress(dc, Box(side, foot + 2 * k, w - 2 * side, row), k, main, soft, played);
            double lines = 40 * k, over = Math.Min(wide, foot - m - lines);      // pochette au-dessus des titres si elle y est assez grande, sinon à leur gauche
            if (over >= wide * .55) { Thumb(dc, Box((w - over) / 2, m + (foot - lines - m - over) / 2, over, over), Round(over)); Titles(dc, m, foot - lines, foot, wide, k, main, soft); return; }
            double c = Math.Min(foot - m, wide * .45); bool cover = c >= 28 && (Media.Title != "" || wide - c - space >= 100 * k); if (cover) Thumb(dc, Box(m, m, c, c), Round(c));
            double x = cover ? m + c + space : m; Titles(dc, x, m, foot, w - m - x, k, main, soft);
            return;
        }
        double th = Math.Max(1, h - 2 * m), left = m + th + space, right = w - Math.Max(m, timed ? Curve(m + row * .1) : 0), bottom = h - m - (timed ? row + 3 * k : 0);
        if (right - left < 125 * k) left = Math.Max(m, timed ? Curve(m + row * .1) : 0); else Thumb(dc, Box(m, m, th, th), Round(th));
        double bs = Math.Max(1, Math.Min(34 * k, bottom - m)); bool all = right - left >= 215 * k && (Media.Title != "" || right - left >= 270 * k); double bx = right - (all ? 3 * bs + 2 * gap : bs);
        Buttons(dc, bx, (m + bottom - bs) / 2, bs, gap, corner * k, main, soft, all);
        Titles(dc, left, m, bottom, bx - 10 * k - left, k, main, soft);
        if (timed) Progress(dc, Box(left, h - m - row, right - left, row), k, main, soft, played);
    }

    /// <summary>La pochette remplit la carte ; titre, progression et boutons en bas, sur un dégradé qui les garde lisibles.</summary>
    void MediaCover(DrawingContext dc, double w, double h)
    {
        double k = Math.Max(.75, Math.Min(w, h) / 320), m = Math.Min(16 * k, Math.Min(w, h) * .1), rad = Math.Min(Math.Min(w, h) / 2, corner / 30 * 96 * k); var (main, soft, played) = (text, text2, accent);
        bool none = Media.Title == "", timed = !none && Media.Length.TotalSeconds >= 1;
        bool buttons = h >= 170 * k;      // trop petite : la carte entière sert de bouton lecture
        double high = m + (buttons ? 42 * k : 0) + (timed ? 24 * k : 0) + (Media.Artist != "" ? 24 * k : 0) + 27 * k, at = Math.Clamp(1 - high / h, 0, .9);      // hauteur du texte : le dégradé commence juste au-dessus
        if (Media.Cover is { } c)
        {
            (main, soft, played) = (onText, onText2, onBlue);
            Thumb(dc, Box(0, 0, w, h), rad);
            var shade = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, p.Base.R, p.Base.G, p.Base.B), Math.Max(0, at - .3)), new(Color.FromArgb(185, p.Base.R, p.Base.G, p.Base.B), at), new(Color.FromArgb(240, p.Base.R, p.Base.G, p.Base.B), 1) }, 90);
            shade.Freeze(); dc.DrawRoundedRectangle(shade, null, Box(0, 0, w, h), rad, rad);
        }
        else if (fill > 0) dc.DrawRoundedRectangle(panel, null, Box(0, 0, w, h), rad, rad);
        double side = Math.Max(m, rad * .3), bs = 42 * k, gap = 10 * k, y = h - m, wide = w - 2 * side;
        if (buttons) { y -= bs; bool all = w >= 3 * bs + 2 * gap + 2 * m; Buttons(dc, all ? (w - 3 * bs - 2 * gap) / 2 : (w - bs) / 2, y, bs, gap, corner * k * 1.4, main, soft, all); }
        else { prevR = nextR = Rect.Empty; playR = Box(0, 0, w, h); }
        double air = buttons && !timed ? 7 * k : 0;
        if (none) { double size = Math.Max(1, Math.Min(20 * k, wide / 9.5)); var f = Txt(L.T("Rien en lecture"), size, main); double ty = y - f.Height - 2 * air; dc.DrawText(f, new Point((w - f.Width) / 2, ty)); if (ty > 30) Glyph(dc, "\uE8D6", Box(0, m * .5, w, ty - m * .5), Math.Min(72 * k, ty * .6), text2); return; }
        if (timed) { y -= buttons ? 24 * k : 16 * k; Progress(dc, Box(side, y, wide, 16 * k), k, main, soft, played); }
        if (Media.Artist != "" && h >= 95 * k) { y -= 24 * k + air; air = 0; Line(dc, Media.Artist, side, y, wide, 14 * k, soft, FontWeights.Bold); }
        double t0 = buttons ? 20 * k : 16 * k; Line(dc, Media.Title, side, y - t0 * 1.35 - air, wide, t0, main, FontWeights.Bold);
    }

    /// <summary>Pilule : pochette ronde et titre ; un clic n'importe où lance ou met en pause.</summary>
    void MediaMini(DrawingContext dc, double w, double h)
    {
        Card(dc, w, h);
        double inset = h * .1, th = h - 2 * inset, rad = Math.Min(h / 2, corner / 30 * h);
        bool cover = w >= h * 2.6;      // trop court pour les deux : le titre passe avant la pochette
        if (cover) Thumb(dc, Box(inset, inset, th, th), Math.Min(th / 2, Math.Max(rad - inset, Math.Min(4, corner))));
        prevR = nextR = Rect.Empty; playR = Box(0, 0, w, h);
        double tx = cover ? inset + th + h * .16 : Math.Max(h * .16, rad * .5), size = Math.Max(1, Math.Min(h * .34, w * .13));
        string s = Media.Title == "" ? L.T("Rien en lecture") : Media.Artist == "" ? Media.Title : Media.Title + " · " + Media.Artist;
        Line(dc, s, tx, (h - size * 1.17) / 2, w - tx - Math.Max(h * .16, rad * .5), size, Media.Playing || Media.Title == "" ? text : text2, FontWeights.Bold);
    }

    // Progression : la partie jouée ondule tant que la musique joue et s'aplatit en pause. Seule cette ligne est redessinée à chaque image.
    readonly DrawingGroup line = new(); Rect lineAt = Rect.Empty; Pen? playedPen, leftPen; double wave, reached; long framed;
    /// <summary>La ligne de progression bouge, ou finit de se poser.</summary>
    public bool Waves => Def is { Type: "media", Style: not 2 } && !lineAt.IsEmpty && Media.Length.TotalSeconds >= 1 && (Media.Playing || wave > 0);
    static double Done => Media.Length.TotalSeconds < 1 ? 0 : Math.Clamp(Media.Position / Media.Length, 0, 1);

    void Progress(DrawingContext dc, Rect r, double k, Brush main, Brush soft, Brush played)
    {
        static string T(TimeSpan x) => x.TotalHours >= 1 ? x.ToString(@"h\:mm\:ss") : x.ToString(@"m\:ss");
        var (now, all) = (Txt(T(Media.Position), 10.5 * k, soft), Txt(T(Media.Length), 10.5 * k, soft));
        double y = r.Y + r.Height / 2, side = all.Width + 9 * k;
        if (r.Width > side * 4) { dc.DrawText(now, new Point(r.X, y - now.Height / 2)); dc.DrawText(all, new Point(r.Right - all.Width, y - all.Height / 2)); } else side = 0;
        Pen P(Brush b, double o) { var n = new Pen(B(((SolidColorBrush)b).Color, o), Math.Max(2, 3 * k)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; n.Freeze(); return n; }
        playedPen = P(played, 1); leftPen = P(main, .22); lineAt = Box(r.X + side, r.Y, r.Width - 2 * side, r.Height);
        if (!Motion.On) wave = 0;
        if (Environment.TickCount64 - framed > 300) reached = Done;      // pas d'animation en cours : tout de suite à sa place
        DrawLine(); dc.DrawDrawing(line);
    }
    void Ripple()
    {
        long n = Environment.TickCount64; if (n - framed < 30) return;      // 30 images/s suffisent à une vague lente
        double dt = Math.Min(n - framed, 100); framed = n;
        wave = Math.Clamp(wave + (Media.Playing ? dt : -dt) / 400, 0, 1);
        reached += (Done - reached) * (1 - Math.Exp(-dt / 120));      // avance rapide ou nouveau morceau : elle glisse jusqu'à sa place
        phase = (phase + dt / 1600 * 2 * Math.PI) % (2 * Math.PI);
        DrawLine();
    }
    void DrawLine()
    {
        using var dc = line.Open();
        if (playedPen == null || leftPen == null || lineAt.Width < 8) return;
        double e = playedPen.Thickness, y = lineAt.Y + lineAt.Height / 2, x0 = lineAt.X + e / 2, x1 = lineAt.Right - e / 2, x = x0 + (x1 - x0) * reached, length = e * 8, high = e * 1.1 * wave * wave * (3 - 2 * wave);
        if (x + 3 * e < x1) dc.DrawLine(leftPen, new Point(x + 3 * e, y), new Point(x1, y));
        if (x - 2.5 * e > x0)
        {
            double end = x - 2.5 * e; var g = new StreamGeometry();
            using (var c = g.Open())
            {
                Point At(double q) => new(q, y + high * Math.Min(1, Math.Min(q - x0, end - q) / length) * Math.Sin((q - x0) / length * 2 * Math.PI - phase));
                c.BeginFigure(At(x0), false, false);
                for (double q = x0 + e; q < end; q += e) c.LineTo(At(q), true, true);
                c.LineTo(At(end), true, true);
            }
            g.Freeze(); dc.DrawGeometry(null, playedPen, g);
        }
        double tall = Math.Min(lineAt.Height, e * 4.4); dc.DrawRoundedRectangle(playedPen.Brush, null, Box(x - e * .65, y - tall / 2, e * 1.3, tall), e * .65, e * .65);      // repère
    }

    // ---------- Météo ----------
    /// <summary>Icône météo dessinée : soleil (ou lune la nuit), nuage, pluie, neige, orage, brouillard.</summary>
    void Sky(DrawingContext dc, string kind, Rect b, bool? sun = null, bool own = false)
    {
        var (text, text2, accent, peach) = own ? (White, White, White, Gold) : (this.text, this.text2, this.accent, this.peach);      // « own » : sur un ciel dessiné, pas aux couleurs du fond d'écran
        double s = Math.Min(b.Width, b.Height); var o = new Point(b.X + (b.Width - s) / 2, b.Y + (b.Height - s) / 2);
        Point P(double x, double y) => new(o.X + x * s, o.Y + y * s);
        Pen Ln(Brush br, double wd) => new(br, wd * s) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        void Sun(double cx, double cy, double r)
        {
            if (!(sun ?? Weather.Day)) { dc.DrawGeometry(text, null, new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(P(cx, cy), r * s * 1.2, r * s * 1.2), new EllipseGeometry(P(cx + r * .7, cy - r * .5), r * s, r * s))); return; }
            dc.DrawEllipse(peach, null, P(cx, cy), r * s, r * s);
            for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; dc.DrawLine(Ln(peach, .05), P(cx + Math.Cos(a) * r * 1.45, cy + Math.Sin(a) * r * 1.45), P(cx + Math.Cos(a) * r * 1.85, cy + Math.Sin(a) * r * 1.85)); }
        }
        void Cloud(double dx, double dy, double k, Brush br)
        {
            var g = new GeometryGroup { FillRule = FillRule.Nonzero };
            g.Children.Add(new EllipseGeometry(P(dx + .36 * k, dy + .52 * k), .17 * k * s, .17 * k * s));
            g.Children.Add(new EllipseGeometry(P(dx + .56 * k, dy + .44 * k), .22 * k * s, .22 * k * s));
            g.Children.Add(new EllipseGeometry(P(dx + .7 * k, dy + .58 * k), .11 * k * s, .11 * k * s));
            g.Children.Add(new RectangleGeometry(Box(P(dx + .22 * k, dy + .52 * k), P(dx + .78 * k, dy + .69 * k)), .085 * k * s, .085 * k * s));
            dc.DrawGeometry(br, null, g);
        }
        switch (kind)
        {
            case "clear": Sun(.5, .5, .2); break;
            case "part": Sun(.36, .36, .15); Cloud(.08, .14, .92, text); break;
            case "fog": foreach (var y in new[] { .38, .52, .66 }) dc.DrawLine(Ln(text2, .07), P(.2, y), P(.8, y)); break;
            default:
                bool low = kind is "rain" or "snow" or "storm";
                Cloud(0, low ? -.12 : 0, 1, kind == "cloud" ? text : text2);
                if (kind == "rain") foreach (var x in new[] { .36, .5, .64 }) dc.DrawLine(Ln(accent, .05), P(x, .68), P(x - .05, .82));
                if (kind == "snow") foreach (var (x, y) in new[] { (.36, .7), (.5, .8), (.64, .7) }) dc.DrawEllipse(text, null, P(x, y), .035 * s, .035 * s);
                if (kind == "storm")
                {
                    var z = new StreamGeometry();
                    using (var c = z.Open()) { c.BeginFigure(P(.54, .6), true, true); c.PolyLineTo(new[] { P(.42, .76), P(.5, .76), P(.44, .9), P(.6, .7), P(.51, .7), P(.57, .6) }, true, true); }
                    z.Freeze(); dc.DrawGeometry(peach, null, z);
                }
                break;
        }
    }

    static readonly Brush White = B(Colors.White), White2 = B(Colors.White, .78), Gold = B(Color.FromRgb(255, 214, 120));
    /// <summary>Le ciel du moment, avec ses propres couleurs (rien n'est pris au fond d'écran) : température, ville, et les jours suivants s'il y a la place.</summary>
    void SkyCard(DrawingContext dc, double w, double h)
    {
        var cf = Widgets.Cfg; bool lost = cf.WeatherCity == "", day = Weather.Day; var (icon, desc) = Weather.Describe(Weather.Code);
        double k = Math.Clamp(Math.Min(w / 340, h / 200), .6, 1.6), m = 16 * k, rad = Math.Min(Math.Min(w, h) / 2, corner / 30 * 96 * k), wide = w - 2 * m;
        var (a, b) = icon switch
        {
            "clear" or "part" => day ? (0x3B82BD, 0x1D5A96) : (0x232D57, 0x0E1430), "rain" => (0x4A6178, 0x2B3D50), "snow" => (0x6C8299, 0x4C6078),
            "storm" => (0x44466A, 0x22233A), "fog" => (0x6A747E, 0x4C555E), _ => day ? (0x5F7284, 0x405264) : (0x333E4E, 0x1A212C),
        };
        static Color C(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        var back = new LinearGradientBrush(C(a), C(b), 90); back.Freeze(); var clip = new RectangleGeometry(Box(0, 0, w, h), rad, rad);
        dc.DrawRoundedRectangle(back, null, Box(0, 0, w, h), rad, rad);
        fallAt = new Size(w, h); DrawFall(icon, k); dc.PushClip(clip); dc.DrawDrawing(fall); dc.Pop();
        void Left(string s, double y, double size, Brush br) => Line(dc, s, m, y, wide, size, br, FontWeights.Bold);
        if (lost)
        {
            double q = Math.Max(1, Math.Min(16 * k, wide / 12.5)); if (h >= 110 * k) Sky(dc, "part", Box(m, m * .6, 48 * k, 48 * k), true, true);
            Left(L.T("Choisis une ville"), h - m - q * 2.5, q, White); Left(L.T("Paramètres › Widgets"), h - m - q * 1.1, q * .85, White2);
            return;
        }
        double ic = 60 * k; if (wide >= ic + 105 * k) Sky(dc, icon, Box(w - m - ic, m * .5, ic, ic), null, true);
        Left(Weather.Temp is { } v ? Math.Round(v).ToString(Lang) + "°" : "–°", m * .55, 46 * k, White);
        double y = m * .55 + 52 * k;
        if (h >= y + 24 * k) Left(L.T(desc), y, 14 * k, White); if (h >= y + 46 * k) Left(cf.WeatherPlace.Split(',')[0], y + 19 * k, 12 * k, White2);
        var days = Weather.Days.Where(d => d.Day.Date > DateTime.Today).Take(Math.Max(0, (int)(wide / (48 * k)))).ToList(); double top = h - m * .8 - 70 * k;
        if (days.Count == 0 || top < y + 36 * k) return;
        double step = wide / days.Count;
        for (int i = 0; i < days.Count; i++)
        {
            var d = days[i]; double cx = m + step * (i + .5);
            void Mid(string s, double at, double size, Brush br) { var f = Txt(s, size, br); dc.DrawText(f, new Point(cx - f.Width / 2, at)); }
            Mid(d.Day.ToString("ddd", Lang).TrimEnd('.'), top, 11 * k, White2); Sky(dc, Weather.Describe(d.Code).Icon, Box(cx - 13 * k, top + 13 * k, 26 * k, 26 * k), true, true);
            Mid(Math.Round(d.Max) + "°", top + 40 * k, 12.5 * k, White); Mid(Math.Round(d.Min) + "°", top + 55 * k, 11 * k, White2);
        }
    }
    // Pluie et neige qui tombent : seul ce calque est redessiné, 30 fois par seconde
    readonly DrawingGroup fall = new(); Size fallAt; double fell;
    public bool Falls => Motion.On && Def is { Type: "weather", Style: 2 } && Weather.Describe(Weather.Code).Icon is "rain" or "snow" or "storm" && Widgets.Cfg.WeatherCity != "";
    void Fall()
    {
        long n = Environment.TickCount64; if (n - framed < 30) return;
        fell += Math.Min(n - framed, 100) / 1000.0; framed = n; DrawFall(Weather.Describe(Weather.Code).Icon, Math.Clamp(Math.Min(fallAt.Width / 340, fallAt.Height / 200), .6, 1.6));
    }
    static readonly Brush Rain = B(Colors.White, .28), Flake = B(Colors.White, .5);
    void DrawFall(string icon, double k)
    {
        using var dc = fall.Open(); var (w, h) = (fallAt.Width, fallAt.Height); bool snow = icon == "snow";
        if (!snow && icon is not ("rain" or "storm") || Widgets.Cfg.WeatherCity == "") return;
        var pen = new Pen(Rain, 1.4 * k) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; pen.Freeze();
        for (int i = 0; i < 34; i++)
        {
            double depth = .6 + i % 5 * .1, x = i * .7549 % 1 * (w + 30 * k), y = (i * .5698 + fell * (snow ? .13 : .95) * depth * 200 * k / h) % 1 * (h + 24 * k) - 12 * k;
            if (snow) dc.DrawEllipse(Flake, null, new Point(x - 15 * k + Math.Sin(fell * 1.2 + i) * 7 * k, y), 2.2 * k * depth, 2.2 * k * depth);
            else { double l = 12 * k * depth; x -= y * .18; dc.DrawLine(pen, new Point(x, y), new Point(x - l * .18, y + l)); }
        }
    }

    /// <summary>Simple : icône et température. Détaillé : avec la ville et le temps qu'il fait.</summary>
    void Forecast(DrawingContext dc, double w, double h)
    {
        var cf = Widgets.Cfg; double m = h * .2; bool lost = cf.WeatherCity == "", icons = !lost || w >= h * 2.7, detailed = Def.Style == 1 && w >= h * 2.4;      // étroite : la température passe avant la ville, la consigne avant l'icône
        var (icon, desc) = Weather.Describe(Weather.Code);
        if (icons) Sky(dc, Weather.Code < 0 || cf.WeatherCity == "" ? "cloud" : icon, Box(m * .8, m * .6, h - m * 1.2, h - m * 1.2));
        double tx = icons ? h - m * .1 : m;
        if (lost)
        {
            Line(dc, L.T("Choisis une ville"), tx, h / 2 - h * .19, w - tx - m, h * .15, text, FontWeights.Bold);
            Line(dc, L.T("Paramètres › Widgets"), tx, h / 2 + h * .03, w - tx - m, h * .12, text2, FontWeights.Bold);
            return;
        }
        string temp = Weather.Temp is { } v ? Math.Round(v).ToString(Lang) + "°" : "–°";
        if (!detailed) { Write(dc, temp, Box(tx, h * .3, w - tx - m, h * .4), text, FontWeights.Bold, TextAlignment.Left); return; }
        Write(dc, temp, Box(tx, h * .3, w * .2, h * .4), text, FontWeights.Bold, TextAlignment.Left);
        double cx = tx + w * .23;
        Line(dc, cf.WeatherPlace.Split(',')[0], cx, h / 2 - h * .2, w - cx - m, h * .15, text, FontWeights.Bold);
        Line(dc, L.T(desc), cx, h / 2 + h * .03, w - cx - m, h * .12, text2, FontWeights.Bold);
    }

    // ---------- Styles d'après Serpantinum (mêmes proportions, redessinés ici) ----------
    void Classic(DrawingContext dc, double w, double h)
    {
        var n = DateTime.Now; double m = h * .18;
        Write(dc, n.ToString("HH:mm"), Box(m, h * .24, w - 2 * m, h * .52), accent, FontWeights.Bold);
    }

    void Material(DrawingContext dc, double w, double h)
    {
        var n = DateTime.Now; double m = h * .22;
        if (w < h * 1.2)      // debout : les heures au-dessus des minutes
        {
            double c = Math.Min(h, w * 1.3), y = (h - c) / 2, s = w * .2, l = Math.Max(2, w * .02);
            Write(dc, n.ToString("HH"), Box(s, y + c * .15, w - 2 * s, c * .28), mauve, FontWeights.Bold, TextAlignment.Center, Display);
            dc.DrawRoundedRectangle(sep, null, Box(w * .36, h / 2 - l / 2, w * .28, l), l / 2, l / 2);
            Write(dc, n.ToString("mm"), Box(s, y + c * .57, w - 2 * s, c * .28), text, FontWeights.Bold, TextAlignment.Center, Display);
            return;
        }
        double g = h * .2, b = Math.Max(2, h * .025);
        Write(dc, n.ToString("HH"), Box(m, h * .24, w / 2 - g - m, h * .52), mauve, FontWeights.Bold, TextAlignment.Right, Display);
        dc.DrawRoundedRectangle(sep, null, Box(w / 2 - b / 2, h * .3, b, h * .4), b / 2, b / 2);
        Write(dc, n.ToString("mm"), Box(w / 2 + g, h * .24, w / 2 - g - m, h * .52), text, FontWeights.Bold, TextAlignment.Left, Display);
    }

    // Chiffres de 3 × 5 points, ligne par ligne
    static readonly string[] Dots = { "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001", "111100111001111", "111100111101111", "111001001001001", "111101111101111", "111101111001111" };
    void Badge(DrawingContext dc, double w, double h)
    {
        var n = DateTime.Now; double m = h * .24;
        const int cols = 17;      // HH : MM
        double pitch = Math.Min((w - 2 * m) / cols, (h - 2 * m) / 5), dot = pitch * .67;
        double x0 = (w - cols * pitch) / 2, y0 = (h - 5 * pitch) / 2;
        void At(int col, int row, Brush b) => dc.DrawEllipse(b, null, new Point(x0 + (col + .5) * pitch, y0 + (row + .5) * pitch), dot / 2, dot / 2);
        void Digit(char ch, int col, Brush on)
        {
            var bits = Dots[ch - '0'];
            dc.PushOpacity(.1); for (int i = 0; i < 15; i++) if (bits[i] == '0') At(col + i % 3, i / 3, on); dc.Pop();      // points éteints, à peine visibles
            for (int i = 0; i < 15; i++) if (bits[i] == '1') At(col + i % 3, i / 3, on);
        }
        string hh = n.ToString("HH"), mm = n.ToString("mm");
        Digit(hh[0], 0, accent); Digit(hh[1], 4, accent);
        At(8, 1, text2); At(8, 3, text2);
        Digit(mm[0], 10, text); Digit(mm[1], 14, text);

    }

    void PillClock(DrawingContext dc, double w, double h)
    {
        var n = DateTime.Now;      // pilule pleine : lisible sur tout fond, sans encre
        double m = h * .26;
        Write(dc, n.ToString("HH:mm"), Box(m * 1.3, m, w - m * 2.6, h - 2 * m), onAccent, FontWeights.Black);
    }

    static double Sample(float[] l, double i, int n)
    {
        double x = i * (l.Length - 1.0) / (n - 1); int k = Math.Min((int)x, l.Length - 2);
        return Math.Clamp(l[k] * (1 - (x - k)) + l[k + 1] * (x - k), 0, 1);
    }
    /// <summary>Forme de la vague de jirynum-dotfile : graves au milieu, aigus des deux côtés, adoucie et ramenée à zéro aux bords.</summary>
    static double[] Swell(float[] l, int n)
    {
        var v = new double[n]; double half = (n - 1) / 2.0;
        for (int i = 0; i < n; i++) v[i] = Sample(l, Math.Pow(Math.Abs(i - half) / half, 1.25) * (n - 1), n);
        Soften(v);
        for (int i = 0; i < n; i++) { double e = Math.Min(1, 2 * Math.Sin(Math.PI * i / (n - 1))); v[i] *= e * e * (3 - 2 * e); }
        return v;
    }

    static void Soften(double[] v, int passes = 2)
    {
        int n = v.Length;
        for (int pass = 0; pass < passes; pass++) { var o = (double[])v.Clone(); for (int i = 0; i < n; i++) v[i] = (o[Math.Max(0, i - 1)] + 2 * o[i] + o[Math.Min(n - 1, i + 1)]) / 4; }
    }

    /// <summary>Les barres de base reliées en une seule vague : mêmes sons aux mêmes places, même encre ; silence : un trait fin, ou rien contre un bord.</summary>
    void Wave(DrawingContext dc, double w, double h)
    {
        const int n = 32; double line = wall ? 0 : 4; var l = Audio.Levels;
        var v = new double[n]; for (int i = 0; i < n; i++) v[i] = Math.Clamp(Math.Max(l[i * l.Length / n], l[i * l.Length / n + 1]), 0, 1);      // le plus fort de chaque paire de bandes : la vague monte aussi haut que les barres
        Soften(v, 1);
        if (wall && v.Max() * h < .5) return;
        Point At(int i) => new(w * i / (n - 1), h - line / 2 - v[i] * (h - line / 2));
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new Point(0, h - line / 2), true, true);
            x.LineTo(At(0), true, true);
            for (int i = 1; i < n - 1; i++) { Point a = At(i), b = At(i + 1); x.QuadraticBezierTo(a, new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), true, true); }      // passe par les milieux : aucun angle
            x.LineTo(At(n - 1), true, true);
            x.LineTo(new Point(w, h - line / 2), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(ink, null, g);
        if (!wall) dc.DrawRoundedRectangle(ink, null, Box(0, h - line, w, line), line / 2, line / 2);
    }

    void DayMaterial(DrawingContext dc, double w, double h)
    {
        var n = DateTime.Now; double m = h * .22;
        if (w < h * 1.5) { DayStack(dc, w, h, n.ToString("dddd", Lang).ToUpper(Lang), n.ToString("MMMM yyyy", Lang).ToUpper(Lang), teal, text2, text, Display); return; }
        Write(dc, n.Day.ToString(), Box(m, m, w * .3 - m, h - 2 * m), teal, FontWeights.Bold, TextAlignment.Center, Display);
        Write(dc, n.ToString("dddd", Lang).ToUpper(Lang), Box(w * .36, h * .28, w * .64 - m, h * .16), text2, FontWeights.Bold, TextAlignment.Left, Display);
        Write(dc, n.ToString("MMMM yyyy", Lang).ToUpper(Lang), Box(w * .36, h * .56, w * .64 - m, h * .16), text, FontWeights.Bold, TextAlignment.Left, Display);
    }

    // ---------- Système : tuiles du dépôt jirynum-dotfile (carte qui se remplit, anneau, courbe) ----------
    readonly double[] from = new double[5], to = new double[5]; readonly (double Lo, double Hi)[] zoom = new (double, double)[4];
    long changed = -10000, drawn; double phase = .8; bool rest = true;
    const int Settle = 1600;      // la vague ondule encore un peu après un changement, puis s'arrête
    static double Out(double x, int pow) => 1 - Math.Pow(1 - Math.Clamp(x, 0, 1), pow);
    double Shown(int i) => Motion.On ? from[i] + (to[i] - from[i]) * Out((Environment.TickCount64 - changed) / 800.0, 5) : to[i];
    void Feed()
    {
        var v = Usage.Values;
        if (v.AsSpan(0, Def.Style == 3 ? 5 : 4).SequenceEqual(to.AsSpan(0, Def.Style == 3 ? 5 : 4))) return;      // l'activité du disque ne se voit que dans les courbes
        for (int i = 0; i < 5; i++) from[i] = Shown(i);
        v.CopyTo(to, 0); changed = Environment.TickCount64; rest = false;
    }
    void Flow()
    {
        long n = Environment.TickCount64;
        bool moving = n - changed < (Def.Style == 0 ? Settle : 850) || Def.Style == 3 && n - Usage.At < 600;
        if (!moving) { if (!rest) { rest = true; InvalidateVisual(); } return; }
        if (n - drawn < 30) return;      // 30 images/s suffisent à une vague lente
        phase += Math.Min(n - drawn, 100) / 1800.0 * 2 * Math.PI; drawn = n; rest = false; InvalidateVisual();
    }

    /// <summary>Plus clair (f > 1) ou plus foncé, comme Qt.lighter : ce qui dépasse le blanc est pris sur la saturation.</summary>
    static Color Shade(Color c, double f)
    {
        double M = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0, m = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0;
        if (M <= 0) return c;
        double v = M * f, s = (M - m) / M;
        if (v > 1) { s = Math.Max(0, s - (v - 1)); v = 1; }
        byte K(byte x) => (byte)Math.Round(255 * v * (1 - (M > m ? s * (M - x / 255.0) / (M - m) : 0)));
        return Color.FromRgb(K(c.R), K(c.G), K(c.B));
    }

    void Tiles(DrawingContext dc, double w, double h)
    {
        var ids = new[] { 0, 1, 2, 3 }.Where(i => (Def.Hide >> i & 1) == 0 && (i != 2 || Usage.Temp > 0)).ToArray();      // température illisible sur ce PC : pas de tuile vide
        if (ids.Length == 0) ids = new[] { 0 };
        const double gap = 10; int n = ids.Length, cols = 1; double best = 0;
        for (int c = 1; c <= n; c++)      // autant de colonnes qu'il faut pour les plus grandes tuiles
        {
            if (n % c != 0) continue;
            double a = (w - gap * (c - 1)) / c, b = (h - gap * (n / c - 1)) / (n / c), size = Math.Min(Def.Style is 1 or 2 ? a : a / 1.4, b);
            if (size > best) { best = size; cols = c; }
        }
        double tw = (w - gap * (cols - 1)) / cols, th = (h - gap * (n / cols - 1)) / (n / cols);
        if (tw < 8 || th < 8) return;
        for (int i = 0; i < n; i++)
        {
            dc.PushTransform(new TranslateTransform(i % cols * (tw + gap), i / cols * (th + gap)));
            if (Def.Style is 1 or 2) Dial(dc, ids[i], tw, th, Def.Style == 1);
            else if (Def.Style == 3 && (ids[i] != 3 || Usage.HasBusy)) Curve(dc, ids[i], tw, th);
            else Tank(dc, ids[i], tw, th);
            dc.Pop();
        }
    }
    // Pinceaux des tuiles, refaits seulement quand les couleurs changent
    Brush pill = Brushes.Gray, dark = Brushes.Black, dim = Brushes.Black; readonly Brush[] tone = new Brush[4], liquid = new Brush[4];
    void Mix()
    {
        ready.Clear(); rings.Clear(); pill = bare ? B(((SolidColorBrush)text).Color, .12) : B(p.Surface1, .6); dark = B(p.Base, .85); dim = B(p.Base, .15);
        for (int i = 0; i < 4; i++) { var c = Tone(i); tone[i] = B(c); liquid[i] = new LinearGradientBrush(Shade(c, 1.18), c, 90) { Opacity = .94 }; liquid[i].Freeze(); }
    }
    readonly Dictionary<(double, double, bool), Geometry> rings = new();
    static string Title(int i) => i switch { 0 => "CPU", 1 => "RAM", 2 => L.T("Temp. GPU"), _ => L.T("Disque") };
    static string Say(int i, double v) => i switch { 1 => (v * Usage.RamTotal).ToString("0.0", Lang) + "G", 2 => Math.Round(v * 100) + "°", _ => Math.Round(v * 100) + "%" };
    static string Icon(int i) => i switch { 0 => "\uE950", 1 => "\uEEA0", 2 => "\uE9CA", _ => "\uEDA2" };
    Color Tone(int i) => Shade(p.Mauve, i switch { 0 => 1.35, 1 => 1.15, 2 => 1, _ => 1 / 1.15 });
    FormattedText Txt(string s, double size, Brush b) => Ready(s, size, b, false).Text;
    /// <summary>Marge, échelle et tailles d'une tuile ; petite, elle garde des textes lisibles.</summary>
    static (double S, double Margin, double Title, double Value) Fit(double w, double h)
    {
        if (h < 100 || w < 140) { double c = Math.Min(1, Math.Min(w / 75, h / 66)); return (c, 10 * c, 11 * c, 18 * c); }
        double s = Math.Max(.85, Math.Min(w / 180, h / 130)); return (s, 12 * s, 13 * s, 24 * s);
    }

    /// <summary>La tuile se remplit comme un réservoir ; sous la surface, les textes passent en foncé.</summary>
    void Tank(DrawingContext dc, int i, double w, double h)
    {
        var (s, m, title, value) = Fit(w, h);
        double v = Math.Clamp(Shown(i), 0, 1), rad = Math.Min(Math.Min(w, h) / 2, corner * s);
        var box = Box(0, 0, w, h);
        if (fill > 0) dc.DrawRoundedRectangle(panel, null, box, rad, rad);
        void Content(Brush main, Brush soft, Brush back)
        {
            double ic = title * 2.2; var r = Box(m, m, ic, ic);
            var t = Txt(Title(i), title, soft);
            if (t.Width + ic + 2 * m + 4 * s <= w)      // étroite : le nom suffit
            {
                dc.DrawRoundedRectangle(back, null, r, Math.Min(ic / 2, corner * s), Math.Min(ic / 2, corner * s));
                Glyph(dc, Icon(i), r, ic * .55, soft);
            }
            else ic = t.Height;
            dc.DrawText(t, new Point(w - m - t.Width, m + (ic - t.Height) / 2));
            var x = Txt(Say(i, v), value, main); dc.DrawText(x, new Point(w - m - x.Width, h - m - x.Height * .92));
            if (i != 3 || Usage.DiskUsed <= 0) return;
            var u = Txt(Usage.DiskUsed.ToString("0") + "G", title, soft);
            if (u.Width + x.Width + 2 * m + 6 * s < w) dc.DrawText(u, new Point(m, h - m - u.Height));
        }
        Content(text, text2, pill);
        if (v <= .001) return;
        double y = h * (1 - v), amp = v is > .01 and < .99 ? 5 * s * Math.Sin(v * Math.PI) : 0;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new Point(0, y), true, true);
            x.BezierTo(new Point(w / 3, y - amp * Math.Cos(phase)), new Point(w * 2 / 3, y + amp * Math.Sin(phase)), new Point(w, y), true, true);
            x.LineTo(new Point(w, h), true, false); x.LineTo(new Point(0, h), true, false);
        }
        g.Freeze();
        dc.PushClip(new RectangleGeometry(box, rad, rad)); dc.PushClip(g);
        dc.DrawRectangle(liquid[i], null, box);
        Content(onAccent, dark, dim);
        dc.Pop(); dc.Pop();
    }

    /// <summary>Anneau, ondulé ou lisse : icône, valeur et nom au centre.</summary>
    void Dial(DrawingContext dc, int i, double w, double h, bool wavy)
    {
        double d = Math.Min(w, h), v = Math.Clamp(Shown(i), 0, 1), e = d * 8 / 130, amp = wavy ? Math.Min(e * .35, d * .025) : 0, r = d / 2 - 1 - amp - e / 2;
        var c = new Point(w / 2, h / 2);
        Geometry Arc(double part)
        {
            int k = Math.Max(2, (int)(240 * part)); var g = new StreamGeometry();
            using (var x = g.Open())
                for (int j = 0; j <= k; j++)
                {
                    double a = 2 * Math.PI * part * j / k, rr = r + amp * Math.Sin(12 * a); var q = new Point(c.X + rr * Math.Sin(a), c.Y - rr * Math.Cos(a));
                    if (j == 0) x.BeginFigure(q, true, part >= 1); else x.LineTo(q, true, true);
                }
            g.Freeze(); return g;
        }
        Pen Ln(Brush b) => new(b, e) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (!rings.TryGetValue((w, h, wavy), out var ring)) { if (rings.Count > 4) rings.Clear(); rings[(w, h, wavy)] = ring = Arc(1); }
        if (!bare) dc.DrawGeometry(panel, null, ring);      // un disque derrière les textes : lisibles sur tout fond d'écran
        dc.DrawGeometry(null, Ln(track), ring);
        if (v > .001) dc.DrawGeometry(null, Ln(tone[i]), Arc(Math.Min(v, .9999)));
        bool named = d >= 96, drawnIcon = d >= 72;
        var val = Txt(Say(i, v), d * .2, text); var nm = Txt(Title(i), d * .09, text2);
        double ic = drawnIcon ? d * .15 : 0, top = c.Y - (ic + val.Height + (named ? nm.Height : 0)) / 2;
        if (drawnIcon) Glyph(dc, Icon(i), Box(c.X - ic / 2, top, ic, ic), ic, text2);
        dc.DrawText(val, new Point(c.X - val.Width / 2, top + ic));
        if (named) dc.DrawText(nm, new Point(c.X - nm.Width / 2, top + ic + val.Height));
    }

    /// <summary>Deux minutes d'historique sur toute la largeur, avec la moyenne et le pic quand il y a la place.</summary>
    void Curve(DrawingContext dc, int i, double w, double h)
    {
        var (s, m, title, value) = Fit(w, h); double rad = Math.Min(Math.Min(w, h) / 2, corner * s);
        if (fill > 0) dc.DrawRoundedRectangle(panel, null, Box(0, 0, w, h), rad, rad);
        var past = Usage.Past[i]; int n = past.Count;
        int val = i == 3 ? 4 : i;      // disque : son activité, pas sa place (qui ne bouge presque pas)
        double line = title * 1.35, top = m * .8 + line + value * 1.2, bottom = h - m * .5;
        bool chips = h / s >= 115;
        if (n > 0)
        {
            double lw = 2.2 * s, y0 = top + 2 * s, y1 = chips ? h - m - title * 1.7 - 5 * s : bottom;
            // Échelle : de zéro au pic pour le processeur et le disque, resserrée autour des valeurs pour la mémoire et la température
            double max = past.Max(), min = past.Min(), lo = 0, hi = Math.Clamp(max * 1.2, .1, 1);
            if (i is 1 or 2) { double room = Math.Max(.06, (max - min) * 1.4), mid = (max + min) / 2; lo = Math.Clamp(mid - room / 2, 0, 1 - room); hi = lo + room; }
            ref var z = ref zoom[i];
            bool jump = !Motion.On || z.Hi <= 0 || rest;
            z = jump ? (lo, hi) : (z.Lo + (lo - z.Lo) * .15, z.Hi + (hi - z.Hi) * .15);
            if (y1 - y0 > lw * 3)
            {
                double late = Motion.On ? 1 - Out((Environment.TickCount64 - Usage.At) / 500.0, 3) : 0; var (zl, zh) = z;
                Point At(int k)
                {
                    double now = n < 2 ? 1 : k / (n - 1.0), was = Usage.Slid ? (k + 1) / (n - 1.0) : n < 3 ? now : k / (n - 2.0);      // place d'avant le dernier point : tout glisse vers la gauche
                    return new(w * (now + (was - now) * late), y0 + lw / 2 + (1 - Math.Clamp((past[k] - zl) / (zh - zl), 0, 1)) * (y1 - y0 - lw));
                }
                StreamGeometry Path(bool area)
                {
                    var g = new StreamGeometry();
                    using (var x = g.Open())
                    {
                        var a = At(0); if (n < 2) a.X = 0;
                        if (area) { x.BeginFigure(new Point(a.X, h), true, true); x.LineTo(a, false, false); } else x.BeginFigure(a, false, false);
                        for (int k = 1; k < n - 1; k++) { Point q = At(k), r = At(k + 1); x.QuadraticBezierTo(q, new Point((q.X + r.X) / 2, (q.Y + r.Y) / 2), !area, true); }
                        var e = At(n - 1); x.LineTo(e, !area, true);
                        if (area) x.LineTo(new Point(e.X, h), false, false);
                    }
                    g.Freeze(); return g;
                }
                var c = bare ? Theme.Ink(Tone(i), light) : Tone(i);
                dc.PushClip(new RectangleGeometry(Box(0, 0, w, h), rad, rad));
                dc.DrawGeometry(B(c, .16), null, Path(true));
                dc.DrawGeometry(null, new Pen(B(c), lw) { LineJoin = PenLineJoin.Round }, Path(false));
                dc.Pop();
            }
        }
        dc.DrawText(Txt(i == 3 ? L.T("Activité disque") : Title(i), title, text2), new Point(m, m * .8));
        dc.DrawText(Txt(val == 4 ? Say(0, Shown(4)) : Say(i, Shown(i)), value, text), new Point(m, m * .8 + line));
        if (!chips || n == 0) return;
        double px = m;
        foreach (var (name, v) in new[] { ("Moy.", past.Average()), ("Pic", past.Max()) })
        {
            var f = Txt(L.T(name) + " " + Say(i == 3 ? 0 : i, v), title * .8, text2); double pw = f.Width + 12 * s, ph = f.Height + 6 * s;
            if (px + pw > w - m + 1) break;
            dc.DrawRoundedRectangle(bare ? pill : track, null, Box(px, h - m - ph, pw, ph), Math.Min(ph / 2, corner * s), Math.Min(ph / 2, corner * s));
            dc.DrawText(f, new Point(px + 6 * s, h - m - ph + 3 * s)); px += pw + 6 * s;
        }
    }
}

/// <summary>Couleurs des widgets, rôle par rôle (noms des palettes Catppuccin) : fixes, ou tirées de l'accent du fond d'écran.</summary>
sealed record WidgetColors(Color Base, Color Surface0, Color Surface1, Color Surface2, Color Text, Color Sub, Color Blue, Color Mauve, Color Teal, Color Peach)
{
    static Color C(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    static readonly WidgetColors[] Fixed =
    {
        new(C(0x1e1e2e), C(0x313244), C(0x45475a), C(0x585b70), C(0xcdd6f4), C(0xa6adc8), C(0x89b4fa), C(0xcba6f7), C(0x94e2d5), C(0xfab387)),      // Catppuccin Mocha
        new(C(0x1a1b26), C(0x292e42), C(0x292e42), C(0x33467c), C(0xc0caf5), C(0xa9b1d6), C(0x7aa2f7), C(0xbb9af7), C(0x2ac3de), C(0xff9e64)),      // Tokyo Night
        new(C(0x2e3440), C(0x3b4252), C(0x434c5e), C(0x4c566a), C(0xd8dee9), C(0xd8dee9), C(0x81a1c1), C(0xb48ead), C(0x8fbcbb), C(0xd08770)),      // Nord
    };
    public static WidgetColors Of(int i, Color accent)
    {
        if (i >= 1 && i <= Fixed.Length) return Fixed[i - 1];
        var (h, _, _) = Theme.Hsl(accent);
        Color F(double dh, double s, double l) => Theme.FromHsl((h + dh) % 360, s, l);
        return new(F(0, .2, .09), F(0, .18, .16), F(0, .16, .24), F(0, .14, .32), F(0, .3, .91), F(0, .14, .72), F(0, .75, .78), F(0, .6, .85), F(0, .3, .76), F(60, .6, .78));
    }
}

/// <summary>Processeur, mémoire, disque système et température de la carte graphique.</summary>
static class Usage
{
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [StructLayout(LayoutKind.Sequential)] struct Mem { public uint Size, Load; public ulong Total, Free, C, D, E, F, G; }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Mem m);
    static long i0, t0;
    /// <summary>Points gardés pour la courbe : un toutes les 2 s, soit 2 minutes.</summary>
    public const int Keep = 60;
    public static long At { get; private set; } = -10000;
    public static double RamTotal, DiskUsed, Temp;      // Go, Go, °C (0 : illisible)
    /// <summary>Processeur, mémoire, température / 100, place prise sur le disque, activité du disque : de 0 à 1.</summary>
    public static readonly double[] Values = new double[5];
    public static readonly List<double>[] Past = { new(), new(), new(), new() };
    /// <summary>Historique plein : le dernier ajout a retiré le plus ancien point.</summary>
    public static bool Slid { get; private set; }
    public static bool HasBusy => disk is { IsInvalid: false } && !deaf;
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr t);
    [DllImport("kernel32")] static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, IntPtr i, int il, long[] o, int ol, out int got, IntPtr v);
    static Microsoft.Win32.SafeHandles.SafeFileHandle? disk; static bool deaf; static long idle0, when0; static readonly long[] perf = new long[13];
    /// <summary>Part du temps où le disque système travaille (compteurs de Windows, sans droits d'administrateur).</summary>
    static double Busy()
    {
        disk ??= CreateFile(@"\\.\" + Environment.SystemDirectory[..2], 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (disk.IsInvalid || deaf || !DeviceIoControl(disk, 0x70020, IntPtr.Zero, 0, perf, perf.Length * 8, out _, IntPtr.Zero)) { deaf = true; return 0; }      // IOCTL_DISK_PERFORMANCE
        long idle = perf[4], when = perf[7]; double b = when0 != 0 && when > when0 ? Math.Clamp(1 - (double)(idle - idle0) / (when - when0), 0, 1) : 0;
        idle0 = idle; when0 = when; return Math.Round(b, 2);
    }
    public static void Read()
    {
        if (Environment.TickCount64 - At < 1500) return;      // une seconde sur deux : le chiffre reste lisible
        At = Environment.TickCount64;
        bool ready = t0 != 0;
        if (GetSystemTimes(out var i, out var k, out var u))
        {
            long tot = k + u;      // le temps « noyau » comprend déjà le repos
            if (ready && tot > t0) Values[0] = Math.Round(Math.Clamp(1 - (double)(i - i0) / (tot - t0), 0, 1), 2);
            i0 = i; t0 = tot;
        }
        const double G = 1 << 30;
        var m = new Mem { Size = (uint)Marshal.SizeOf<Mem>() };
        if (GlobalMemoryStatusEx(ref m) && m.Total > 0) { RamTotal = m.Total / G; Values[1] = Math.Round((m.Total - m.Free) / (double)m.Total, 3); }
        Temp = Gpu.Temp(); Values[2] = Math.Clamp(Math.Round(Temp) / 100, 0, 1);
        try { var d = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory)!); DiskUsed = (d.TotalSize - d.TotalFreeSpace) / G; Values[3] = Math.Round(1 - (double)d.TotalFreeSpace / d.TotalSize, 2); } catch { }
        Values[4] = Busy();
        if (!ready) return;      // le processeur se mesure entre deux lectures : pas de faux 0 dans l'historique
        Slid = Past[0].Count >= Keep;
        for (int j = 0; j < 4; j++) { if (Slid) Past[j].RemoveAt(0); Past[j].Add(Values[j == 3 ? 4 : j]); }
    }
}

/// <summary>Température de la carte graphique, donnée par Windows à tout programme (comme dans le Gestionnaire des tâches).
/// Celle du processeur demanderait un pilote ou les droits d'administrateur.</summary>
static class Gpu
{
    [StructLayout(LayoutKind.Sequential)] struct Info { public uint Handle; public int LuidLow, LuidHigh; public uint Sources; public int Precise; }
    [StructLayout(LayoutKind.Sequential)] struct List { public uint Count; public IntPtr Items; }
    [StructLayout(LayoutKind.Sequential)] struct Perf { public uint Index; public ulong MemClock, MemMax, MemMaxOc, MemBand, Pcie; public uint Fan, Power, Temp; public byte State; }
    [StructLayout(LayoutKind.Sequential)] struct Query { public uint Handle; public int Type; public IntPtr Data; public uint Size; }
    [DllImport("gdi32")] static extern int D3DKMTEnumAdapters2(ref List l);
    [DllImport("gdi32")] static extern int D3DKMTQueryAdapterInfo(ref Query q);
    [DllImport("gdi32")] static extern int D3DKMTCloseAdapter(ref uint handle);
    static uint card; static long tried = -60000;

    static readonly int size = Marshal.SizeOf<Perf>(); static readonly IntPtr data = Marshal.AllocHGlobal(size);
    static double Ask(uint handle)
    {
        Marshal.StructureToPtr(new Perf(), data, false);
        var q = new Query { Handle = handle, Type = 62, Data = data, Size = (uint)size };      // KMTQAITYPE_ADAPTERPERFDATA
        return D3DKMTQueryAdapterInfo(ref q) == 0 && Marshal.PtrToStructure<Perf>(data).Temp is > 0 and < 1500 and var t ? t / 10.0 : 0;
    }
    /// <summary>En °C, ou 0 si aucune carte ne la donne.</summary>
    public static double Temp()
    {
        try
        {
            if (card != 0) { double t = Ask(card); if (t > 0) return t; D3DKMTCloseAdapter(ref card); card = 0; }      // pilote mis à jour : la carte est recherchée
            if (Environment.TickCount64 - tried < 60000) return 0;
            tried = Environment.TickCount64;
            var l = new List(); if (D3DKMTEnumAdapters2(ref l) != 0 || l.Count == 0) return 0;
            int step = Marshal.SizeOf<Info>(); l.Items = Marshal.AllocHGlobal((int)l.Count * step); double found = 0;
            try
            {
                if (D3DKMTEnumAdapters2(ref l) != 0) return 0;
                for (int i = 0; i < l.Count; i++)
                {
                    uint h = Marshal.PtrToStructure<Info>(l.Items + i * step).Handle;
                    if (card == 0 && Ask(h) is > 0 and var t) { card = h; found = t; } else D3DKMTCloseAdapter(ref h);
                }
            }
            finally { Marshal.FreeHGlobal(l.Items); }
            return found;
        }
        catch (Exception ex) { Log.Ex("Température", ex); return 0; }
    }
}
