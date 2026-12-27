using System.Globalization;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WallSwitch;

/// <summary>Animations : courtes, avec un seul amorti. Coupées par Paramètres > Général > Animations.</summary>
static class Motion
{
    public static bool On = true;
    // Personnalité : « calme et précis » (Premium, aucun dépassement). Trois constantes pour toute l'application :
    // 1. Courbe signature : Out (quint, décélère : vite puis lent) pour tout ce qui entre ou se pose ; In (accélère) pour ce qui part ;
    //    Flow (sinus, doux aux deux bouts) pour les fondus sur place et la barre latérale qui se plie (Side). Seul le rond des interrupteurs garde un léger ressort.
    // 2. Trois durées : Quick (survol, appui, interrupteur), Standard (pages, cartes), Slow (galerie, liste déroulante, pastille).
    //    Une sortie dure les 2/3 de son entrée (l'entrée est 1,5 fois plus longue : on regarde ce qui arrive). Reveal : fondu du fond d'écran.
    // 3. Entrée : fondu + montée de Rise px ; plusieurs éléments arrivent en cascade, le principal d'abord, Stagger ms d'écart, 4 crans au plus.
    public const int Quick = 150, Standard = 280, Slow = 420, Reveal = 650, Stagger = 30, StaggerSteps = 4;      // cascade : 280 + 4 × 30 = 400 ms au total
    public const double Rise = 12;
    public static int ExitOf(int enter) => enter * 2 / 3;
    // Réglages (Paramètres › Général) : vitesse globale et familles d'animations qu'on peut couper une à une
    public static readonly double[] Speeds = { 1.4, 1, 0.7 };      // lente, normale, rapide
    public static double Speed = 1;
    public static bool CascadeOn = true, PressOn = true, RecedeOn = true, WallFadeOn = true;
    public static void Apply(Config c) { On = c.Animations; Speed = Speeds[Math.Clamp(c.AnimSpeed, 0, 2)]; CascadeOn = c.AnimCascade; PressOn = c.AnimPress; RecedeOn = c.AnimRecede; WallFadeOn = c.AnimWallFade; }
    /// <summary>Instant où un mouvement décéléré « se pose » à l'œil (90 % du trajet) : le son tombe là.</summary>
    public static int Land(int ms) => On ? (int)(ms * Speed * .35) : 0;
    public static readonly IEasingFunction Out = Frozen(new QuinticEase { EasingMode = EasingMode.EaseOut }),
        In = Frozen(new CubicEase { EasingMode = EasingMode.EaseIn }),
        Flow = Frozen(new SineEase { EasingMode = EasingMode.EaseInOut });
    static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }
    // Mesure : WALLSWITCH_FPS=1 note dans le journal les images par seconde de chaque transition
    static readonly bool Fps = Environment.GetEnvironmentVariable("WALLSWITCH_FPS") == "1";
    internal static void Measure(string what, int ms)
    {
        if (!Fps) return;
        int n = 0; var sw = System.Diagnostics.Stopwatch.StartNew();
        EventHandler h = (_, _) => n++;
        CompositionTarget.Rendering += h;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); CompositionTarget.Rendering -= h; Log.Write($"Images/s {what} : {n * 1000.0 / sw.ElapsedMilliseconds:0}"); };
        t.Start();
    }
    // WALLSWITCH_FPS=1 : durée de chaque étape d'une application de fond, et sur quel fil elle tourne
    internal static void Step(string what, System.Diagnostics.Stopwatch sw)
    {
        if (Fps) Log.Write($"{DateTime.Now:HH:mm:ss.fff} Application · {what} : {sw.ElapsedMilliseconds} ms ({(Application.Current?.Dispatcher.CheckAccess() == true ? "fil UI" : "arrière-plan")})");
        sw.Restart();
    }
    // WALLSWITCH_FPS=1 : une ligne chaque fois que le fil de l'interface reste bloqué plus de 100 ms
    internal static void Watchdog()
    {
        if (!Fps) return;
        var sw = System.Diagnostics.Stopwatch.StartNew(); long last = 0;
        var t = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
        t.Tick += (_, _) => { long now = sw.ElapsedMilliseconds; if (now - last > 150) Log.Write($"{DateTime.Now:HH:mm:ss.fff} Interface bloquée {now - last - 50} ms"); last = now; };
        t.Start();
    }
    /// <summary>Durée pour les modèles XAML : nulle quand les animations sont coupées.</summary>
    public static string Dur(int ms) => On ? TimeSpan.FromMilliseconds(ms * Speed).ToString(@"h\:m\:s\.fff") : "0:0:0";
    public static void Run<T>(T target, DependencyProperty p, double from, double to, int ms, Action? done = null, IEasingFunction? ease = null) where T : DependencyObject, IAnimatable
    {
        if (!On) { target.BeginAnimation(p, null); target.SetValue(p, to); done?.Invoke(); return; }
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms * Speed)) { EasingFunction = ease ?? Out };
        if (done != null) a.Completed += (_, _) => done();
        target.BeginAnimation(p, a);
    }
    /// <summary>Barre latérale qui se plie ou se déplie : une seule largeur animée, tout ce qu'elle contient reste calé à gauche et se dévoile.</summary>
    public static void Side(FrameworkElement e, double from, double to) => Run(e, FrameworkElement.WidthProperty, from, to, Standard, null, Flow);
    /// <summary>Flou pendant le mouvement seulement : il masque les saccades, puis disparaît (aucun coût au repos).</summary>
    static void Blur(UIElement e, double from, double to, int ms, IEasingFunction ease)
    {
        var b = new System.Windows.Media.Effects.BlurEffect { Radius = from, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        e.Effect = b;
        Run(b, System.Windows.Media.Effects.BlurEffect.RadiusProperty, from, to, ms, () => { if (to == 0 && e.Effect == b) e.Effect = null; }, ease);
    }
    /// <summary>Anime « p » de « from » vers sa valeur normale après « step » crans de cascade, puis rend la propriété libre
    /// (la valeur normale réapparaît : opacité, position du carrousel…). Avant son tour, l'élément attend en « from » (pas d'éclair).</summary>
    public static void Arrive<T>(T target, DependencyProperty p, double from, double to, int step, int ms = Standard) where T : DependencyObject, IAnimatable
    {
        if (!On) return;
        var wait = TimeSpan.FromMilliseconds(Math.Min(step, StaggerSteps) * Stagger * Speed);
        var a = new DoubleAnimationUsingKeyFrames { Duration = wait + TimeSpan.FromMilliseconds(ms * Speed) };
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(wait)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(a.Duration.TimeSpan), Out));
        a.Completed += (_, _) => target.BeginAnimation(p, null);
        target.BeginAnimation(p, a);
    }
    /// <summary>Entrée en cascade des enfants d'un panneau : fondu + montée de Rise (sens : +1 du bas, -1 du haut), le premier d'abord.</summary>
    public static void Cascade(Panel panel, int dir = 1)
    {
        if (!On || !CascadeOn) return;
        int i = 0;
        foreach (UIElement c in panel.Children)
        {
            if (c.Visibility != Visibility.Visible) continue;
            var tt = new TranslateTransform(); c.RenderTransform = tt;
            Arrive(c, UIElement.OpacityProperty, 0, 1, i);
            Arrive(tt, TranslateTransform.YProperty, Rise * dir, 0, i++);
        }
        Measure("cascade " + panel.GetType().Name, Standard + StaggerSteps * Stagger);
    }
    /// <summary>Appui sur un bouton : il s'enfonce un peu (0,97), puis revient en place au relâchement. Pour tous les Button de l'application.</summary>
    public static void HookPress()
    {
        static void Press(object s, bool down)
        {
            if (!On || !PressOn || s is not Button b) return;
            if (b.RenderTransform == Transform.Identity) { b.RenderTransformOrigin = new Point(.5, .5); b.RenderTransform = new ScaleTransform(1, 1); }
            if (b.RenderTransform is not ScaleTransform st || st.IsFrozen) return;
            double to = down ? .97 : 1; int ms = down ? ExitOf(Quick) : Quick;
            Run(st, ScaleTransform.ScaleXProperty, st.ScaleX, to, ms);
            Run(st, ScaleTransform.ScaleYProperty, st.ScaleY, to, ms);
        }
        var bb = typeof(System.Windows.Controls.Primitives.ButtonBase);
        EventManager.RegisterClassHandler(bb, UIElement.PreviewMouseLeftButtonDownEvent, new RoutedEventHandler((s, _) => Press(s, true)), true);
        EventManager.RegisterClassHandler(bb, UIElement.PreviewMouseLeftButtonUpEvent, new RoutedEventHandler((s, _) => Press(s, false)), true);
        EventManager.RegisterClassHandler(bb, UIElement.MouseLeaveEvent, new RoutedEventHandler((s, _) => Press(s, false)), true);
    }
    /// <summary>Sortie : plus courte, accélère, glisse de « dy » et se floute.</summary>
    public static void Exit(UIElement e, double dy, Action done, int ms = Quick * 2 / 3)
    {
        if (!On) { done(); return; }
        var tt = new TranslateTransform();
        e.RenderTransform = tt; e.IsHitTestVisible = false;
        Run(tt, TranslateTransform.YProperty, 0, dy, ms, null, In);
        Run(e, UIElement.OpacityProperty, e.Opacity, 0, ms, done, In);
        Blur(e, 0, 6, ms, In);
        Measure("sortie " + e.GetType().Name, ms);
    }
    /// <summary>Retrait vers l'arrière (galerie qui laisse voir le bureau) ou retour, sans dépassement.</summary>
    public static void Recede(FrameworkElement e, bool away, Action? done = null)
    {
        if (!On) { e.Opacity = away ? 0 : 1; done?.Invoke(); return; }
        if (e.RenderTransform is not ScaleTransform st) { st = new ScaleTransform(1, 1); e.RenderTransform = st; e.RenderTransformOrigin = new Point(.5, .5); }
        double s0 = away ? 1 : .96, s1 = away ? .96 : 1; int ms = away ? ExitOf(Slow) : Slow;
        var ease = away ? In : Out;      // retour de la galerie : sans rebond
        Run(st, ScaleTransform.ScaleXProperty, s0, s1, ms, null, ease);
        Run(st, ScaleTransform.ScaleYProperty, s0, s1, ms, null, ease);
        Run(e, UIElement.OpacityProperty, away ? 1 : 0, away ? 0 : 1, ms, done, away ? In : Out);
        Blur(e, away ? 0 : 8, away ? 8 : 0, ms, away ? In : Out);
        Measure(away ? "retrait galerie" : "retour galerie", ms);
    }
}
/// <summary>Fenêtre des paramètres. Les réglages (contrôles et pages) sont décrits une seule fois ;
/// chaque style visuel (Theme.Styles) a sa mise en page (RenderCyber, RenderVerre…). L'apparence s'applique en direct (Preview).</summary>
class MainWindow : Window
{
    // Description des pages : un réglage = titre, description (texte en bulle, ou TextBlock mis à jour affiché sous le titre), contrôle, large ou non
    record Item(string Title, object? Desc, UIElement? Ctrl, bool Wide = false, bool Card = false);      // Desc texte : bulle au survol ; Card : dans sa propre carte, même sans titre
    record Section(string Title, string Glyph, Item[] Items, bool Editor = false);      // Editor : visible seulement quand l'éditeur de thème est ouvert
    record PageDef(string Name, string Glyph, Section[] Sections);

    static readonly int[] Intervals = { 5, 10, 15, 30, 60, 120, 240, 720, 1440 };
    static readonly int[] CacheSizes = { 100, 250, 500, 1000, 2000, 5000 };
    static readonly string[] Swatches = { "#FFFFFF", "#181822", "#0C0C0E", "#F3F4F8", "#2B2B36", "#0078D4", "#8764B8", "#E3008C", "#10893E", "#FF8C00" };
    const string Icons = "Segoe Fluent Icons, Segoe MDL2 Assets";

    readonly Config cfg;
    readonly HotkeyHost hotkeys;
    readonly Rotation rot;
    readonly TextBox weFolder = new(), folder = new();
    readonly TextBlock weInfo = new(), info = new(), cacheInfo = new();
    readonly Slider blur = new() { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 20, TickFrequency = 5, IsSnapToTickEnabled = true, Width = 200, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock blurLbl = ValueLbl();
    readonly ComboBox style = Combo(), fit = Combo(), uiScale = Combo();
    static readonly int[] UiScales = { 80, 90, 100, 110, 125, 150, 175, 200 };
    readonly CheckBox startup = Switch(), accent = Switch(), animations = Switch(), winColors = Switch(), ambiance = Switch(), bgStart = Switch(), sounds = Switch();
    readonly CheckBox animCascade = Switch(), animPress = Switch(), animRecede = Switch(), animWallFade = Switch();
    readonly ComboBox animSpeed = Combo();
    readonly Slider soundVol = new() { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 20, TickFrequency = 5, IsSnapToTickEnabled = true, Width = 200, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock soundVolLbl = ValueLbl();
    StackPanel soundVolBox = null!;
    readonly TextBlock msg = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly Dictionary<string, TextBox> keys = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly DispatcherTimer autoSave = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool dirty;                                          // un champ texte a changé et n'est pas encore enregistré
    int infoVer;

    // Rotation
    readonly CheckBox rotOn = Switch(), rotShuffle = Switch(), rotPerScreen = Switch(), dayNight = Switch(), pauseFull = Switch(), pauseBattery = Switch();
    readonly ComboBox rotEvery = Combo(), rotSrc = Combo(), minRes = Combo(), orient = Combo(), cacheMax = Combo();
    readonly TextBox dayFolder = new(), nightFolder = new();
    readonly TextBox dayStart = new() { Width = 70, TextAlignment = TextAlignment.Center }, nightStart = new() { Width = 70, TextAlignment = TextAlignment.Center };

    // Doublons
    readonly TextBlock dupInfo = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    readonly Button dupDelete = new() { Content = L.T("Mettre les doublons à la corbeille"), Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    List<List<string>>? dups;
    CancellationTokenSource? dupCts;

    // Apparence : « look » est le thème en cours de modification (aperçu en direct, enregistré automatiquement).
    // « other » est l'autre thème quand galerie et paramètres ont chacun le leur ; editGallery : l'éditeur modifie celui de la galerie.
    Look look, other;
    int current;
    bool compact, loading, same, editorOpen, editGallery;
    string rendered = "";                               // vide tant que la page n'a pas été dessinée
    readonly List<Action> loaders = new();              // recopient « look » dans les contrôles d'apparence
    readonly HashSet<TextBox> badColors = new();
    readonly CheckBox compactBox = Switch(), sameBox = Switch();

    readonly TextBlock contrast = new() { TextWrapping = TextWrapping.Wrap };
    readonly StackPanel pickers = new();                // vignettes des styles et des thèmes
    readonly StackPanel editorRow = new() { Orientation = Orientation.Horizontal };
    readonly Button editorBtn = Btn("Modifier le thème"), createBtn = Btn("Créer un thème");
    readonly List<(Border B, bool First, bool Last)> panelCards = new();
    int shownPage = -1, pageDir = 1; UIElement? shownCol; ScrollViewer? scroller;
    // Pastille de la page active : elle glisse d'une ligne à l'autre en s'étirant (le bord avant part le premier, l'arrière rattrape).
    // Survit à la reconstruction de la barre : sa position se recalcule depuis l'heure du clic.
    Border? pill; double rowH = 44; int pillFrom, pillTo = -1; long pillStart; bool pillTicking;
    static int PillMs => (int)(Motion.Slow * Motion.Speed);
    void Slide(int from, int to)
    {
        if (pillTo >= 0 && Environment.TickCount64 - pillStart < PillMs) from = pillTo;      // clic pendant un glissement : repart de la ligne visée
        pillFrom = from; pillTo = to; pillStart = Environment.TickCount64;
        if (!pillTicking && Motion.On) { pillTicking = true; CompositionTarget.Rendering += PillTick; }
        PillAt(pillStart);
    }
    void PillTick(object? s, EventArgs e)
    {
        long now = Environment.TickCount64;
        PillAt(now);
        if (now - pillStart >= PillMs || !IsLoaded) { CompositionTarget.Rendering -= PillTick; pillTicking = false; }
    }
    void PillAt(long now)
    {
        if (pill == null) return;
        int to = pillTo < 0 ? current : pillTo;
        double t = Motion.On ? Math.Clamp((now - pillStart) / (double)PillMs, 0, 1) : 1;
        static double Q(double x) => 1 - Math.Pow(1 - Math.Clamp(x, 0, 1), 5);      // quint : décélère
        double lead = Q(t * 1.6), trail = Q(t);      // bord avant plus rapide : la pastille s'étire puis se reforme
        double a = pillFrom + (to - pillFrom) * lead, b = pillFrom + (to - pillFrom) * trail;
        double top = Math.Min(a, b) * rowH + 2, bottom = Math.Max(a, b) * rowH + rowH - 2;
        if (t >= 1) { top = to * rowH + 2; bottom = top + rowH - 4; }
        Canvas.SetTop(pill, top); pill.Height = bottom - top;
    }      // page déjà affichée : pas de nouvelle animation d'entrée quand elle est seulement redessinée      // cartes des réglages : arrondi relu à chaque aperçu
    readonly ComboBox editTarget = Combo();
    readonly ComboBox lang = Combo();
    public static Action? OpenGallery;                 // ouvre la galerie : fourni par Program
    public static Action<Func<string, Task>>? ChooseInGallery;      // ouvre la galerie pour choisir une image (reçoit le fichier) : fourni par Program
    bool resetDone;      // paramètres rétablis : la fermeture ne réécrit pas les anciennes valeurs des contrôles
    static bool reopenMax;      // la fenêtre reconstruite (langue, animations) reste en plein écran si elle l'était
    void Rebuild() { reopenMax = WindowState == WindowState.Maximized; Close(); Reopen?.Invoke("Général"); }
    public static Action<string>? Reopen;              // rouvre la fenêtre (changement de langue) : fourni par Program
    PageDef[] pages = Array.Empty<PageDef>();

    Look SLook => editGallery ? other : look;           // thème des paramètres
    Look GLook => same ? look : editGallery ? look : other;      // thème de la galerie

    // ---------- Petites briques ----------
    static ComboBox Combo() => new() { MinWidth = 220 };
    internal static Button Btn(string t) => new() { Content = L.T(t), Padding = new Thickness(14, 5, 14, 5) };
    static T Res<T>(T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }
    internal static TextBlock Small(TextBlock tb)
    {
        tb.TextWrapping = TextWrapping.Wrap;
        if (tb.Margin == default) tb.Margin = new Thickness(0, 2, 0, 0);      // une marge donnée par l'appelant est gardée
        tb.SetResourceReference(TextBlock.ForegroundProperty, "WsText2"); tb.SetResourceReference(TextBlock.FontSizeProperty, "WsSmall");
        return tb;
    }
    /// <summary>Logo de l'appli (C:\Projets\Jirynum\logo\jirynum-couleur.svg, mêmes tracés) : deux montagnes et un soleil, sans fond. Cadre de 256 px.</summary>
    internal static DrawingImage LogoImage()
    {
        static Brush Down(string a, string b) { var g = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), 90); g.Freeze(); return g; }
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 256, 256))));      // garde le cadre : le dessin ne se recentre pas
        g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xAE, 0xB9, 0xF4)), null, Geometry.Parse("M134 221 L184 134 Q190 124 196 134 L234.5 184 A37 37 0 0 1 197.5 221 Z")));
        g.Children.Add(new GeometryDrawing(Down("#6F82E6", "#4B4FA8"), null, Geometry.Parse("M35 184 L92 110 Q100 100 108 110 L190 221 H72 A37 37 0 0 1 35 184 Z")));
        g.Children.Add(new GeometryDrawing(new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#FFD98A"), (Color)ColorConverter.ConvertFromString("#FFA978"), 45), null, new EllipseGeometry(new Point(70, 74), 16, 16)));
        var d = new DrawingImage(g); d.Freeze();
        return d;
    }

    /// <summary>Logo en fichier .ico (PNG 256 px dans un en-tête ICO) pour les raccourcis du Bureau et du menu Démarrer : l'exe n'a pas d'icône à lui.</summary>
    internal static string LogoIco()
    {
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(LogoBitmap(256)));
        using var ms = new MemoryStream(); enc.Save(ms); var png = ms.ToArray();
        var path = System.IO.Path.Combine(Core.AppDir, "WallSwitch.ico");
        using var w = new BinaryWriter(File.Create(path));
        w.Write((short)0); w.Write((short)1); w.Write((short)1);      // en-tête : icône, 1 image
        w.Write(0); w.Write((short)1); w.Write((short)32); w.Write(png.Length); w.Write(22);      // 256 × 256 (0, 0), 32 bits, taille, PNG à l'octet 22
        w.Write(png);
        return path;
    }

    /// <summary>Logo en image 32 px (icône des fenêtres dans la barre des tâches, et de la zone de notification).</summary>
    internal static System.Windows.Media.Imaging.BitmapSource LogoBitmap(int px = 32)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawImage(LogoImage(), new Rect(0, 0, px, px));
        var rt = new System.Windows.Media.Imaging.RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        rt.Render(dv); rt.Freeze();
        return rt;
    }
    internal static TextBlock Glyph(string g, double size) => new() { Text = g, FontFamily = new FontFamily(Icons), FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Retire un contrôle de son parent actuel : les contrôles sont réutilisés d'un design à l'autre.</summary>
    static FrameworkElement Take(UIElement e)
    {
        switch (LogicalTreeHelper.GetParent(e) ?? VisualTreeHelper.GetParent(e))
        {
            case Panel p: p.Children.Remove(e); break;
            case Decorator d: d.Child = null; break;
            case ContentControl cc: cc.Content = null; break;
        }
        return (FrameworkElement)e;
    }

    const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
    internal static ControlTemplate Tpl(string xaml) => (ControlTemplate)XamlReader.Parse(xaml);

    // Interrupteur : piste arrondie, pastille qui glisse, couleur d'accent quand il est activé
    static ControlTemplate SwitchTpl => Tpl(      // le rond glisse d'un côté à l'autre (durée nulle sans animations)
        $"<ControlTemplate {Ns} TargetType='CheckBox'><Grid Background='Transparent' Width='40' Height='20'>" +
        "<Border x:Name='track' CornerRadius='10' BorderThickness='1' Background='{DynamicResource WsField}' BorderBrush='{DynamicResource WsText2}'/>" +
        "<Ellipse x:Name='knob' Width='12' Height='12' HorizontalAlignment='Left' Margin='4,0,0,0' Fill='{DynamicResource WsText2}'><Ellipse.RenderTransform><TranslateTransform/></Ellipse.RenderTransform></Ellipse></Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='knob' Property='Width' Value='14'/><Setter TargetName='knob' Property='Height' Value='14'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='track' Property='BorderBrush' Value='{DynamicResource WsText}'/></Trigger>" +
        $"<Trigger Property='IsChecked' Value='True'>{Anim("knob", "(UIElement.RenderTransform).(TranslateTransform.X)", 20, 0, Motion.Quick)}<Setter TargetName='track' Property='Background' Value='{{DynamicResource WsAccent}}'/>" +
        "<Setter TargetName='track' Property='BorderBrush' Value='{DynamicResource WsAccent}'/><Setter TargetName='knob' Property='Fill' Value='{DynamicResource WsOnAccent}'/></Trigger>" +
        "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.4'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>");
    internal static CheckBox Switch()
    {
        var c = new CheckBox { Template = SwitchTpl, Cursor = Cursors.Hand, MinWidth = 0, MinHeight = 0, Width = 40, Height = 20, Padding = new Thickness(0) };
        c.Click += (_, _) => Sfx.Play(c.IsChecked == true ? Sfx.Kind.On : Sfx.Kind.Off, Motion.Land(Motion.Quick + 80));      // le son tombe quand le rond se pose
        return c;
    }

    // Navigation : lignes de 40 px, arrondi des boutons ; survol = fond neutre, page active = fond teinté de l'accent (les deux ne se confondent pas)
    internal static string NavXaml => NavXamlH(40);
    internal static string NavXamlH(int h, bool slide = false) =>      // slide : la page active est marquée par la pastille qui glisse (paramètres), pas par le modèle      // méthode : la durée des fondus suit le réglage « Animations » ; h = hauteur des lignes (compact : plus basse)
        $"<ControlTemplate {Ns} TargetType='RadioButton'><Grid Background='Transparent' Height='{h}' Margin='12,2'>" +
        "<Border x:Name='hov' CornerRadius='{DynamicResource WsButtonRadius}' Background='{DynamicResource WsField}' Opacity='0'/>" +
        "<Border x:Name='sel' CornerRadius='{DynamicResource WsButtonRadius}' Background='{DynamicResource WsAccentSoft}' Opacity='0'/>" +
        "<Border x:Name='bg' CornerRadius='{DynamicResource WsButtonRadius}' BorderBrush='Transparent' BorderThickness='1'/>" +
        "<ContentPresenter x:Name='cp' Margin='16,0,12,0' VerticalAlignment='Center' TextElement.Foreground='{DynamicResource WsText2}'/></Grid>" +
        "<ControlTemplate.Triggers>" +
        $"<Trigger Property='IsMouseOver' Value='True'>{Fade("hov", 1, Motion.Quick)}<Setter TargetName='cp' Property='TextElement.Foreground' Value='{{DynamicResource WsText}}'/></Trigger>" +
        $"<Trigger Property='IsChecked' Value='True'>{(slide ? "<Setter TargetName='hov' Property='Visibility' Value='Hidden'/>" : Fade("sel", 1, Motion.Quick))}<Setter TargetName='cp' Property='TextElement.Foreground' Value='{{DynamicResource WsText}}'/><Setter TargetName='cp' Property='TextElement.FontWeight' Value='SemiBold'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bg' Property='BorderBrush' Value='{DynamicResource WsAccent}'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";

    /// <summary>Déclencheur XAML : anime une propriété vers « to » à l'entrée, et la ramène à « back » à la sortie.</summary>
    static string Anim(string target, string prop, double to, double back, int ms)
    {
        bool spring = prop.Contains("Translate");      // interrupteurs : ressort avec léger dépassement, dans les deux sens
        string Ease(bool enter) => spring ? "<BackEase EasingMode='EaseOut' Amplitude='0.35'/>" : enter ? "<QuinticEase EasingMode='EaseOut'/>" : "<CubicEase EasingMode='EaseIn'/>";
        string Step(string kind, double v, int d, bool enter) =>
            $"<Trigger.{kind}><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName='{target}' Storyboard.TargetProperty='{prop}' To='{v.ToString(CultureInfo.InvariantCulture)}' Duration='{Motion.Dur(d)}'><DoubleAnimation.EasingFunction>{Ease(enter)}</DoubleAnimation.EasingFunction></DoubleAnimation></Storyboard></BeginStoryboard></Trigger.{kind}>";
        return Step("EnterActions", to, spring ? ms + 80 : ms, true) + Step("ExitActions", back, spring ? ms + 80 : Motion.ExitOf(ms), false);      // ressort : un peu plus long pour se poser
    }
    static string Fade(string target, double to, int ms) => Anim(target, "Opacity", to, 0, ms);

    static readonly string GalleryBtnXaml =
        $"<ControlTemplate {Ns} TargetType='Button'><Border x:Name='bg' RenderTransformOrigin='.5,.5' Background='{{DynamicResource WsAccentSoft}}' CornerRadius='{{DynamicResource WsButtonRadius}}' Height='{{TemplateBinding Height}}' BorderThickness='2' BorderBrush='Transparent'>" +
        "<ContentPresenter VerticalAlignment='Center' TextElement.Foreground='{DynamicResource WsText}'/></Border><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Opacity' Value='.85'/></Trigger>" +
        
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bg' Property='BorderBrush' Value='{DynamicResource WsAccent}'/></Trigger>" +      // contour seulement au clavier (Tab)
        "</ControlTemplate.Triggers></ControlTemplate>";

    // Pastille de thème cliquable
    static readonly ControlTemplate TileTpl = Tpl($"<ControlTemplate {Ns} TargetType='Button'><ContentPresenter x:Name='cp'/><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='cp' Property='Opacity' Value='.88'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");

    RadioButton Tab(string xaml, object content, int i, string name)
    {
        var rb = new RadioButton { Template = Tpl(xaml), Content = content, GroupName = "pages", IsChecked = i == current, Cursor = Cursors.Hand, FocusVisualStyle = null,
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };      // le style Fluent impose une largeur minimale
        AutomationProperties.SetName(rb, name);
        rb.Checked += (_, _) =>
        {
            if (current == i) return;
            pageDir = i > current ? 1 : -1; Slide(current, i); current = i;      // son : le clic commun (Sfx.HookClicks)
            if (shownCol != null && Motion.On) { var old = shownCol; shownCol = null; Motion.Exit(old, -Motion.Rise * pageDir, () => Dispatcher.BeginInvoke(Render)); }      // l'ancienne page part dans le sens opposé
            else Dispatcher.BeginInvoke(Render);
        };      // différé : l'onglet est remplacé pendant le rendu
        return rb;
    }

    public MainWindow(Config c, HotkeyHost h, Rotation r, string page)
    {
        cfg = c; hotkeys = h; rot = r;
        look = Theme.SettingsLook(c).Clone(); other = Theme.GalleryLook(c).Clone();
        same = c.SameStyle; compact = c.Compact;
        Title = "Jirynum"; Width = 1040; Height = 740; MinWidth = 760; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (reopenMax) { WindowState = WindowState.Maximized; reopenMax = false; }

        folder.Text = c.Folder; weFolder.Text = c.WeFolder;
        startup.IsChecked = c.Startup; accent.IsChecked = c.Accent; animations.IsChecked = c.Animations; sounds.IsChecked = c.Sounds; winColors.IsChecked = c.WindowsColors; ambiance.IsChecked = c.Ambiance; bgStart.IsChecked = c.StartInBackground;
        void BgShown() => bgStart.Visibility = startup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;      // la ligne suit (voir Items)
        BgShown(); startup.Checked += (_, _) => BgShown(); startup.Unchecked += (_, _) => BgShown();
        void AnimChanged()      // les modèles animés sont lus à la construction : la fenêtre est reconstruite, comme pour la langue
        {
            if (!IsLoaded || (animations.IsChecked == true) == cfg.Animations) return;
            cfg.Animations = Motion.On = animations.IsChecked == true;
            Save();
            Dispatcher.BeginInvoke(() => { Rebuild(); });
        }
        animations.Checked += (_, _) => AnimChanged(); animations.Unchecked += (_, _) => AnimChanged();
        sounds.Click += (_, _) => { cfg.Sounds = Sfx.On = sounds.IsChecked == true; Save(); Sfx.Play(Sfx.Kind.On); VolShown(); };      // le son de l'interrupteur confirme qu'ils reviennent
        // Sons et animations : volume, vitesse, familles d'animations (cachés quand les sons ou les animations sont coupés)
        soundVolBox = new StackPanel { Orientation = Orientation.Horizontal, Children = { soundVolLbl, soundVol } };
        soundVol.Value = Math.Clamp(c.SoundVolume, 0, 100); soundVolLbl.Text = soundVol.Value + " %";
        AutomationProperties.SetName(soundVol, L.T("Volume des sons"));
        soundVol.ValueChanged += (_, _) => { soundVolLbl.Text = soundVol.Value + " %"; Sfx.Volume = soundVol.Value / 100; Sfx.Play(Sfx.Kind.Clic); };      // on entend le volume choisi
        void VolShown() => soundVolBox.Visibility = sounds.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;      // la ligne suit (voir Items)
        VolShown();
        animSpeed.ItemsSource = new[] { "Lente", "Normale", "Rapide" }.Select(L.T).ToArray();
        animSpeed.SelectedIndex = Math.Clamp(c.AnimSpeed, 0, 2);
        animCascade.IsChecked = c.AnimCascade; animPress.IsChecked = c.AnimPress; animRecede.IsChecked = c.AnimRecede; animWallFade.IsChecked = c.AnimWallFade;
        foreach (var e in new FrameworkElement[] { animSpeed, animCascade, animPress, animRecede, animWallFade }) e.Visibility = c.Animations ? Visibility.Visible : Visibility.Collapsed;      // sans animations : rien à régler (la fenêtre est reconstruite au changement)
        style.ItemsSource = Overlay.StyleNames.Select(L.T).ToArray();
        style.SelectedIndex = Math.Clamp(c.Style, 0, Overlay.Styles.Length - 1);
        blur.Value = Math.Clamp(c.BlurLevel, 0, 100); blurLbl.Text = blur.Value + " %";
        AutomationProperties.SetName(blur, L.T("Flou de l'arrière-plan"));
        blur.ValueChanged += (_, _) => blurLbl.Text = blur.Value + " %";
        fit.ItemsSource = Walls.FitNames.Select(L.T).ToArray();
        fit.SelectedIndex = Math.Clamp(c.Fit, 0, Walls.Fits.Length - 1);
        rotOn.IsChecked = c.RotateOn; rotShuffle.IsChecked = c.RotateShuffle; rotPerScreen.IsChecked = c.RotatePerMonitor;
        rotEvery.ItemsSource = Intervals.Select(m => L.T(Every(m))).ToArray();
        int ri = Array.IndexOf(Intervals, c.RotateMinutes);
        rotEvery.SelectedIndex = ri >= 0 ? ri : 3;
        FillRotSrc();
        pauseFull.IsChecked = c.PauseFullscreen; pauseBattery.IsChecked = c.PauseOnBattery;
        dayNight.IsChecked = c.DayNightOn; dayFolder.Text = c.DayFolder; nightFolder.Text = c.NightFolder;
        dayStart.Text = c.DayStart; nightStart.Text = c.NightStart;
        minRes.ItemsSource = Core.Resolutions.Select(x => L.T(x.Name)).ToArray();
        minRes.SelectedIndex = Math.Clamp(c.MinRes, 0, Core.Resolutions.Length - 1);
        orient.ItemsSource = Core.Orientations.Select(L.T).ToArray();
        string[] langs = { "", "fr", "en" };
        lang.ItemsSource = new[] { L.T("Automatique (langue de Windows)"), "Français", "English" };
        lang.SelectedIndex = Math.Max(0, Array.IndexOf(langs, c.Language));
        lang.SelectionChanged += (_, _) =>
        {
            if (!IsLoaded || langs[lang.SelectedIndex] == cfg.Language) return;
            cfg.Language = langs[lang.SelectedIndex];
            Save(); L.Set(cfg.Language); Core.DesktopMenu();
            Dispatcher.BeginInvoke(() => { Rebuild(); });      // toute la fenêtre est reconstruite dans la nouvelle langue
        };
        orient.SelectedIndex = Math.Clamp(c.Orientation, 0, 2);
        cacheMax.ItemsSource = CacheSizes.Select(x => Walls.Mo(x * 1048576L)).ToArray();
        int ci = Array.IndexOf(CacheSizes, c.CacheMB);
        cacheMax.SelectedIndex = ci >= 0 ? ci : 2;
        uiScale.ItemsSource = UiScales.Select(x => x + " %").ToArray();
        int ui = Array.IndexOf(UiScales, c.UiScale);
        uiScale.SelectedIndex = ui >= 0 ? ui : 2;
        uiScale.SelectionChanged += (_, _) => Zoom();      // aperçu immédiat

        // Le dossier n'est relu qu'une fois la frappe terminée, et hors du thread de l'interface
        debounce.Tick += (_, _) => { debounce.Stop(); RefreshInfo(); RefreshWe(); };
        folder.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
        weFolder.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
        Core.WallpaperChanged += OnWallpaperChanged;
        Closed += (_, _) => { hotkeys.Resume(); dupCts?.Cancel(); debounce.Stop(); Core.WallpaperChanged -= OnWallpaperChanged; Widgets.Changed -= FillWidgets; };
        Widgets.Changed += FillWidgets;
        SizeChanged += (_, _) => Zoom();
        // Enregistrement automatique : un réglage changé est gardé ½ s après ; un champ texte, quand on le quitte ou à la fermeture
        autoSave.Tick += (_, _) => Save();
        AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent, new RoutedEventHandler((_, e) => { if (e.OriginalSource is ComboBox) AutoSave(); }));
        AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler((_, e) => { if (e.OriginalSource is CheckBox) AutoSave(); }));
        AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent, new RoutedEventHandler((_, e) => { if (e.OriginalSource is CheckBox) AutoSave(); }));
        AddHandler(System.Windows.Controls.Primitives.RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, e) => { if (e.OriginalSource is Slider) AutoSave(); }));      // pas les barres de défilement
        AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { if (!loading && IsLoaded) dirty = true; }));
        AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (dirty && e.OriginalSource is TextBox) AutoSave(); }));
        Closing += (_, _) => { if (!resetDone && (dirty || autoSave.IsEnabled)) Save(); };
        // La rotation (menu de l'icône) et la disposition (Tab dans la galerie) changent aussi hors d'ici : relues au retour, sinon le prochain enregistrement remettrait l'ancienne valeur
        Activated += (_, _) => { loading = true; FillRotSrc(); FillAlbums(); rotOn.IsChecked = cfg.RotateOn; style.SelectedIndex = Math.Clamp(cfg.Style, 0, Overlay.Styles.Length - 1); loading = false; };
        // Le cadre du message n'apparaît que s'il y a un message
        L.Watch(msg, ShowMsgBox);
        foreach (var tb in new[] { msg, info, weInfo, cacheInfo, dupInfo, contrast }) L.Hook(tb);      // messages traduits en anglais

        pages = BuildPages();
        foreach (var it in pages.SelectMany(p => p.Sections).SelectMany(s => s.Items))      // nom lu par les lecteurs d'écran = titre du réglage
            if (it.Ctrl != null && it.Title != "" && AutomationProperties.GetName(it.Ctrl) == "") AutomationProperties.SetName(it.Ctrl, L.T(it.Title));
        current = Math.Max(0, Array.FindIndex(pages, p => p.Name == page));
        LoadLook();
        RefreshInfo(); RefreshWe(); RefreshCache();
    }

    void ShowMsgBox() { if (msg.Parent is Border b) b.Visibility = msg.Text == "" ? Visibility.Collapsed : Visibility.Visible; }

    static string Every(int m) => m < 60 ? $"Toutes les {m} minutes" : m == 60 ? "Toutes les heures" : m < 1440 ? $"Toutes les {m / 60} heures" : "Une fois par jour";

    // =====================================================================================
    // Pages (décrites une seule fois ; les contrôles sont créés ici et réutilisés par les deux designs)
    // =====================================================================================
    PageDef[] BuildPages()
    {
        // Général
        var clear = Btn("Vider le cache");
        clear.Click += async (_, _) =>
        {
            clear.IsEnabled = false;
            var keep = Library.Protected();
            var (n, b) = await Task.Run(() => Walls.TrimCache(0, keep));
            msg.Text = $"Cache vidé : {n} fichier(s), {Walls.Mo(b)} libérés (favoris et derniers fonds gardés)";
            clear.IsEnabled = true;
            RefreshCache();
        };
        var log = Btn("Ouvrir le journal");
        log.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true })?.Dispose(); } catch { msg.Text = "Aucun journal pour l'instant."; } };
        var texts = Btn("Modifier");
        texts.Click += (_, _) => { try { L.WriteTexts(); Process.Start(new ProcessStartInfo(L.TextsPath) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
        // Rétablir : tout revient aux valeurs de base, sauf les données (dossier, clés API, thèmes perso, images masquées) ; favoris et historique ne sont pas dans config.json
        var reset = Btn("Rétablir les paramètres par défaut");
        reset.Background = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)); reset.Foreground = Brushes.White;
        reset.Click += (_, _) =>
        {
            if (!AlbumManager.Confirm(this, cfg, L.T("Rétablir tous les paramètres par défaut ? Tes favoris, ton historique, tes images, tes clés API et ton dossier de fonds sont gardés."), "Rétablir")) return;
            var d = new Config { Folder = cfg.Folder, WeFolder = cfg.WeFolder, SecretKeys = cfg.SecretKeys, FirstRunDone = true, PacksAsked = true, MyThemes = cfg.MyThemes, Hidden = cfg.Hidden, LiveVideo = cfg.LiveVideo, Albums = cfg.Albums, FitFor = cfg.FitFor, WidgetPreset = cfg.WidgetPreset, WidgetPresets = cfg.WidgetPresets, WidgetIconsHidden = cfg.WidgetIconsHidden };
            foreach (var p in typeof(Config).GetProperties().Where(p => p.CanRead && p.CanWrite)) p.SetValue(cfg, p.GetValue(d));
            if (!SaveConfig()) return;
            foreach (var (id, k) in new[] { (HotkeyHost.Gallery, cfg.Hotkey), (HotkeyHost.Next, cfg.HotkeyNext), (HotkeyHost.Prev, cfg.HotkeyPrev), (HotkeyHost.Settings, cfg.HotkeySettings) }) hotkeys.Register(id, k);
            try { Core.SetStartup(cfg.Startup); } catch (Exception ex) { Log.Ex("Démarrage automatique", ex); }
            L.Set(cfg.Language); Core.DesktopMenu(); Motion.Apply(cfg); Sfx.On = cfg.Sounds; Sfx.Volume = cfg.SoundVolume / 100.0; rot.Restart(); Widgets.Sync();
            resetDone = true; autoSave.Stop();
            Rebuild();      // fenêtre reconstruite avec les valeurs de base
        };
        // Raccourcis Windows : un bouton Ajouter / Retirer par emplacement
        Button ShortcutBtn(string lnk)
        {
            var b = Btn("");
            void Upd() => b.Content = L.T(File.Exists(lnk) ? "Retirer" : "Ajouter");
            Upd();
            b.Click += (_, _) =>
            {
                try
                {
                    if (File.Exists(lnk)) { File.Delete(lnk); msg.Text = ""; }      // le bouton dit déjà Ajouter / Retirer : pas de message
                    else { Core.MakeShortcut(lnk, LogoIco()); msg.Text = ""; }
                }
                catch (Exception ex) { Log.Ex("Raccourci " + lnk, ex); msg.Text = "⚠ " + ex.Message; }
                Upd();
            };
            return b;
        }
        var desk = ShortcutBtn(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Jirynum.lnk"));
        var startMenu = ShortcutBtn(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Jirynum.lnk"));
        var general = new PageDef("Général", "", new[]
        {
            new Section("Système", "", new[]
            {
                new Item("Langue", null, lang),
                new Item("Échelle de l'interface", null, uiScale),
                new Item("Lancer Jirynum au démarrage de Windows", null, startup),
                new Item("Démarrer en arrière-plan", null, bgStart),
                new Item("Adapter au thème Windows", null, accent),
            }),
            new Section("Animations et sons", "\uE767", new[]
            {
                new Item("Animations", null, animations),
                new Item("Vitesse des animations", null, animSpeed),
                new Item("Cascade", "Les blocs et les cartes arrivent l'un après l'autre", animCascade),
                new Item("Boutons qui s'enfoncent", null, animPress),
                new Item("Recul de la galerie", "Quand un fond est appliqué, la galerie s'efface pour montrer le bureau", animRecede),
                new Item("Fondu du fond d'écran", null, animWallFade),
                new Item("Sons de l'interface", null, sounds),
                new Item("Volume des sons", null, soundVolBox),
            }),
            new Section("Stockage", "", new[]
            {
                new Item("Taille maximale du cache", null, cacheMax),
                new Item("Vider le cache", cacheInfo, clear),
                new Item("Journal de diagnostic", null, log),
                new Item("Textes de l'interface", "Change un texte dans textes.json, puis relance Jirynum", texts),
            }),
            new Section("Accès rapide", "", new[]
            {
                new Item("Raccourci sur le Bureau", null, desk),
                new Item("Ajouter au menu Démarrer", null, startMenu),
            }),
            new Section("Réinitialisation", "", new[]
            {
                new Item("Paramètres par défaut", "Favoris, images et clés API sont gardés", reset),
            }),
        });

        // Raccourcis : globaux (partout dans Windows) et touches de la galerie
        var resetKeys = Btn("Rétablir");
        var galleryRows = Overlay.GalleryKeys.Select(g => new Item(g.Name, null, GalleryKeyField(g))).ToList();
        resetKeys.Click += (_, _) => { cfg.GalleryKeys.Clear(); if (SaveConfig()) { foreach (var tb in galleryKeyBoxes) tb.Text = Overlay.Pretty(Overlay.KeyOf(cfg, (string)tb.Tag)); msg.Text = ""; } };
        galleryRows.Add(new Item("Touches par défaut", null, resetKeys));
        var shortcuts = new PageDef("Raccourcis", "\uE765", new[]
        {
            new Section("Partout dans Windows", "", new[]
            {
                new Item("Ouvrir la galerie", null, HotkeyField(HotkeyHost.Gallery, () => cfg.Hotkey, v => cfg.Hotkey = v, false)),
                new Item("Fond suivant", null, HotkeyField(HotkeyHost.Next, () => cfg.HotkeyNext, v => cfg.HotkeyNext = v, true)),
                new Item("Fond précédent", null, HotkeyField(HotkeyHost.Prev, () => cfg.HotkeyPrev, v => cfg.HotkeyPrev = v, true)),
                new Item("Ouvrir les paramètres", null, HotkeyField(HotkeyHost.Settings, () => cfg.HotkeySettings, v => cfg.HotkeySettings = v, true)),
            }),
            new Section("Dans la galerie", "", galleryRows.ToArray()),
        });

        // Fonds d'écran
        var openF = Btn("Ouvrir");
        openF.Click += (_, _) => Core.OpenFolder(folder.Text.Trim());
        var packs = Btn("Parcourir les collections…");
        packs.Click += (_, _) => { Core.EnsureFolder(cfg); new PackWindow(cfg).Show(); };      // utilise le dossier enregistré
        var scan = Btn("Rechercher");
        scan.Click += async (_, _) => await ScanDuplicates(scan);
        dupDelete.Click += async (_, _) => await DeleteDuplicates();
        var dupRes = new StackPanel();
        dupRes.Children.Add(dupInfo); dupRes.Children.Add(dupDelete);
        var favManage = Btn("Gérer les favoris");
        favManage.Click += (_, _) => { bool side = cfg.SideCollapsed; new FavWindow(cfg) { Owner = this }.ShowDialog(); FillFavStrip(); if (IsVisible && side != cfg.SideCollapsed) Render(); };
        FillFavStrip(); FillAlbums();
        var albumManage = Btn("Gérer les albums");
        albumManage.Click += (_, _) => OpenAlbums(null);
        var walls = new PageDef("Fonds d'écran", "", new[]
        {
            new Section("Dossier local", "", new[]
            {
                new Item("Dossier de fonds d'écran", info, FolderRow(folder, "Dossier de fonds d'écran", openF), true),
                new Item("Collections GitHub", null, packs),
            }),
            new Section("Favoris", "\uE734", new[]
            {
                new Item("Fonds favoris", favCount, favManage),
                new Item("", null, favStrip, true),
            }),
            new Section("Albums", "\uE8F1", new[] { new Item("Mes albums", null, albumManage), new Item("", null, albumList, true, true) }),
            new Section("Écran de verrouillage", "\uE72E", new[] { new Item("", null, LockScreenRow(), true) }),
            new Section("Affichage", "", new[]
            {
                new Item("Ajustement de l'image à l'écran", "Remplir recadre, Ajuster montre tout, Étendre couvre tous les écrans", fit),
            }),
            new Section("Nettoyage", "", new[]
            {
                new Item("Doublons", "Images identiques, même renommées. Une copie est gardée", scan),
                new Item("", null, dupRes, true),
            }),
        });

        // Rotation
        int screens = Walls.Monitors().Count;
        if (screens < 2) rotPerScreen.IsEnabled = false;
        var now = Btn("Fond suivant");
        now.Click += async (_, _) => { Save(); await rot.Next(); };
        var times = new StackPanel { Orientation = Orientation.Horizontal };
        times.Children.Add(new TextBlock { Text = "Jour", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        times.Children.Add(dayStart);
        times.Children.Add(new TextBlock { Text = "Nuit", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) });
        times.Children.Add(nightStart);
        var rotation = new PageDef("Rotation", "", new[]
        {
            new Section("Rotation automatique", "", new[]
            {
                new Item("Changer de fond d'écran automatiquement", null, rotOn),
                new Item("Fréquence", null, rotEvery),
                new Item("Images utilisées", null, rotSrc),
                new Item("Ordre aléatoire", null, rotShuffle),
                new Item("Une image différente sur chaque écran", screens < 2 ? "Un seul écran détecté" : null, rotPerScreen),
                new Item("Pause pendant le plein écran", null, pauseFull),
                new Item("Pause sur batterie", null, pauseBattery),
                new Item("Changer de fond maintenant", null, now),
            }),
            new Section("Jour et nuit", "", new[]
            {
                new Item("Fonds différents le jour et la nuit", null, dayNight),
                new Item("Dossier du jour", "Vide = dossier de fonds principal", FolderRow(dayFolder, "Fonds d'écran du jour"), true),
                new Item("Dossier de la nuit", "Vide = dossier de fonds principal", FolderRow(nightFolder, "Fonds d'écran de la nuit"), true),
                new Item("Horaires", "Format HH:MM, par exemple 07:00 et 20:30", times),
            }),
        });

        // Sources en ligne
        var weStore = Btn("Ouvrir la boutique");
        weStore.Click += (_, _) => { try { Core.OpenStore(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
        var apiItems = new List<Item>();
        foreach (var s in Core.Sources)
        {
            var tb = new TextBox { Text = cfg.GetKey(s.Name) };
            AutomationProperties.SetName(tb, L.T("Clé " + s.Name));
            keys[s.Name] = tb;
            bool set = tb.Text != "";
            // clé déjà renseignée : champ bloqué, « Modifier » le débloque ; le lien vers la clé devient une petite icône
            var get = set ? new Button { Content = "", FontFamily = new FontFamily(Icons), Padding = new Thickness(9, 5, 9, 5), ToolTip = L.T("Obtenir une clé") } : Btn("Obtenir une clé");
            AutomationProperties.SetName(get, L.T("Obtenir une clé"));
            get.Margin = new Thickness(8, 0, 0, 0);
            get.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(s.Url) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
            var row = new DockPanel();
            DockPanel.SetDock(get, Dock.Right);
            row.Children.Add(get);
            // « Modifier » débloque le champ et devient « Enregistrer » ; Entrée enregistre aussi
            var edit = Btn("Modifier");
            edit.Margin = new Thickness(8, 0, 0, 0);
            edit.Visibility = set ? Visibility.Visible : Visibility.Collapsed;
            bool editing = false;
            void Locked(bool on) { tb.IsEnabled = !on; tb.Opacity = on ? .5 : 1; edit.Content = L.T(on ? "Modifier" : "Enregistrer"); }
            void Commit()
            {
                editing = false; Save();
                if (tb.Text.Trim() != "") Locked(true); else edit.Visibility = Visibility.Collapsed;
            }
            if (set) Locked(true);
            edit.Click += (_, _) => { if (editing) { Commit(); return; } editing = true; Locked(false); tb.Focus(); tb.SelectAll(); };
            tb.KeyDown += (_, e) => { if (e.Key != Key.Enter) return; if (editing) Commit(); else Save(); };
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
            row.Children.Add(tb);
            apiItems.Add(new Item(s.Name, s.Desc, row, true));
        }
        var sources = new PageDef("Sources en ligne", "", new[]
        {
            new Section("Filtres", "", new[] { new Item("Résolution minimale", null, minRes), new Item("Orientation", null, orient) }),
            new Section("Wallpaper Engine", "", new[]
            {
                new Item("Fonds installés", null, weStore),
                new Item("Dossier de Wallpaper Engine", weInfo, FolderRow(weFolder, "Dossier de Wallpaper Engine (contient wallpaper64.exe)"), true),
            }),
            new Section("Clés API", "", apiItems.ToArray()),
        });

        return new[] { general, shortcuts, walls, rotation, sources, WidgetsPage(), AppearancePage() };
    }

    // =====================================================================================
    // Page « Apparence »
    // =====================================================================================
    PageDef AppearancePage()
    {
        var dup = Btn("Dupliquer");
        dup.Click += (_, _) =>
        {
            var src = look.Clone();
            string name = src.Name + L.T(" (copie)");
            for (int n = 2; Exists(src.Style, name); n++) name = $"{src.Name} (copie {n})";
            src.Name = name;
            cfg.MyThemes.Add(src);
            if (SaveConfig()) { look = src.Clone(); LoadLook(); msg.Text = ""; }      // la nouvelle pastille suffit
        };
        var del = Btn("Supprimer");
        del.Click += (_, _) =>
        {
            int i = Mine(look);
            if (i < 0) { msg.Text = Theme.IsBuiltin(look) ? "⚠ Les thèmes prédéfinis ne peuvent pas être supprimés." : "⚠ Ce thème n'est pas enregistré : rien à supprimer."; return; }
            var name = cfg.MyThemes[i].Name;
            if (!AlbumManager.Confirm(this, cfg, L.T("Supprimer le thème « " + name + " » ?"))) return;
            cfg.MyThemes.RemoveAt(i);
            if (SaveConfig()) { look = Theme.StyleOf(look.Style).Themes[0].Clone(); LoadLook(); msg.Text = ""; }
        };
        var actions = new WrapPanel();
        foreach (var b in new[] { dup, del }) { b.Margin = new Thickness(0, 0, 8, 6); actions.Children.Add(b); }

        // Même style partout, ou un style et un thème pour chacun
        sameBox.IsChecked = same;
        AutomationProperties.SetName(sameBox, L.T("Même thème pour la galerie et les paramètres"));
        void SameChanged()      // Checked / Unchecked : marche aussi au clavier et avec les outils d'accessibilité
        {
            if (loading || same == (sameBox.IsChecked == true)) return;
            if (editGallery) SwapTarget();
            same = sameBox.IsChecked == true;
            other = look.Clone();      // décoché : la galerie part du thème actuel
            LoadLook();
        }
        sameBox.Checked += (_, _) => SameChanged(); sameBox.Unchecked += (_, _) => SameChanged();

        // L'éditeur de thème n'apparaît qu'à la demande
        AutomationProperties.SetName(editTarget, L.T("Thème modifié"));
        editTarget.ItemsSource = new[] { "Thème des paramètres", "Thème de la galerie" }.Select(L.T).ToArray();
        editTarget.Margin = new Thickness(12, 0, 0, 0);
        editTarget.SelectionChanged += (_, _) => { if (!loading && (editTarget.SelectedIndex == 1) != editGallery) { SwapTarget(); LoadLook(); } };
        // « Créer un thème » : nouvelle pastille « Thème personnalisé » (couleurs du thème actuel), choisie, éditeur ouvert ; le stylo de la pastille la renomme
        createBtn.Click += (_, _) =>
        {
            var n = look.Style == "dynamique" ? Theme.Resolved(look).Clone() : look.Clone();      // un thème perso garde des couleurs fixes
            n.Style = "fixe";
            string name = L.T("Thème personnalisé");
            for (int k = 2; Exists(n.Style, name); k++) name = L.T("Thème personnalisé") + " " + k;
            n.Name = name;
            cfg.MyThemes.Add(n.Clone());
            look = n; editorOpen = true;
            if (SaveConfig()) { LoadLook(); Dispatcher.BeginInvoke(Render); }
        };
        editorBtn.Click += (_, _) =>
        {
            editorOpen = !editorOpen;
            if (!editorOpen && editGallery) SwapTarget();
            LoadLook();
            Dispatcher.BeginInvoke(Render);
        };
        createBtn.Margin = editorBtn.Margin = new Thickness(0, 0, 8, 0);
        editorRow.Children.Add(createBtn); editorRow.Children.Add(editorBtn); editorRow.Children.Add(editTarget);

        AutomationProperties.SetName(compactBox, L.T("Affichage compact"));
        compactBox.IsChecked = compact;
        compactBox.Click += (_, _) => { compact = compactBox.IsChecked == true; Dispatcher.BeginInvoke(Render); };

        var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(f => f).ToList();
        string Px(double v) => v + " px";
        string Pct(double v) => v + " %";

        FillInterfaces();
        AutomationProperties.SetName(ambiance, L.T("Ambiance"));
        ambiance.Click += (_, _) => { cfg.Ambiance = ambiance.IsChecked == true; SaveConfig(); Preview(); FillInterfaces(); };
        return new PageDef("Apparence", "\uE790", new[]
        {
            new Section("Interface", "\uE737", new[]
            {
                new Item("", null, uiTiles, true),
                new Item("Ambiance", "Le fond d'écran, flouté, derrière l'application", ambiance),
            }),
            new Section("Thème", "\uE771", new[]
            {
                new Item("Même thème pour la galerie et les paramètres", null, sameBox),
                new Item("Couleurs de Windows", "Mode sombre ou clair et accent suivent le thème des paramètres", winColors),
                new Item("", null, pickers, true, true),
                new Item("", null, editorRow, true),
            }),
            new Section("Galerie", "\uE8A9", new[]
            {
                new Item("Disposition des cartes", null, style),
                new Item("Flou de l'arrière-plan", null, new StackPanel { Orientation = Orientation.Horizontal, Children = { blurLbl, blur } }),
            }),
            new Section("Arrondis", "\uE8D2", new[]
            {
                new Item("Arrondi des panneaux", null, Slide("Arrondi des panneaux", 0, 32, 1, l => l.PanelRadius, (l, v) => l.PanelRadius = v, Px)),
                new Item("Arrondi des boutons", null, Slide("Arrondi des boutons", 0, 24, 1, l => l.ButtonRadius, (l, v) => l.ButtonRadius = v, Px)),
                new Item("Arrondi des cartes", null, Slide("Arrondi des cartes", -1, 40, 1, l => l.CardRadius, (l, v) => l.CardRadius = v, v => v < 0 ? L.T("selon la disposition") : Px(v))),
            }),
            new Section("Fenêtre des paramètres", "\uE737", new[] { new Item("Affichage compact", null, compactBox) }),
            new Section("Thème perso", "\uE70F", new[] { new Item("", null, actions, true) }, true),
            new Section("Couleurs", "\uE790", new[]
            {
                new Item("Fond", null, ColorField("Fond", l => l.Background, (l, v) => l.Background = v, false)),
                new Item("Panneaux", "Barre et pied de page de la galerie, panneaux des paramètres", ColorField("Panneaux", l => l.Panel, (l, v) => l.Panel = v, false)),
                new Item("Boutons et champs", "Accepte la transparence : #AARRGGBB", ColorField("Boutons et champs", l => l.Field, (l, v) => l.Field = v, false)),
                new Item("Texte", null, ColorField("Texte", l => l.Text, (l, v) => l.Text = v, false)),
                new Item("Texte secondaire", null, ColorField("Texte secondaire", l => l.Text2, (l, v) => l.Text2 = v, false)),
                new Item("Bordures", null, ColorField("Bordures", l => l.Border, (l, v) => l.Border = v, false)),
                new Item("Accent", "Vide = couleur d'accent de Windows", ColorField("Accent", l => l.Accent, (l, v) => l.Accent = v, true)),
                new Item("Contour de la carte sélectionnée", "Galerie. Vide = couleur d'accent", ColorField("Contour de la carte sélectionnée", l => l.Edge, (l, v) => l.Edge = v, true)),
                new Item("", null, contrast, true),
            }, true),
            new Section("Formes et texte", "\uE8D2", new[]
            {
                new Item("Police", null, Pick("Police", fonts, l => l.Font, (l, v) => l.Font = v)),
                new Item("Taille du texte", null, Slide("Taille du texte", 11, 18, 1, l => l.FontSize, (l, v) => l.FontSize = v, Px)),
            }, true),
            new Section("Galerie : panneaux et cartes", "\uE8A9", new[]
            {
                new Item("Opacité des panneaux", null, Slide("Opacité des panneaux", 40, 100, 5, l => l.PanelOpacity, (l, v) => l.PanelOpacity = (int)v, Pct)),
                new Item("Épaisseur du contour", null, Slide("Épaisseur du contour", 0, 6, 1, l => l.EdgeWidth, (l, v) => l.EdgeWidth = v, Px)),
                new Item("Taille de la barre", null, Slide("Taille de la barre", 80, 150, 5, l => l.BarScale, (l, v) => l.BarScale = (int)v, Pct)),
                new Item("Nom du fond en bas de la galerie", null, Toggle("Nom du fond en bas de la galerie", l => l.ShowFooter, (l, v) => l.ShowFooter = v)),
            }, true),
        });
    }

    int Mine(Look l) => cfg.MyThemes.FindIndex(t => t.Style == l.Style && t.Name.Equals(l.Name, StringComparison.OrdinalIgnoreCase));
    bool Exists(string style, string name) => Theme.StyleOf(style).Themes.Any(t => t.Name == name) || cfg.MyThemes.Any(t => t.Style == style && t.Name == name);
    Look? Source(Look l) { int i = Mine(l); return i >= 0 ? cfg.MyThemes[i] : Theme.StyleOf(l.Style).Themes.FirstOrDefault(t => t.Name == l.Name); }

    // L'éditeur passe du thème des paramètres à celui de la galerie (et inversement)
    void SwapTarget() { (look, other) = (other, look); editGallery = !editGallery; }

    void Changed(Action<Look> apply) { if (loading) return; apply(look); Preview(); }

    void LoadLook()
    {
        loading = true;
        foreach (var l in loaders) l();
        editorBtn.Content = L.T(editorOpen ? "Fermer l'éditeur" : "Modifier le thème");
        editorBtn.Visibility = editorOpen || Mine(look) >= 0 ? Visibility.Visible : Visibility.Collapsed;      // seul un thème perso se modifie
        editTarget.Visibility = editorOpen && !same ? Visibility.Visible : Visibility.Collapsed;
        editTarget.SelectedIndex = editGallery ? 1 : 0;
        loading = false;
        Preview();
        Dispatcher.BeginInvoke(BuildPickers);       // différé : la vignette cliquée est remplacée
        if (rendered == "") Render();
        AutoSave();      // tout changement de thème (choix, suppression, duplication) est gardé
    }

    // ---------- Choix du thème : le fond actuel et sa palette, puis les pastilles de thèmes ----------
    void BuildPickers()
    {
        pickers.Children.Clear();
        pickers.Children.Add(CurrentWallpaper());
        AddPicker(same ? null : "Paramètres", false);
        if (!same) AddPicker("Galerie", true);
    }

    // Miniature du fond actuel, relue seulement quand le fond change (la navigation se redessine à chaque page)
    static (string? Path, ImageSource? Img) thumb;
    static ImageSource? WallThumb()
    {
        var p = Theme.WallpaperPath();
        if (p != thumb.Path) { thumb.Path = p; try { thumb.Img = p == null ? null : Core.Load(p, 352); } catch { thumb.Img = null; } }
        return thumb.Img;
    }

    // Aperçu du fond d'écran actuel, sa taille et les 5 couleurs dont les thèmes dynamiques tirent leur teinte
    UIElement CurrentWallpaper()
    {
        var path = Theme.WallpaperPath();
        var pal = Theme.Wallpaper().Palette;
        var img = Res(Res(new Border { Width = 176, Height = 99 }, Border.BorderBrushProperty, "WsBorder"), Border.CornerRadiusProperty, "WsPanelRadius");
        img.SetResourceReference(Border.BackgroundProperty, "WsField");
        string size = "";
        if (path != null)
            try
            {
                img.Background = new ImageBrush(WallThumb()) { Stretch = Stretch.UniformToFill };
                var fr = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(path), System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation, System.Windows.Media.Imaging.BitmapCacheOption.None);
                size = fr.PixelWidth + " × " + fr.PixelHeight;
            }
            catch { }
        var info = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Small(new TextBlock { Text = L.T("Fond actuel") }));
        info.Children.Add(new TextBlock { Text = Library.Current?.Title ?? (path != null ? Path.GetFileNameWithoutExtension(path) : L.T("Aucun fond trouvé")), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        if (size != "") info.Children.Add(Small(new TextBlock { Text = size, FontFamily = Theme.Mono }));
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var c in pal)
        {
            var d = Res(new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(c), ToolTip = $"#{c.R:X2}{c.G:X2}{c.B:X2}" }, Border.BorderBrushProperty, "WsBorder");
            dots.Children.Add(d);
        }
        info.Children.Add(dots);
        // Aperçu cliquable : au survol il s'assombrit et montre « Changer » ; un clic ouvre l'explorateur sur le dossier de fonds
        var veil = Res(new Border { Opacity = 0, IsHitTestVisible = false, Background = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)) }, Border.CornerRadiusProperty, "WsPanelRadius");
        var vl = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var pen = Glyph("\uE70F", 15); pen.Foreground = Brushes.White;
        vl.Children.Add(pen);
        vl.Children.Add(new TextBlock { Text = L.T("Changer"), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        veil.Child = vl;
        var thumb = new Grid { Cursor = Cursors.Hand, ToolTip = L.T("Changer le fond…") };
        thumb.Children.Add(img); thumb.Children.Add(veil);
        thumb.MouseEnter += (_, _) => Motion.Run(veil, UIElement.OpacityProperty, veil.Opacity, 1, Motion.Quick);
        thumb.MouseLeave += (_, _) => Motion.Run(veil, UIElement.OpacityProperty, veil.Opacity, 0, Motion.ExitOf(Motion.Quick), null, Motion.In);
        thumb.MouseLeftButtonUp += (_, _) =>
        {
            Sfx.Play(Sfx.Kind.Clic);
            var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Changer le fond…"), Filter = L.T("Images") + "|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
            if (Directory.Exists(cfg.Folder)) d.InitialDirectory = cfg.Folder;
            if (d.ShowDialog(this) == true) _ = SetWallpaper(new WallSwitch.Item { Local = d.FileName });
        };
        AutomationProperties.SetName(thumb, L.T("Changer le fond…"));
        var rnd = Btn("Au hasard");
        rnd.Click += async (_, _) =>
        {
            var f = cfg.Folder;
            var l = await Task.Run(() => Directory.Exists(f) ? Core.ListImages(f) : new List<WallSwitch.Item>());
            if (l.Count == 0) { msg.Text = "⚠ Aucune image dans le dossier de fonds d'écran."; return; }
            await SetWallpaper(l[Random.Shared.Next(l.Count)]);
        };
        rnd.Margin = new Thickness(12, 0, 0, 0); rnd.VerticalAlignment = VerticalAlignment.Center;
        var acts = rnd;
        var g = new Grid { Margin = new Thickness(0, 0, 0, 20) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(info, 1); Grid.SetColumn(acts, 2);
        g.Children.Add(thumb); g.Children.Add(info); g.Children.Add(acts);
        return g;
    }

    // Écran de verrouillage : aperçu de l'image actuelle ; « Choisir » ouvre la galerie, Entrée y met l'image choisie
    UIElement LockScreenRow()
    {
        var img = Res(Res(new Border { Width = 176, Height = 99, Cursor = Cursors.Hand, ToolTip = L.T("Choisir dans la galerie") }, Border.BorderBrushProperty, "WsBorder"), Border.CornerRadiusProperty, "WsPanelRadius");
        img.SetResourceReference(Border.BackgroundProperty, "WsField");
        var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        async void ShowLock(string? path)
        {
            name.Text = path != null ? Path.GetFileNameWithoutExtension(path) : L.T("Aperçu indisponible");
            if (path == null) return;
            try { var bi = await Task.Run(() => Core.Load(path, 352)); img.Background = new ImageBrush(bi) { Stretch = Stretch.UniformToFill }; }
            catch (Exception ex) { Log.Ex("Aperçu de l'écran de verrouillage", ex); }
        }
        ShowLock(Walls.LockScreenFile());
        void Open() => ChooseInGallery?.Invoke(async f => { await Walls.SetLockScreen(f); ShowLock(f); if (IsVisible) Activate(); });
        var pick = Btn("Choisir dans la galerie");
        pick.Click += (_, _) => Open();
        pick.VerticalAlignment = VerticalAlignment.Center;
        img.MouseLeftButtonUp += (_, _) => { Sfx.Play(Sfx.Kind.Clic); Open(); };
        AutomationProperties.SetName(img, L.T("Choisir dans la galerie"));
        var info = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Small(new TextBlock { Text = L.T("Image actuelle") }));
        info.Children.Add(name);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(info, 1); Grid.SetColumn(pick, 2);
        g.Children.Add(img); g.Children.Add(info); g.Children.Add(pick);
        return g;
    }

    /// <summary>Applique un fond depuis les paramètres, puis met à jour l'aperçu, la palette et les thèmes tirés du fond.</summary>
    // Favoris : nombre et quelques miniatures (un clic applique le fond), comme « Images récentes » dans Windows
    readonly TextBlock favCount = new();
    readonly WrapPanel favStrip = new() { Height = 84, ClipToBounds = true };      // une seule ligne : ce qui ne tient pas est masqué
    CancellationTokenSource? favCts;
    void FillFavStrip()
    {
        favCts?.Cancel();
        var ct = (favCts = new CancellationTokenSource()).Token;
        var favs = Library.Favorites.Where(f => f.Exists).ToList();
        favCount.Text = L.T(favs.Count == 0 ? "Aucun favori pour l'instant" : favs.Count + " favori(s)");
        favStrip.Children.Clear();
        favStrip.Visibility = favs.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var e in favs.AsEnumerable().Reverse().Take(6))
        {
            var it = e.ToItem();
            var img = new Image { Stretch = Stretch.UniformToFill };
            var tile = Res(new Border { Width = 112, Height = 84, Margin = new Thickness(0, 0, 8, 0), Child = img, Cursor = Cursors.Hand, ToolTip = e.Name }, Border.BackgroundProperty, "WsField");
            double r = TryFindResource("WsButtonRadius") is CornerRadius cr ? cr.TopLeft : 6;
            tile.CornerRadius = new CornerRadius(r);
            img.Clip = new RectangleGeometry(new Rect(0, 0, 112, 84), r, r);
            AutomationProperties.SetName(tile, e.Name);
            tile.MouseLeftButtonUp += (_, _) => _ = SetWallpaper(it);
            favStrip.Children.Add(tile);
            _ = Task.Run(() => Core.Thumb(it, ct), ct).ContinueWith(t => { if (t.IsCompletedSuccessfully) img.Source = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    // Albums : la liste (nom, nombre d'images, Supprimer) ; la rotation peut tirer ses images d'un album
    readonly StackPanel albumList = new();
    List<string> AlbumNames() => cfg.Albums.Keys.OrderBy(a => a).ToList();
    void FillRotSrc()
    {
        var names = AlbumNames();
        rotSrc.ItemsSource = new[] { L.T("Dossier de fonds d'écran"), L.T("Favoris") }.Concat(names.Select(a => L.T("Album : ") + a)).ToArray();
        int i = names.IndexOf(cfg.RotateAlbum);
        rotSrc.SelectedIndex = cfg.RotateSource == 2 && i >= 0 ? 2 + i : Math.Clamp(cfg.RotateSource, 0, 1);
    }
    void OpenAlbums(string? name)
    {
        Save();      // la rotation lit cfg : les réglages en cours sont gardés avant
        new AlbumManager(cfg, name) { Owner = this }.ShowDialog();
        loading = true; FillRotSrc(); loading = false; FillAlbums();
    }
    /// <summary>Ligne d'une liste (préréglages, albums) : un trait fin au-dessus, sauf pour la première ; stylo et croix à droite.</summary>
    static void AddRow(StackPanel list, string name, UIElement left, Action edit, Action? delete)
    {
        if (list.Children.Count > 0)
        {
            var line = new Border { Height = 1, Opacity = .6, Margin = new Thickness(0, 10, 0, 10) };
            line.SetResourceReference(Border.BackgroundProperty, "WsBorder");
            list.Children.Add(line);
        }
        var row = new DockPanel { Margin = new Thickness(0, 0, -10, 0) };      // la croix (36 px de large) finit au bord du texte
        void Add(string glyph, string label, Action act)
        {
            var b = IconButton(glyph, label); b.Width = 36; b.Height = 32; b.Margin = new Thickness(4, 0, 0, 0);
            AutomationProperties.SetName(b, L.T(label) + " " + name);
            b.Click += (_, _) => act();
            DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
        }
        if (delete != null) Add("\uE711", "Supprimer", delete);
        Add("\uE70F", "Modifier", edit);
        row.Children.Add(left);
        list.Children.Add(row);
    }
    void FillAlbums()
    {
        albumList.Children.Clear();
        if (cfg.Albums.Count == 0) { albumList.Children.Add(Small(new TextBlock { Text = L.T("Aucun album pour l'instant") })); return; }
        foreach (var name in AlbumNames())
        {
            var info = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            info.Children.Add(Small(new TextBlock { Text = cfg.Albums[name].Count.ToString(), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }));
            AddRow(albumList, name, info, () => OpenAlbums(name), () =>
            {
                if (!AlbumManager.Confirm(this, cfg, string.Format(L.T("Supprimer l'album « {0} » ? Les images restent sur le disque."), name))) return;
                cfg.Albums.Remove(name);
                if (cfg.RotateSource == 2 && cfg.RotateAlbum == name) { cfg.RotateSource = 0; cfg.RotateAlbum = ""; }
                SaveConfig(); loading = true; FillRotSrc(); loading = false; FillAlbums();
            });
        }
    }

    // ---------- Page « Widgets » ----------
    readonly CheckBox widOn = Switch();
    readonly ComboBox widPal = Combo(), widFont = Combo();
    readonly Slider widFill = new() { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 20, TickFrequency = 5, IsSnapToTickEnabled = true, Width = 200, VerticalAlignment = VerticalAlignment.Center },
        widRadius = new() { Minimum = 0, Maximum = 24, SmallChange = 1, LargeChange = 4, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 200, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel presetList = new();
    readonly System.Windows.Controls.Primitives.UniformGrid widgetList = new() { Columns = 2, Margin = new Thickness(-6, 0, -6, 0) };
    PageDef WidgetsPage()
    {
        void Turn(bool on) { if (cfg.WidgetsOn == on) return; cfg.WidgetsOn = on; SaveConfig(); Widgets.Sync(); }
        widOn.Checked += (_, _) => Turn(true); widOn.Unchecked += (_, _) => Turn(false);
        var create = Btn("Créer");
        create.Click += (_, _) =>
        {
            if (AlbumManager.Ask(this, cfg, "Nouveau préréglage", "") is not { } n) return;
            if (!cfg.WidgetPresets.ContainsKey(n)) cfg.WidgetPresets[n] = new();
            EditPreset(n);
        };
        // Style commun à tous les widgets : couleurs, police, fond, arrondi
        widPal.ItemsSource = new[] { "D'après le fond d'écran", "Catppuccin Mocha", "Tokyo Night", "Nord" }.Select(L.T).ToArray();
        widFont.ItemsSource = new[] { "Chasse fixe", "Celle de l'app" }.Select(L.T).ToArray();
        AutomationProperties.SetName(widPal, L.T("Couleurs")); AutomationProperties.SetName(widFont, L.T("Police"));
        AutomationProperties.SetName(widFill, L.T("Fond")); AutomationProperties.SetName(widRadius, L.T("Arrondi"));
        widPal.SelectedIndex = Math.Clamp(cfg.WidgetPalette, 0, 3); widFont.SelectedIndex = Math.Clamp(cfg.WidgetFont, 0, 1);
        widFill.Value = Math.Clamp(cfg.WidgetFill, 0, 100); widRadius.Value = Math.Clamp(cfg.WidgetRadius, 0, 24);
        var fillLbl = ValueLbl(); var radLbl = ValueLbl();
        void Labels() { fillLbl.Text = widFill.Value + " %"; radLbl.Text = widRadius.Value.ToString(); }
        Labels();
        void Look()
        {
            Labels();
            var (pal, font, fill, rad) = (widPal.SelectedIndex, widFont.SelectedIndex, (int)widFill.Value, (int)widRadius.Value);
            if (pal < 0 || font < 0 || (cfg.WidgetPalette, cfg.WidgetFont, cfg.WidgetFill, cfg.WidgetRadius) == (pal, font, fill, rad)) return;
            (cfg.WidgetPalette, cfg.WidgetFont, cfg.WidgetFill, cfg.WidgetRadius) = (pal, font, fill, rad);
            SaveConfig(); Widgets.Sync();
        }
        widPal.SelectionChanged += (_, _) => Look(); widFont.SelectionChanged += (_, _) => Look();
        widFill.ValueChanged += (_, _) => Look(); widRadius.ValueChanged += (_, _) => Look();
        static StackPanel Row(TextBlock l, Slider s) { var p = new StackPanel { Orientation = Orientation.Horizontal }; p.Children.Add(l); p.Children.Add(s); return p; }
        // Météo : la ville est cherchée une fois, seules ses coordonnées servent ensuite
        var place = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 };
        place.SetResourceReference(TextBlock.ForegroundProperty, "WsText2");
        place.Text = cfg.WeatherPlace == "" ? L.T("Aucune ville") : cfg.WeatherPlace;
        var pickCity = Btn("Choisir");
        pickCity.Click += async (_, _) =>
        {
            if (AlbumManager.Ask(this, cfg, "Ville pour la météo", cfg.WeatherCity) is not { } city || city.Trim() == "") return;
            pickCity.IsEnabled = false; place.Text = L.T("Recherche…");
            try
            {
                if (await Weather.Find(city) is not { } f) { place.Text = string.Format(L.T("Ville introuvable : {0}"), city); return; }
                (cfg.WeatherCity, cfg.WeatherPlace, cfg.WeatherLat, cfg.WeatherLon) = (city.Trim(), f.Name, f.Lat, f.Lon);
                place.Text = f.Name; SaveConfig(); Widgets.Sync();
            }
            catch (Exception ex) { Log.Ex("Météo (ville)", ex); place.Text = L.T("Météo indisponible"); }
            finally { pickCity.IsEnabled = true; }
        };
        var cityRow = new StackPanel { Orientation = Orientation.Horizontal }; cityRow.Children.Add(place); cityRow.Children.Add(pickCity);
        FillWidgets();
        var live = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };      // aperçus vivants, seulement quand la page est affichée
        live.Tick += (_, _) => { foreach (var v in widgetList.Children.OfType<FrameworkElement>().Select(t => t.Tag).OfType<WidgetView>()) { v.Second(); v.Frame(); } };
        widgetList.IsVisibleChanged += (_, _) => live.IsEnabled = widgetList.IsVisible;
        return new PageDef("Widgets", "\uE80A", new[]
        {
            new Section("Widgets présents", "\uE80A", new[] { new Item("", null, widgetList, true) }),
            new Section("Widgets du bureau", "\uE80A", new[] { new Item("Remplacer les icônes du bureau par des widgets", "Les icônes reviennent quand tu coupes les widgets ou que tu quittes Jirynum", widOn) }),
            new Section("Style", "\uE790", new[] { new Item("Couleurs", null, widPal), new Item("Police", null, widFont), new Item("Fond", null, Row(fillLbl, widFill)), new Item("Arrondi", null, Row(radLbl, widRadius)) }),
            new Section("Météo", "\uE753", new[] { new Item("Ville", null, cityRow) }),
            new Section("Préréglages", "\uE8F1", new[] { new Item("Nouveau préréglage", null, create), new Item("", null, presetList, true, true) }),
        });
    }
    void EditPreset(string name) { cfg.WidgetPreset = name; if (SaveConfig()) Widgets.Edit(); }
    // Case carrée d'un choix unique : pleine et cochée pour l'actuel
    static readonly string PickXaml =
        $"<ControlTemplate {Ns} TargetType='RadioButton'><StackPanel Orientation='Horizontal' Background='Transparent'>" +
        "<Border x:Name='box' Width='20' Height='20' CornerRadius='5' BorderThickness='1.5' BorderBrush='{DynamicResource WsText2}' Background='Transparent' VerticalAlignment='Center'>" +
        $"<TextBlock x:Name='tick' Text='&#xE73E;' FontFamily='{Icons}' FontSize='12' Foreground='{{DynamicResource WsOnAccent}}' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Hidden'/></Border>" +
        "<ContentPresenter Margin='12,0,0,0' VerticalAlignment='Center'/></StackPanel><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='Background' Value='{DynamicResource WsField}'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource WsText}'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='box' Property='Background' Value='{DynamicResource WsAccent}'/><Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource WsAccent}'/><Setter TargetName='tick' Property='Visibility' Value='Visible'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";
    string presetSig = "";
    void FillWidgets()
    {
        Widgets.Current(cfg);
        widOn.IsChecked = cfg.WidgetsOn;
        // Lignes refaites seulement si les noms ont changé : choisir l'actuel garde le focus du clavier
        var sig = string.Join("|", cfg.WidgetPresets.Keys.OrderBy(k => k));
        if (sig != presetSig) { presetSig = sig; BuildPresets(); }
        foreach (var rb in presetList.Children.OfType<DockPanel>().SelectMany(r => r.Children.OfType<RadioButton>())) rb.IsChecked = (string)rb.Tag == cfg.WidgetPreset;
        FillPreviews();
    }
    void BuildPresets()
    {
        presetList.Children.Clear();
        foreach (var name in cfg.WidgetPresets.Keys.OrderBy(k => k).ToList())
        {
            // Case cochée = préréglage actuel ; un clic en change
            var pick = new RadioButton { Template = Tpl(PickXaml), FocusVisualStyle = null, HorizontalAlignment = HorizontalAlignment.Left, Content = name, Tag = name, GroupName = "presets", VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            pick.Checked += (_, _) => { if (cfg.WidgetPreset == name) return; cfg.WidgetPreset = name; SaveConfig(); Widgets.Sync(); };
            AddRow(presetList, name, pick, () => EditPreset(name), cfg.WidgetPresets.Count < 2 ? null : (Action)(() =>
            {
                if (!AlbumManager.Confirm(this, cfg, string.Format(L.T("Supprimer le préréglage « {0} » ?"), name))) return;
                cfg.WidgetPresets.Remove(name); Widgets.Current(cfg); SaveConfig(); Widgets.Sync();
            }));
        }
    }
    readonly List<(WidgetDef Def, Action Show)> previews = new();
    /// <summary>Un aperçu par widget ; tant que ce sont les mêmes, seul celui qui a changé est redessiné (WidgetView.Paint).</summary>
    void FillPreviews()
    {
        var defs = Widgets.Current(cfg);
        if (defs.Count > 0 && previews.Select(p => p.Def).SequenceEqual(defs)) { foreach (var p in previews) p.Show(); return; }
        widgetList.Children.Clear(); previews.Clear();
        if (defs.Count == 0) widgetList.Children.Add(Small(new TextBlock { Text = L.T("Aucun widget pour l'instant"), Margin = new Thickness(6, 0, 6, 0) }));
        foreach (var d in defs)
        {
            var view = new WidgetView(d); TextBlock? now = null;
            void Show()
            {
                var theme = Theme.From(Theme.SettingsLook(cfg));
                view.Width = d.W; view.Height = d.H;
                view.Paint(theme, theme.Dark ? 0 : 1, new Rect(0, 0, SystemParameters.PrimaryScreenWidth, 1));      // encre lisible sur la tuile, texte centré
                if (now != null) now.Text = L.T(Widgets.Styles[d.Type][Math.Clamp(d.Style, 0, Widgets.Styles[d.Type].Length - 1)].Name);
            }
            var box = new Border { Height = 136, Padding = new Thickness(16), Child = new Viewbox { Child = view } };
            box.SetResourceReference(Border.BackgroundProperty, "WsField"); box.SetResourceReference(Border.CornerRadiusProperty, "WsButtonRadius");
            var tile = new StackPanel { Margin = new Thickness(6, 0, 6, 12), Tag = view };
            tile.Children.Add(box);
            string kind = L.T(Widgets.Types.FirstOrDefault(k => k.Id == d.Type)?.Name ?? d.Type);
            var row = new DockPanel { Margin = new Thickness(2, 6, 0, 0) };
            if (Widgets.Styles.TryGetValue(d.Type, out var st))      // ‹ style › : comme sur le widget dans l'éditeur
            {
                void Turn(int by, string glyph, string tip)
                {
                    var b = IconButton(glyph, tip); b.Width = 28; b.Height = 28; AutomationProperties.SetName(b, L.T(tip) + " : " + kind);
                    b.Click += (_, _) => { Widgets.SetStyle(d, (d.Style + by + st.Length) % st.Length); SaveConfig(); Widgets.Sync(); };
                    DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
                }
                Turn(1, "\uE76C", "Style suivant");
                now = Small(new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) });
                DockPanel.SetDock(now, Dock.Right); row.Children.Add(now);
                Turn(-1, "\uE76B", "Style précédent");
            }
            row.Children.Add(new TextBlock { Text = kind, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            tile.Children.Add(row);
            Show(); previews.Add((d, Show));
            widgetList.Children.Add(tile);
        }
    }

    async Task SetWallpaper(WallSwitch.Item it)
    {
        Sfx.Play(Sfx.Kind.Apply);      // avec le clic, comme dans la galerie
        try
        {
            var p = await Walls.ApplyAsync(Entry.From(it, it.Local), cfg, CancellationToken.None);
            Core.SyncAccent(cfg, p);      // met aussi à jour cette fenêtre (WallpaperChanged)
        }
        catch (Exception ex) { Log.Ex("Fond d'écran (paramètres)", ex); msg.Text = "⚠ " + ex.Message; }
    }

    void OnWallpaperChanged() => Dispatcher.BeginInvoke(() => { Preview(); BuildPickers(); FillInterfaces(); Render(); });

    void AddPicker(string? title, bool gallery)
    {
        var l = gallery ? GLook : SLook;
        if (title != null) pickers.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, pickers.Children.Count > 1 ? 16 : 0, 0, 8) });
        foreach (var st in Theme.Styles)
        {
            pickers.Children.Add(Small(new TextBlock { Text = L.T(st.Name), Margin = new Thickness(0, 0, 0, 8) }));
            var all = st.Themes.Concat(cfg.MyThemes.Where(m => m.Style == st.Id)).ToList();
            foreach (var dark in new[] { true, false })      // sombres puis clairs, chacun sur sa ligne (sans titre)
            {
                var wp = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                foreach (var t in all.Where(t => Theme.From(t).Dark == dark))
                    wp.Children.Add(Tile(t, st.Themes.Contains(t) ? L.T(t.Name) : t.Name, t.Style == l.Style && t.Name == l.Name, () => Choose(gallery, t), !st.Themes.Contains(t)));
                if (wp.Children.Count == 0) continue;
                pickers.Children.Add(wp);
            }
        }
    }

    // Pastille d'un thème, dessinée avec ses propres couleurs : fond, puis panneau, texte et accent
    Button Tile(Look t, string label, bool sel, Action pick, bool mine = false)
    {
        var th = Theme.From(t);
        var bg = Solid(th.Background);
        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in new[] { Theme.Over(th.Panel, bg), th.Text, th.Accent })
            dots.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 4, 0), Background = new SolidColorBrush(c),
                BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(48, th.Text.R, th.Text.G, th.Text.B)) });
        var sp = new StackPanel();
        sp.Children.Add(dots);
        var name = new TextBlock { Text = label, Foreground = new SolidColorBrush(th.Text), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (mine) row.Children.Add(RenameButton(t, name, row, th));
        row.Children.Add(name);
        sp.Children.Add(row);
        var box = new Border
        {
            Width = 148, Margin = new Thickness(0, 0, 8, 8), Child = sp,
            Padding = new Thickness(sel ? 12 : 14), BorderThickness = new Thickness(sel ? 2 : 0),      // seul le thème choisi a un contour (accent)
            Background = new SolidColorBrush(bg), BorderBrush = new SolidColorBrush(Color.FromArgb(40, th.Text.R, th.Text.G, th.Text.B))
        };
        if (sel) box.SetResourceReference(Border.BorderBrushProperty, "WsAccent");
        box.SetResourceReference(Border.CornerRadiusProperty, "WsPanelRadius");
        var b = new Button { Content = box, Template = TileTpl, Cursor = Cursors.Hand };
        AutomationProperties.SetName(b, label + (sel ? L.T(" (choisi)") : ""));
        b.Click += (_, _) => pick();
        return b;
    }

    // Stylo d'une pastille de thème perso : le nom devient un champ ; Entrée ou clic ailleurs valide, Échap annule
    Button RenameButton(Look t, TextBlock name, DockPanel row, Theme th)
    {
        var pen = new Button { Template = TileTpl, Cursor = Cursors.Hand, Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("Renommer"),
            Content = new TextBlock { Text = "\uE70F", FontFamily = new FontFamily(Icons), FontSize = 13, Foreground = new SolidColorBrush(th.Text2), VerticalAlignment = VerticalAlignment.Center } };
        AutomationProperties.SetName(pen, L.T("Renommer") + " " + t.Name);
        DockPanel.SetDock(pen, Dock.Right);
        pen.Click += (_, e) =>
        {
            e.Handled = true;
            var tb = new TextBox { Text = t.Name, FontSize = 13, Padding = new Thickness(2, 0, 2, 0), MinHeight = 0 };
            AutomationProperties.SetName(tb, L.T("Nom du thème"));
            bool done = false;
            void End(bool ok)
            {
                if (done) return; done = true;
                var n = tb.Text.Trim();
                if (ok && n != t.Name && n != "")
                {
                    if (Exists(t.Style, n)) msg.Text = "⚠ « " + n + " » existe déjà : choisis un autre nom.";
                    else
                    {
                        int i = cfg.MyThemes.FindIndex(m => m.Style == t.Style && m.Name == t.Name);
                        foreach (var l in new[] { look, other }) if (l.Style == t.Style && l.Name == t.Name) l.Name = n;
                        if (i >= 0) cfg.MyThemes[i].Name = n;
                        Save();
                    }
                }
                Dispatcher.BeginInvoke(BuildPickers);
            }
            tb.KeyDown += (_, k) => { if (k.Key == Key.Enter) End(true); else if (k.Key == Key.Escape) { k.Handled = true; End(false); } };
            tb.LostKeyboardFocus += (_, _) => End(true);
            row.Children.Clear(); row.Children.Add(tb);
            Dispatcher.BeginInvoke(() => { tb.Focus(); tb.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
        };
        return pen;
    }

    // Choix d'une pastille : thème des paramètres, de la galerie, ou des deux
    void Choose(bool gallery, Look t)
    {
        // les arrondis sont un réglage à part : ils restent ceux choisis, quel que soit le thème
        var cur = same || gallery == editGallery ? look : other;
        var n = t.Clone(); n.PanelRadius = cur.PanelRadius; n.ButtonRadius = cur.ButtonRadius; n.CardRadius = cur.CardRadius;
        if (same || gallery == editGallery) { look = n; LoadLook(); }
        else { other = n; Dispatcher.BeginInvoke(BuildPickers); }
        AutoSave();
    }

    static Color Solid(Color c) => Color.FromRgb(c.R, c.G, c.B);

    bool SaveConfig()
    {
        try { cfg.Save(); return true; }
        catch (Exception ex) { Log.Ex("Enregistrement", ex); msg.Text = "⚠ Enregistrement impossible : " + ex.Message; return false; }
    }

    /// <summary>Couleur : pastille d'aperçu + champ hexadécimal + couleurs proposées.</summary>
    UIElement ColorField(string name, Func<Look, string> get, Action<Look, string> set, bool allowEmpty)
    {
        var tb = new TextBox { Width = 120 };
        AutomationProperties.SetName(tb, L.T(name) + L.T(" (hexadécimal)"));
        var sw = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        sw.SetResourceReference(Border.BorderBrushProperty, "WsText2");
        tb.TextChanged += (_, _) =>
        {
            var s = tb.Text.Trim();
            var c = Theme.TryParse(s);
            bool ok = c != null || (s == "" && allowEmpty);
            if (c is { } v) sw.Background = new SolidColorBrush(v); else if (ok) sw.SetResourceReference(Border.BackgroundProperty, "WsAccent"); else sw.Background = null;
            if (ok) { badColors.Remove(tb); Changed(l => set(l, s)); } else { badColors.Add(tb); if (!loading) Preview(); }
        };
        loaders.Add(() => tb.Text = get(look));
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(sw); row.Children.Add(tb);
        var picks = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var hex in Swatches)
        {
            var b = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(2), BorderThickness = new Thickness(1), Background = new SolidColorBrush(Theme.TryParse(hex)!.Value), Cursor = Cursors.Hand, ToolTip = hex };
            b.SetResourceReference(Border.BorderBrushProperty, "WsText2");
            b.MouseLeftButtonUp += (_, _) => { Sfx.Play(Sfx.Kind.Clic); tb.Text = hex; };      // le champ hexadécimal reste l'accès au clavier
            picks.Children.Add(b);
        }
        row.Children.Add(picks);
        return row;
    }

    // Valeur à gauche du curseur : le curseur finit au bord droit, comme les listes et les interrupteurs
    static TextBlock ValueLbl() => new() { Width = 64, Margin = new Thickness(0, 0, 12, 0), TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    UIElement Slide(string name, double min, double max, double step, Func<Look, double> get, Action<Look, double> set, Func<double, string> fmt)
    {
        var s = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 4, TickFrequency = step, IsSnapToTickEnabled = true, Width = 200, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(s, L.T(name));
        var lbl = ValueLbl();
        s.ValueChanged += (_, _) => { lbl.Text = fmt(s.Value); Changed(l => set(l, s.Value)); };
        loaders.Add(() => { s.Value = Math.Clamp(get(look), min, max); lbl.Text = fmt(s.Value); });
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        p.Children.Add(lbl); p.Children.Add(s);
        return p;
    }

    UIElement Toggle(string name, Func<Look, bool> get, Action<Look, bool> set)
    {
        var t = Switch();
        AutomationProperties.SetName(t, L.T(name));
        t.Click += (_, _) => Changed(l => set(l, t.IsChecked == true));
        loaders.Add(() => t.IsChecked = get(look));
        return t;
    }

    UIElement Pick(string name, List<string> items, Func<Look, string> get, Action<Look, string> set)
    {
        var cb = Combo();
        AutomationProperties.SetName(cb, L.T(name));
        cb.ItemsSource = items;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string v) Changed(l => set(l, v)); };
        loaders.Add(() => cb.SelectedItem = items.FirstOrDefault(f => f.Equals(get(look), StringComparison.OrdinalIgnoreCase)));
        return cb;
    }

    // =====================================================================================
    // Aperçu : les valeurs de Theme.cs deviennent des ressources de la fenêtre (Ws…), plus les ressources Fluent des contrôles standard
    // =====================================================================================
    static readonly string[] FluentAccent = { "AccentFillColorDefaultBrush", "AccentButtonBackground", "AccentButtonBorderBrush", "AccentTextFillColorPrimaryBrush",
        "AccentFillColorSecondaryBrush", "AccentButtonBackgroundPointerOver", "AccentButtonBorderBrushPointerOver", "AccentFillColorTertiaryBrush", "AccentButtonBackgroundPressed", "AccentButtonBorderBrushPressed" };

    [System.Runtime.InteropServices.DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    // Barre de titre dessinée par l'application : boutons réduire / agrandir / fermer au style des boutons du thème.
    // La fenêtre garde le redimensionnement, le glisser, le double-clic et l'ancrage aux bords de Windows.
    static void TitleBar(Window w)
    {
        System.Windows.Shell.WindowChrome.SetWindowChrome(w, new System.Windows.Shell.WindowChrome
            { CaptionHeight = 34, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });
        static string Cap(string name, string glyph, string cmd, string tip, string hover, string hoverFg) =>
            $"<Button x:Name='{name}' Command='{{x:Static SystemCommands.{cmd}}}' Content='{glyph}' AutomationProperties.Name='{tip}' ToolTip='{tip}' shell:WindowChrome.IsHitTestVisibleInChrome='True' Focusable='False' Width='40' Height='28' Margin='2,0,0,0'>" +
            "<Button.Template><ControlTemplate TargetType='Button'><Border x:Name='b' Background='Transparent' CornerRadius='{DynamicResource WsButtonRadius}'>" +
            "<TextBlock x:Name='g' Text='{TemplateBinding Content}' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10' Foreground='{DynamicResource WsText}' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
            $"<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{hover}'/><Setter TargetName='g' Property='Foreground' Value='{hoverFg}'/></Trigger></ControlTemplate.Triggers>" +
            "</ControlTemplate></Button.Template></Button>";
        var xaml = "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:shell='clr-namespace:System.Windows.Shell;assembly=PresentationFramework' TargetType='Window'>" +
            "<Border x:Name='root' Background='{TemplateBinding Background}'><DockPanel>" +
            "<DockPanel DockPanel.Dock='Top' Height='34'><StackPanel DockPanel.Dock='Right' Orientation='Horizontal' Margin='0,0,4,0' VerticalAlignment='Center'>" +
            Cap("min", "&#xE921;", "MinimizeWindowCommand", L.T("Réduire"), "{DynamicResource WsFieldHover}", "{DynamicResource WsText}") +
            Cap("max", "&#xE922;", "MaximizeWindowCommand", L.T("Agrandir"), "{DynamicResource WsFieldHover}", "{DynamicResource WsText}") +
            Cap("close", "&#xE8BB;", "CloseWindowCommand", L.T("Fermer"), "#C42B1C", "White") +
            "</StackPanel><Image DockPanel.Dock='Left' Source='{TemplateBinding Icon}' Width='18' Height='18' Margin='12,0,0,0' VerticalAlignment='Center'/><TextBlock Text='{TemplateBinding Title}' Margin='8,0,0,0' VerticalAlignment='Center' FontSize='{DynamicResource WsSmall}' Foreground='{DynamicResource WsText2}'/></DockPanel>" +
            "<AdornerDecorator><ContentPresenter/></AdornerDecorator></DockPanel></Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='WindowState' Value='Maximized'><Setter TargetName='root' Property='Padding' Value='7'/><Setter TargetName='max' Property='Content' Value='&#xE923;'/></Trigger>" +
            "<Trigger Property='ResizeMode' Value='NoResize'><Setter TargetName='min' Property='Visibility' Value='Collapsed'/><Setter TargetName='max' Property='Visibility' Value='Collapsed'/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate>";
        w.Template = (ControlTemplate)XamlReader.Parse(xaml);
        w.CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(w)));
        w.CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => { if (w.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(w); else SystemCommands.MaximizeWindow(w); }));
        w.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(w)));
    }

    /// <summary>Couleurs, police et arrondis du thème appliqués à une fenêtre (paramètres, collections GitHub).</summary>
    internal static (Color Bg, Color Panel) Paint(Window w, Theme t, bool ambiance = false)
    {
        var mode = t.Dark ? ThemeMode.Dark : ThemeMode.Light;
        if (w.ThemeMode != mode) w.ThemeMode = mode;
        static SolidColorBrush B(Color c) => new(c);
        var bg = Color.FromRgb(t.Background.R, t.Background.G, t.Background.B);        // la fenêtre n'est pas transparente
        var panel = Theme.Over(t.Panel, bg);
        if (Theme.Contrast(t.Accent, bg) < 1.6) t.Accent = t.Text;     // accent ≈ fond : titres, boutons et interrupteurs deviendraient invisibles
        var on = Theme.Contrast(Colors.White, t.Accent) >= Theme.Contrast(Colors.Black, t.Accent) ? Colors.White : Colors.Black;

        w.Background = B(bg); w.Foreground = B(t.Text);
        w.Icon = LogoBitmap(64);      // logo dans la barre des tâches
        w.FontFamily = t.Font; w.FontSize = t.FontSize;
        // Barre de titre Windows aux couleurs du thème (Windows 11 ; ignoré ailleurs)
        void Caption()
        {
            int cap = bg.R | bg.G << 8 | bg.B << 16, txt = t.Text.R | t.Text.G << 8 | t.Text.B << 16;      // COLORREF : 0x00BBGGRR
            var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            DwmSetWindowAttribute(h, 35, ref cap, 4); DwmSetWindowAttribute(h, 36, ref txt, 4);
        }
        if (new System.Windows.Interop.WindowInteropHelper(w).Handle == IntPtr.Zero) w.SourceInitialized += (_, _) => Caption(); else Caption();
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(w) == null) TitleBar(w);
        w.Resources["WsBg"] = w.Resources["WsBgSolid"] = B(bg); w.Resources["WsPanel"] = B(panel);
        w.Resources["WsDock"] = B(Color.FromRgb(panel.R, panel.G, panel.B));      // le dock passe au-dessus de la page : toujours plein
        if (ambiance) { w.Background = Ambient(t); w.Resources["WsBg"] = Brushes.Transparent; w.Resources["WsPanel"] = B(Color.FromArgb(130, panel.R, panel.G, panel.B)); }
        w.Resources["WsField"] = B(t.Field); w.Resources["WsFieldHover"] = B(t.FieldHover);
        w.Resources["WsText"] = B(t.Text); w.Resources["WsText2"] = B(t.Text2); w.Resources["WsBorder"] = B(t.Border);
        w.Resources["WsAccent"] = B(t.Accent); w.Resources["WsOnAccent"] = B(on); w.Resources["WsAccentSoft"] = B(Color.FromArgb(80, t.Accent.R, t.Accent.G, t.Accent.B));
        w.Resources["WsPanelRadius"] = new CornerRadius(t.Radius); w.Resources["WsButtonRadius"] = new CornerRadius(t.ButtonRadius);
        w.Resources["WsSmall"] = Math.Round(t.FontSize * .86);
        w.Resources["ControlCornerRadius"] = new CornerRadius(Math.Min(t.ButtonRadius, 8));

        // Contrôles standard (listes, champs, curseurs, barres de défilement) : mêmes couleurs
        w.Resources["CardBackgroundFillColorDefaultBrush"] = B(panel);
        w.Resources["ControlFillColorDefaultBrush"] = B(t.Field);
        w.Resources["ControlFillColorSecondaryBrush"] = B(t.FieldHover);
        w.Resources["ControlFillColorTertiaryBrush"] = B(t.FieldPress);
        w.Resources["CardStrokeColorDefaultBrush"] = w.Resources["DividerStrokeColorDefaultBrush"] = w.Resources["ControlStrokeColorDefaultBrush"] = B(t.Border);
        w.Resources["TextFillColorPrimaryBrush"] = B(t.Text);
        w.Resources["TextFillColorSecondaryBrush"] = B(t.Text2);
        foreach (var k in FluentAccent) w.Resources[k] = B(t.Accent);
        foreach (var k in new[] { "TextOnAccentFillColorPrimaryBrush", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" }) w.Resources[k] = B(on);
        // Listes déroulantes et menus : même forme Fluent, couleurs du thème (fond opaque un cran au-dessus des cartes, survol et choix comme les champs)
        var pop = B(Theme.Over(t.Field, panel));
        foreach (var k in new[] { "ComboBoxDropDownBackground", "ContextMenuBackground", "FlyoutBackground" }) w.Resources[k] = pop;
        foreach (var k in new[] { "ComboBoxDropDownBorderBrush", "ContextMenuBorderBrush", "FlyoutBorderBrush" }) w.Resources[k] = B(t.Border);
        foreach (var k in new[] { "ComboBoxItemBackgroundSelected", "MenuItemBackgroundSelected", "SubtleFillColorSecondaryBrush" }) w.Resources[k] = B(t.FieldHover);
        w.Resources["SubtleFillColorTertiaryBrush"] = B(t.FieldPress);
        foreach (var k in new[] { "ComboBoxDropDownForeground", "ComboBoxItemForeground", "ComboBoxItemForegroundSelected", "ContextMenuForeground" }) w.Resources[k] = B(t.Text);
        w.Resources["ComboBoxItemPillFillBrush"] = B(t.Accent);
        w.Resources["AccentControlElevationBorderBrush"] = Brushes.Transparent;
        foreach (var k in new[] { "ControlElevationBorderBrush", "TextControlElevationBorderBrush", "CircleElevationBorderBrush", "ControlStrokeColorDefaultBrush", "CardStrokeColorDefaultBrush" }) w.Resources[k] = Brushes.Transparent;      // aucun contour
        return (bg, panel);
    }

    void Preview()
    {
        var t = Theme.From(look);
        var (bg, panel) = Paint(this, t, cfg.Ambiance);
        CardRadii(t.Radius);
        static SolidColorBrush B(Color c) => new(c);

        // Lisibilité : texte sur le fond, sur les panneaux et sur les champs
        double min = new[] { Theme.Contrast(t.Text, bg), Theme.Contrast(t.Text, panel), Theme.Contrast(t.Text, Theme.Over(t.Field, panel)) }.Min();
        contrast.Text = badColors.Count > 0 ? "⚠ Couleur invalide : utilise le format #RRGGBB ou #AARRGGBB (elle n'est pas appliquée)."
            : min < 4.5 ? $"⚠ Texte peu lisible : contraste {min:0.0}:1, il faut 4,5:1"
            : $"Texte lisible (contraste minimal {min:0.0}:1)";
        contrast.Foreground = B(badColors.Count > 0 || min < 4.5 ? Color.FromRgb(232, 72, 85) : t.Text2);
    }

    // =====================================================================================
    // Mise en page : navigation à gauche, en-tête, réglages groupés en panneaux.
    // Les contrôles sont décrits une seule fois (pages) et replacés à chaque rendu.
    // =====================================================================================
    // Grande fenêtre (ex. agrandie sur un écran 1440p) : tout grandit avec elle au lieu de rester petit au milieu
    readonly ScaleTransform zoom = new();
    void Zoom() { zoom.ScaleX = zoom.ScaleY = Math.Clamp(Math.Min(ActualWidth / 1300, ActualHeight / 820), 1, 1.25) * UiScales[Math.Max(0, uiScale.SelectedIndex)] / 100; }

    internal void Refresh() => Render();      // ex. mise à jour trouvée pendant que les paramètres sont ouverts

    void Render()
    {
        rendered = look.Style;
        panelCards.Clear();
        int ui = cfg.Interface; bool flat = ui is 1 or 3;      // onglets et dock : la navigation est une rangée
        // Navigation : pages
        var nav = new StackPanel { Orientation = flat ? Orientation.Horizontal : Orientation.Vertical };
        bool mini = cfg.Mini;      // barre rétrécie : les icônes seules, le nom en info-bulle

        for (int i = 0; i < pages.Length; i++)
        {
            if (flat) { nav.Children.Add(Tab(BarTabXaml(ui), BarLabel(ui, Glyph(pages[i].Glyph, 18), L.T(pages[i].Name)), i, L.T(pages[i].Name))); continue; }
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            var g = Glyph(pages[i].Glyph, 16); g.Width = 20;
            label.Children.Add(g);
            if (!mini) label.Children.Add(new TextBlock { Text = L.T(pages[i].Name), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var tab = Tab(NavXamlH(compact ? 32 : 40, true), label, i, L.T(pages[i].Name));
            if (mini) tab.ToolTip = L.T(pages[i].Name);
            nav.Children.Add(tab);
        }
        rowH = compact ? 36 : 44;
        pill = new Border { Margin = new Thickness(12, 0, 12, 0), Height = rowH - 4 };
        pill.SetResourceReference(Border.BackgroundProperty, "WsAccentSoft"); pill.SetResourceReference(Border.CornerRadiusProperty, "WsButtonRadius");
        var pillLayer = new Canvas { Margin = nav.Margin, IsHitTestVisible = false };
        double navW = mini ? MiniW : compact ? 200 : 240;
        pill.Width = navW - 24; pillLayer.Children.Add(pill);
        bool sliding = navFrom >= 0 && Motion.On;
        if (sliding) Motion.Side(pill, Math.Max(0, navFrom - 24), navW - 24);
        PillAt(Environment.TickCount64);
        var navGrid = new Grid(); navGrid.Children.Add(pillLayer); navGrid.Children.Add(nav);
        var navCol = new DockPanel();
        var side = new Grid { Width = navW, ClipToBounds = true };
        var fold = SideToggle(mini, () => { navFrom = side.ActualWidth; cfg.SideCollapsed = !cfg.SideCollapsed; SaveConfig(); Render(); });
        DockPanel.SetDock(fold, Dock.Top);
        navCol.Children.Add(fold); navCol.Children.Add(navGrid);
        if (sliding) Motion.Side(side, navFrom, navW);      // toute la barre glisse ensemble, depuis sa largeur réelle (même reprise en plein mouvement)
        navFrom = -1;

        var p = pages[current];
        double side0 = compact ? 20 : 32;      // marge du contenu ; compact : tout est resserré, rien n'est retiré
        var head = new DockPanel { Margin = compact ? new Thickness(side0, 10, side0, 10) : new Thickness(32, 24, 32, 20) };
        var m = Take(msg);
        m.Margin = new Thickness(16, 0, 16, 0); m.MaxWidth = 380; m.VerticalAlignment = VerticalAlignment.Center;
        msg.TextAlignment = TextAlignment.Right;
        msg.SetResourceReference(TextBlock.ForegroundProperty, "WsText2"); msg.SetResourceReference(TextBlock.FontSizeProperty, "WsSmall");
        DockPanel.SetDock(m, Dock.Right);
        head.Children.Add(m);
        head.Children.Add(new TextBlock { Text = L.T(p.Name), FontSize = compact ? 24 : 34, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        // Sections : titre, puis une carte arrondie par réglage, sans contour, séparées par un petit espace
        var col = new StackPanel { MaxWidth = 920, Margin = new Thickness(side0, 0, side0, side0) };
        bool first = true;
        foreach (var s in Visible(p))
        {
            col.Children.Add(new TextBlock { Text = L.T(s.Title), FontSize = compact ? 14 : 15, FontWeight = FontWeights.SemiBold, Margin = compact ? new Thickness(14, first ? 0 : 14, 0, 6) : new Thickness(20, first ? 4 : 32, 0, 12) });
            first = false;
            col.Children.Add(Items(s));
        }
        // Bas de la barre : « Galerie », l'aperçu du fond actuel et ses couleurs (les paramètres se ferment et s'enregistrent : la galerie garde la main)
        var bottom = SideBottom(compact, mini || flat, () => { Close(); OpenGallery?.Invoke(); });
        // largeur finale dès le départ : pendant le glissement l'aperçu est dévoilé ou caché, jamais écrasé ; il apparaît en fondu
        if (Setup.Available != null) bottom.Children.Insert(0, UpdateButton(compact || flat, mini || flat));
        bottom.Margin = new Thickness(12, 12, 0, compact ? 8 : 12);
        bottom.Width = navW - 24; bottom.HorizontalAlignment = HorizontalAlignment.Left;
        if (sliding) Motion.Run(bottom, OpacityProperty, 0, 1, Motion.Standard);
        // trait fin entre la barre et la page, comme dans les albums
        var line = new Border { Width = 1, Margin = new Thickness(0, 16, 0, 16), Opacity = .6, HorizontalAlignment = HorizontalAlignment.Right };
        line.SetResourceReference(Border.BackgroundProperty, "WsBorder");
        if (ui == 2) line.Visibility = Visibility.Collapsed;      // barre flottante : son fond suffit
        UIElement bar = side;
        if (flat) { pill = null; navGrid.Children.Clear(); var host = new Border(); FillBar(host, ui, nav, null, bottom); bar = AlbumManager.SidePanel(host, ui); }
        else { side.Children.Add(navCol); side.Children.Add(bottom); side.Children.Add(line); if (ui == 2) bar = AlbumManager.SidePanel(new Border { Child = side }, ui); }
        if (!flat) side.SizeChanged += (_, e) => { foreach (UIElement x in bottom.Children) if (x is not Button) x.Visibility = e.NewSize.Height < 600 ? Visibility.Collapsed : Visibility.Visible; };      // fenêtre basse : l'aperçu laisse la place aux pages
        double keep = current == shownPage ? scroller?.VerticalOffset ?? 0 : 0;      // page seulement redessinée : on garde l'endroit où on était
        bool arrive = current != shownPage; shownPage = current;
        FrameworkElement body = col;
        if (ui == 3) body = Columns(col, arrive);
        else if (arrive) Motion.Cascade(col, pageDir);      // la nouvelle page arrive bloc par bloc, dans le sens de la navigation
        shownCol = body;
        scroller = Scroll(body); scroller.ScrollToVerticalOffset(keep);
        Content = Res(new Border { Child = AlbumManager.Body((FrameworkElement)bar, Dock3(head, null, null, scroller), ui, body), LayoutTransform = zoom }, Border.BackgroundProperty, "WsBg");
    }

    // ---------- Interfaces : la forme de l'application (paramètres, albums, favoris ; la galerie suit dans Overlay) ----------
    internal static readonly string[] Interfaces = { "Classique", "Onglets", "Îlots", "Dock" };
    readonly WrapPanel uiTiles = new() { Margin = new Thickness(0, 0, -10, -10) };

    /// <summary>Une vignette dessinée par interface ; un clic change tout de suite la fenêtre.</summary>
    void FillInterfaces()
    {
        uiTiles.Children.Clear();
        var back = cfg.Ambiance ? Ambient(Theme.From(look)) : null;
        for (int i = 0; i < Interfaces.Length; i++)
        {
            int n = i; bool on = cfg.Interface == n; string name = L.T(Interfaces[n]);
            var c = new Canvas { Width = 128, Height = 76, ClipToBounds = true };
            void R(double x, double y, double w, double h, string key, double r = 3, double o = 1)
            {
                var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(r), Opacity = o }; b.SetResourceReference(Border.BackgroundProperty, key);
                Canvas.SetLeft(b, x); Canvas.SetTop(b, y); c.Children.Add(b);
            }
            c.Background = back;
            switch (n)
            {
                case 1: R(0, 0, 128, 14, "WsPanel", 0); for (int k = 0; k < 4; k++) R(10 + k * 24, 5, 16, 3, k == 0 ? "WsAccent" : "WsText2", 1.5); R(10, 11.5, 16, 2, "WsAccent", 1); for (int k = 0; k < 4; k++) { R(24, 26 + k * 12, 50, 3, "WsText2", 1.5); R(92, 25 + k * 12, 12, 5, "WsAccent", 2.5); R(24, 34 + k * 12, 80, 1, "WsBorder", 0); } break;
                case 2: R(6, 6, 30, 64, "WsPanel", 6); for (int k = 0; k < 4; k++) R(11, 13 + k * 9, 20, 4, k == 0 ? "WsAccent" : "WsText2", 2); for (int k = 0; k < 4; k++) R(44, 6 + k * 16.5, 78, 13, "WsPanel", 5); break;
                case 3: for (int k = 0; k < 2; k++) { R(8 + k * 58, 8, 54, 20, "WsPanel", 4); R(8 + k * 58, 32, 54, 16, "WsPanel", 4); } R(30, 57, 68, 14, "WsPanel", 6); for (int k = 0; k < 4; k++) R(37 + k * 15, 60, 8, 8, k == 0 ? "WsAccent" : "WsText2", 3); break;
                default: R(0, 0, 32, 76, "WsPanel", 0); for (int k = 0; k < 4; k++) R(6, 10 + k * 9, 20, 4, k == 0 ? "WsAccent" : "WsText2", 2); for (int k = 0; k < 4; k++) R(40, 10 + k * 15, 80, 13, "WsPanel", 3); break;
            }
            var shot = new Border { Child = c, CornerRadius = new CornerRadius(6), Padding = new Thickness(0), ClipToBounds = true }; shot.SetResourceReference(Border.BackgroundProperty, "WsBgSolid");
            var sp = new StackPanel(); sp.Children.Add(shot); sp.Children.Add(new TextBlock { Text = name, Margin = new Thickness(2, 8, 0, 0) });
            var box = new Border { Child = sp, Padding = new Thickness(on ? 8 : 10), BorderThickness = new Thickness(on ? 2 : 0), Margin = new Thickness(0, 0, 10, 10) };
            box.SetResourceReference(Border.BackgroundProperty, "WsField"); box.SetResourceReference(Border.CornerRadiusProperty, "WsButtonRadius"); box.SetResourceReference(Border.BorderBrushProperty, "WsAccent");
            var t = new Button { Content = box, Template = TileTpl, Cursor = Cursors.Hand };
            AutomationProperties.SetName(t, name + (on ? L.T(" (choisi)") : ""));
            t.Click += (_, _) => { if (cfg.Interface == n) return; cfg.Interface = n; SaveConfig(); Preview(); FillInterfaces(); Dispatcher.BeginInvoke(Render); };
            uiTiles.Children.Add(t);
        }
    }

    /// <summary>Onglet (nom souligné) ou case du dock (icône sur son nom).</summary>
    internal static string BarTabXaml(int ui) =>
        $"<ControlTemplate {Ns} TargetType='RadioButton'><Grid Background='Transparent' Height='{(ui == 1 ? 44 : 54)}' MinWidth='{(ui == 1 ? 0 : 78)}' Margin='2,0'>" +
        "<Border x:Name='hov' CornerRadius='{DynamicResource WsButtonRadius}' Background='{DynamicResource WsField}' Opacity='0'" + (ui == 1 ? " Margin='0,5'" : "") + "/>" +
        (ui == 1 ? "<Border x:Name='sel' CornerRadius='1.5' Height='3' VerticalAlignment='Bottom' Margin='14,0' Background='{DynamicResource WsAccent}' Opacity='0'/>"
                 : "<Border x:Name='sel' CornerRadius='{DynamicResource WsButtonRadius}' Background='{DynamicResource WsAccentSoft}' Opacity='0'/>") +
        "<Border x:Name='bg' CornerRadius='{DynamicResource WsButtonRadius}' BorderBrush='Transparent' BorderThickness='1'/>" +
        $"<ContentPresenter x:Name='cp' Margin='{(ui == 1 ? 14 : 8)},0' HorizontalAlignment='Center' VerticalAlignment='Center' TextElement.Foreground='{{DynamicResource WsText2}}'/></Grid><ControlTemplate.Triggers>" +
        $"<Trigger Property='IsMouseOver' Value='True'>{Fade("hov", 1, Motion.Quick)}<Setter TargetName='cp' Property='TextElement.Foreground' Value='{{DynamicResource WsText}}'/></Trigger>" +
        $"<Trigger Property='IsChecked' Value='True'>{Fade("sel", 1, Motion.Quick)}<Setter TargetName='cp' Property='TextElement.Foreground' Value='{{DynamicResource WsText}}'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bg' Property='BorderBrush' Value='{DynamicResource WsAccent}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
    internal static FrameworkElement BarLabel(int ui, TextBlock g, string name)
    {
        if (ui == 1) return new TextBlock { Text = name, FontSize = 15, MaxWidth = 180, TextTrimming = TextTrimming.CharacterEllipsis };
        g.HorizontalAlignment = HorizontalAlignment.Center;
        return new StackPanel { Children = { g, new TextBlock { Text = name, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 110, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center } } };
    }
    /// <summary>Rangée d'onglets ou du dock : les lignes (elles défilent si la place manque), l'action éventuelle, puis « Galerie ».</summary>
    internal static void FillBar(Border host, int ui, UIElement rows, UIElement? action, StackPanel right)
    {
        right.Orientation = Orientation.Horizontal; right.Margin = new Thickness(8, 0, 0, 0); right.Width = double.NaN; right.VerticalAlignment = VerticalAlignment.Center;
        foreach (FrameworkElement b in right.Children) { b.Width = 52; b.Height = 40; b.Margin = new Thickness(6, 0, 0, 0); }
        var d = new DockPanel(); DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
        if (action != null) { DockPanel.SetDock(action, Dock.Right); ((FrameworkElement)action).VerticalAlignment = VerticalAlignment.Center; d.Children.Add(action); }
        var scroll = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scroll.PreviewMouseWheel += (_, e) => { if (scroll.ScrollableWidth <= 0) return; scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta); e.Handled = true; };
        d.Children.Add(scroll); host.Child = d; host.Width = double.NaN;
    }

    /// <summary>Dock : les sections en deux colonnes de hauteur voisine ; une seule quand la fenêtre est étroite.</summary>
    Grid Columns(StackPanel col, bool arrive)
    {
        var g = new Grid { MaxWidth = 1280, Margin = col.Margin };
        StackPanel a = new() { Margin = new Thickness(0, 0, 8, 0) }, b = new() { Margin = new Thickness(8, 0, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var all = col.Children.Cast<FrameworkElement>().ToList(); col.Children.Clear();
        double ha = 0, hb = 0;
        for (int i = 0; i + 1 < all.Count; i += 2)      // titre, puis ses cartes
        {
            all[i + 1].Measure(new Size(480, double.PositiveInfinity)); double h = all[i + 1].DesiredSize.Height + 50;
            bool left = ha <= hb; var to = left ? a : b;
            all[i].Margin = new Thickness(all[i].Margin.Left, to.Children.Count == 0 ? 4 : 26, 0, 10);
            to.Children.Add(all[i]); to.Children.Add(all[i + 1]);
            if (left) ha += h; else hb += h;
        }
        Grid.SetColumn(b, 1); g.Children.Add(a); g.Children.Add(b);
        void Fit(double w)
        {
            bool one = w < 760 || b.Children.Count == 0;
            Grid.SetColumnSpan(a, one ? 2 : 1); Grid.SetColumnSpan(b, one ? 2 : 1); Grid.SetColumn(b, one ? 0 : 1); Grid.SetRow(b, one ? 1 : 0);
            a.Margin = new Thickness(0, 0, one ? 0 : 8, 0); b.Margin = one ? new Thickness(0, 22, 0, 0) : new Thickness(8, 0, 0, 0);
        }
        Fit(ActualWidth > 0 ? ActualWidth / zoom.ScaleX - 64 : Width - 64);
        g.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        if (arrive) { Motion.Cascade(a, pageDir); Motion.Cascade(b, pageDir); }
        return g;
    }

    static string? ambPath; static System.Windows.Media.Imaging.BitmapSource? ambImg; static Color ambLight, ambDark;
    /// <summary>Le fond d'écran très flou sous un voile de la couleur du thème, juste assez épais pour que le texte reste lisible partout.</summary>
    internal static Brush Ambient(Theme t)
    {
        var bg = Color.FromRgb(t.Background.R, t.Background.G, t.Background.B);
        var path = Theme.WallpaperPath();
        if (path != ambPath)
        {
            ambPath = path; ambImg = null;
            try
            {
                if (path != null)
                {
                    var src = new System.Windows.Media.Imaging.FormatConvertedBitmap(Core.Load(path, 160), PixelFormats.Bgr32, null, 0);
                    var tiny = new System.Windows.Media.Imaging.TransformedBitmap(src, new ScaleTransform(12.0 / src.PixelWidth, 12.0 / src.PixelWidth)); tiny.Freeze();      // 12 px étirés : le flou ne coûte rien
                    var px = new byte[tiny.PixelWidth * 4 * tiny.PixelHeight]; tiny.CopyPixels(px, tiny.PixelWidth * 4, 0);
                    var cs = Enumerable.Range(0, px.Length / 4).Select(i => Color.FromRgb(px[i * 4 + 2], px[i * 4 + 1], px[i * 4])).OrderBy(Theme.Luminance).ToList();
                    (ambDark, ambLight, ambImg) = (cs[0], cs[^1], tiny);
                }
            }
            catch (Exception ex) { Log.Ex("Ambiance", ex); }
        }
        if (ambImg == null) return new SolidColorBrush(bg);
        double veil = .6;
        while (veil < .92 && new[] { ambDark, ambLight }.Any(c => Theme.Contrast(t.Text2, Theme.Over(Color.FromArgb((byte)(veil * 255), bg.R, bg.G, bg.B), c)) < 4.5)) veil += .04;
        var box = new Rect(0, 0, ambImg.PixelWidth, ambImg.PixelHeight);
        var g = new DrawingGroup(); RenderOptions.SetBitmapScalingMode(g, BitmapScalingMode.HighQuality);
        g.Children.Add(new ImageDrawing(ambImg, box)); g.Children.Add(new GeometryDrawing(new SolidColorBrush(bg) { Opacity = veil }, null, new RectangleGeometry(box)));
        var br = new DrawingBrush(g) { Stretch = Stretch.UniformToFill, Viewbox = new Rect(.06, .06, .88, .88) }; br.Freeze();      // bords de l'image étirée hors du cadre
        return br;
    }

    // ---------- Barre latérale (paramètres et albums) : rétrécissable, bas commun ----------
    internal const double MiniW = 72;
    double navFrom = -1;      // largeur de la barre avant un pliage / dépliage : point de départ du glissement
    static readonly string IconBtnXaml =
        $"<ControlTemplate {Ns} TargetType='Button'><Border x:Name='bg' Background='Transparent' CornerRadius='{{DynamicResource WsButtonRadius}}' BorderThickness='1' BorderBrush='Transparent'>" +
        "<ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' Margin='{TemplateBinding Padding}' VerticalAlignment='Center' TextElement.Foreground='{DynamicResource WsText2}'/></Border><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Background' Value='{DynamicResource WsField}'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bg' Property='BorderBrush' Value='{DynamicResource WsAccent}'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";

    /// <summary>Petit bouton d'icône discret (survol = fond neutre).</summary>
    internal static Button IconButton(string glyph, string name)
    {
        var b = new Button { Template = Tpl(IconBtnXaml), Content = Glyph(glyph, 16), Cursor = Cursors.Hand, FocusVisualStyle = null, Width = 44, Height = 36, Padding = new Thickness(0), ToolTip = L.T(name) };
        AutomationProperties.SetName(b, L.T(name));
        return b;
    }

    /// <summary>Ligne d'action dans la barre (icône + texte, aligné sur les pages) ; barre pliée : l'icône seule, le texte en info-bulle.</summary>
    internal static Button NavButton(string glyph, string text, bool mini)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var g = Glyph(glyph, 14); g.Width = 20; sp.Children.Add(g);
        if (!mini) sp.Children.Add(new TextBlock { Text = L.T(text), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Template = Tpl(IconBtnXaml), Content = sp, Cursor = Cursors.Hand, FocusVisualStyle = null, Height = 40, Margin = new Thickness(12, 2, 12, 2),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 0, 12, 0) };
        if (mini) b.ToolTip = L.T(text);
        AutomationProperties.SetName(b, L.T(text));
        return b;
    }

    /// <summary>Bouton qui plie / déplie la barre latérale, aligné sur la colonne des icônes.</summary>
    internal static Button SideToggle(bool mini, Action toggle)
    {
        var b = IconButton(mini ? "\uE76C" : "\uE76B", mini ? "Agrandir la barre latérale" : "Réduire la barre latérale");
        b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(16, 8, 0, 4);
        b.Click += (_, _) => toggle();
        return b;
    }

    /// <summary>Bas de la barre latérale : bouton « Galerie », aperçu du fond actuel et ses couleurs (d'où viennent les teintes des thèmes dynamiques).
    /// Barre rétrécie : le bouton seul, en icône.</summary>
    internal static StackPanel SideBottom(bool compact, bool mini, Action open)
    {
        var btn = new Button { Template = Tpl(GalleryBtnXaml), Cursor = Cursors.Hand, FocusVisualStyle = null, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0, Padding = new Thickness(0), Height = compact ? 40 : 56 };
        var ol = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        ol.Children.Add(Glyph("\uE8B9", 20));
        if (!mini) ol.Children.Add(new TextBlock { Text = L.T("Galerie"), FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        else btn.ToolTip = L.T("Ouvrir la galerie");
        btn.Content = ol;
        AutomationProperties.SetName(btn, L.T("Ouvrir la galerie"));
        btn.Click += (_, _) => open();
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        sp.Children.Add(btn);
        if (mini) return sp;
        var wp = new Border { Height = compact ? 64 : 96, Margin = new Thickness(0, compact ? 6 : 10, 0, 0), Background = WallThumb() is ImageSource ws ? new ImageBrush(ws) { Stretch = Stretch.UniformToFill } : null, ToolTip = L.T("Fond d'écran actuel") };
        wp.SetResourceReference(Border.CornerRadiusProperty, "WsButtonRadius");
        if (wp.Background == null) wp.SetResourceReference(Border.BackgroundProperty, "WsField");
        sp.Children.Add(wp);
        var sig = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, compact ? 5 : 8, 0, 0), ToolTip = L.T("Couleurs du fond d'écran actuel") };
        foreach (var c in Theme.Wallpaper().Palette) sig.Children.Add(new Border { Width = 16, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(2, 0, 2, 0), Background = new SolidColorBrush(c) });
        sp.Children.Add(sig);
        return sp;
    }

    static bool updating;      // téléchargement en cours : gardé même si la page est redessinée, pour ne pas le lancer deux fois

    /// <summary>Gros bouton « Mettre à jour », au-dessus de « Galerie », plein à la couleur d'accent ; barre pliée : l'icône seule.</summary>
    static Button UpdateButton(bool compact, bool mini)
    {
        var text = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold };
        var btn = new Button { Template = Tpl(GalleryBtnXaml.Replace("WsText", "WsOnAccent").Replace("Value='{DynamicResource WsAccent}'", "Value='{DynamicResource WsText}'").Replace("WsAccentSoft", "WsAccent")),
            Cursor = Cursors.Hand, FocusVisualStyle = null, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0, Padding = new Thickness(0), Height = compact ? 48 : 64, Margin = new Thickness(0, 0, 0, compact ? 6 : 10) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        static TextBlock On(TextBlock tb) { tb.SetResourceReference(TextBlock.ForegroundProperty, "WsOnAccent"); return tb; }      // le style des textes ignore la couleur du modèle
        row.Children.Add(On(Glyph("\uE896", 20)));
        if (!mini)
        {
            var col = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(On(text)); col.Children.Add(On(new TextBlock { Text = "Version " + Setup.Available, FontSize = 12 }));
            row.Children.Add(col);
        }
        else btn.ToolTip = L.T("Mettre à jour vers " + Setup.Available);
        btn.Content = row;
        AutomationProperties.SetName(btn, L.T("Mettre à jour vers " + Setup.Available));
        void State() { text.Text = L.T(updating ? "Téléchargement…" : "Mettre à jour"); btn.IsEnabled = !updating; btn.Opacity = updating ? .6 : 1; }
        State();
        btn.Click += async (_, _) => { if (updating) return; updating = true; State(); try { await Setup.Apply(); } finally { updating = false; State(); } };
        return btn;
    }

    IEnumerable<Section> Visible(PageDef p) => p.Sections.Where(s => (editorOpen || !s.Editor) && s.Items.Length > 0);

    UIElement? ItemText(Item it)
    {
        if (it.Title == "" && it.Desc == null) return null;
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
        if (it.Title != "") sp.Children.Add(new TextBlock { Text = L.T(it.Title), FontSize = compact ? 14 : 15, TextWrapping = TextWrapping.Wrap });
        if (it.Desc is string s) { sp.ToolTip = L.T(s); if (it.Ctrl != null) AutomationProperties.SetHelpText(it.Ctrl, L.T(s)); }
        else if (it.Desc is TextBlock tb) sp.Children.Add(Small((TextBlock)Take(tb)));
        return sp;
    }

    /// <summary>Une ligne : texte à gauche et contrôle à droite, ou contrôle sous le texte.</summary>
    const double FlexMax = 560;
    static Grid Line(UIElement? text, FrameworkElement? c, bool right, Thickness margin)
    {
        var g = new Grid { Margin = margin };
        if (text != null) g.Children.Add(text);
        if (c == null) return g;
        if (right)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (c.MaxWidth == FlexMax) c.Width = double.NaN;
            c.Margin = new Thickness(24, 0, 0, 0); c.VerticalAlignment = VerticalAlignment.Center; c.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(c, 1);
        }
        else
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            c.Margin = new Thickness(0, text == null ? 0 : 12, 0, 0); c.VerticalAlignment = VerticalAlignment.Top;
            // Liste ou champ sous son titre : largeur du panneau, mais 560 px au plus (fenêtre agrandie : une liste de 2000 px ne se lit pas)
            if (c is ComboBox || c is TextBox && (double.IsNaN(c.Width) || c.MaxWidth == FlexMax))
            {
                c.MaxWidth = FlexMax;
                g.SizeChanged += (_, e) => c.Width = Math.Min(FlexMax, e.NewSize.Width);
            }
            c.HorizontalAlignment = c is Button || c is CheckBox || !double.IsNaN(c.Width) || c.MaxWidth == FlexMax ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            Grid.SetRow(c, 1);
        }
        g.Children.Add(c);
        return g;
    }

    /// <summary>
    /// Réglages d'une section : une carte par réglage, sans contour. Les cartes d'un groupe se suivent à 3 px ;
    /// seuls le haut de la première et le bas de la dernière sont très arrondis. Un élément sans titre reste dans la carte du réglage au-dessus.
    /// </summary>
    StackPanel Items(Section s)
    {
        double pad = compact ? 6 : 18, inset = compact ? 14 : 20;
        var cards = new List<StackPanel>();
        var firstCtrl = new List<FrameworkElement?>();
        foreach (var it in s.Items)
        {
            var c = it.Ctrl == null ? null : Take(it.Ctrl);
            if (it.Title != "" || it.Card || cards.Count == 0) { cards.Add(new StackPanel()); firstCtrl.Add(c); }
            cards[^1].Children.Add(Line(ItemText(it), c, !it.Wide, new Thickness(inset, cards[^1].Children.Count == 0 ? pad : 0, inset, pad)));
        }
        var sp = new StackPanel();
        for (int i = 0; i < cards.Count; i++)
        {
            var b = new Border { Child = cards[i], Margin = new Thickness(0, i == 0 ? 0 : cfg.Interface == 2 ? compact ? 5 : 8 : compact ? 2 : 3, 0, 0) };
            if (cfg.Interface == 1) { b.BorderThickness = new Thickness(0, 0, 0, i == cards.Count - 1 ? 0 : 1); b.SetResourceReference(Border.BorderBrushProperty, "WsBorder"); }      // onglets : une liste à plat, un trait entre les lignes
            else b.SetResourceReference(Border.BackgroundProperty, "WsPanel");
            if (firstCtrl[i] is { } fc) b.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = fc });      // contrôle masqué = ligne masquée
            panelCards.Add((b, i == 0, i == cards.Count - 1));
            sp.Children.Add(b);
        }
        CardRadii(Theme.From(look).Radius);
        return sp;
    }

    // Arrondi du thème aux extrémités d'un groupe, plus petit entre deux cartes d'un même groupe
    void CardRadii(double r)
    {
        double inner = Math.Min(4, r);
        foreach (var (b, first, last) in panelCards)
        {
            double top = cfg.Interface == 1 ? 0 : first || cfg.Interface == 2 ? r : inner, bot = cfg.Interface == 1 ? 0 : last || cfg.Interface == 2 ? r : inner;
            b.CornerRadius = new CornerRadius(top, top, bot, bot);
        }
    }

    static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    static DockPanel Dock3(UIElement? top, UIElement? left, UIElement? bottom, UIElement fill)
    {
        var d = new DockPanel();
        if (top != null) { DockPanel.SetDock(top, Dock.Top); d.Children.Add(top); }
        if (bottom != null) { DockPanel.SetDock(bottom, Dock.Bottom); d.Children.Add(bottom); }
        if (left != null) { DockPanel.SetDock(left, Dock.Left); d.Children.Add(left); }
        d.Children.Add(fill);
        return d;
    }

    // =====================================================================================
    // Raccourcis, dossiers, doublons, enregistrement
    // =====================================================================================
    /// <summary>Champ de saisie d'un raccourci global. Les raccourcis optionnels se désactivent avec Suppr ou Retour arrière.</summary>
    UIElement HotkeyField(int id, Func<string> get, Action<string> set, bool optional)
    {
        var tb = new TextBox { IsReadOnly = true, Text = get() == "" ? L.T("(désactivé)") : get(), Width = 220, TextAlignment = TextAlignment.Center, Cursor = Cursors.Hand };
        tb.GotKeyboardFocus += (_, _) => { hotkeys.Suspend(); tb.Text = L.T("Appuie sur la combinaison…"); };
        tb.LostKeyboardFocus += (_, _) => { hotkeys.Resume(); tb.Text = get() == "" ? L.T("(désactivé)") : get(); };
        tb.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            // Windows garde pour lui la plupart des Win + lettre (Win+W : widgets) : la lettre n'arrive jamais ici
            if (k is Key.LWin or Key.RWin) { msg.Text = "⚠ Windows réserve les raccourcis Win + lettre : utilise Ctrl + Alt + une lettre"; return; }
            if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
            var m = Keyboard.Modifiers;
            if (k == Key.Escape && m == ModifierKeys.None) { Keyboard.ClearFocus(); return; }
            if (optional && k is Key.Delete or Key.Back && m == ModifierKeys.None)
            {
                hotkeys.Register(id, ""); set("");
                if (SaveConfig()) msg.Text = "";      // le champ affiche déjà « (désactivé) »
                Keyboard.ClearFocus(); return;
            }
            if (m == ModifierKeys.None) { msg.Text = "⚠ Ajoute Ctrl, Alt, Maj ou Win à la touche."; return; }
            var parts = new List<string>();
            if (m.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (m.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (m.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (m.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(k.ToString());
            var combo = string.Join("+", parts);
            var others = new[] { cfg.Hotkey, cfg.HotkeyNext, cfg.HotkeyPrev, cfg.HotkeySettings }.Where(x => x != get());
            if (others.Contains(combo, StringComparer.OrdinalIgnoreCase)) { msg.Text = "⚠ " + combo + " est déjà utilisé par un autre raccourci de Jirynum."; return; }
            if (hotkeys.Register(id, combo))
            {
                set(combo);
                if (SaveConfig()) msg.Text = "";      // le champ affiche déjà la combinaison
                Keyboard.ClearFocus();
            }
            else msg.Text = "⚠ " + combo + " est invalide ou déjà utilisé par une autre application.";
        };
        return tb;
    }

    /// <summary>Champ de saisie d'une touche de la galerie (une touche seule suffit).</summary>
    readonly List<TextBox> galleryKeyBoxes = new();
    UIElement GalleryKeyField(Overlay.GalleryKey g)
    {
        string Shown() => Overlay.Pretty(Overlay.KeyOf(cfg, g.Id));
        var tb = new TextBox { IsReadOnly = true, Text = Shown(), Width = 220, TextAlignment = TextAlignment.Center, Cursor = Cursors.Hand, Tag = g.Id };
        galleryKeyBoxes.Add(tb);
        tb.GotKeyboardFocus += (_, _) => tb.Text = L.T("Appuie sur une touche…");
        tb.LostKeyboardFocus += (_, _) => tb.Text = Shown();
        tb.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            if (k == Key.Escape) { Keyboard.ClearFocus(); return; }
            var combo = Overlay.Combo(k, Keyboard.Modifiers);
            var other = Overlay.GalleryKeys.FirstOrDefault(o => o.Id != g.Id && Overlay.Pretty(Overlay.KeyOf(cfg, o.Id)) == Overlay.Pretty(combo));
            if (other != null) { msg.Text = "⚠ " + Overlay.Pretty(combo) + " sert déjà à « " + other.Name + " »."; return; }
            if (combo == g.Default) cfg.GalleryKeys.Remove(g.Id); else cfg.GalleryKeys[g.Id] = combo;
            if (SaveConfig()) { msg.Text = ""; Keyboard.ClearFocus(); }
        };
        return tb;
    }

    /// <summary>Ligne « champ + Parcourir… » pour choisir un dossier.</summary>
    DockPanel FolderRow(TextBox tb, string title, params Button[] extra)
    {
        AutomationProperties.SetName(tb, L.T(title));
        var browse = Btn("Parcourir…");
        browse.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = L.T(title) };
            if (Directory.Exists(tb.Text)) d.InitialDirectory = tb.Text;
            if (d.ShowDialog(this) == true) tb.Text = d.FolderName;
        };
        // Champ déjà rempli : assombri et bloqué, « Modifier » le rouvre et remet « Parcourir… »
        var edit = Btn("Modifier");
        var hint = new TextBlock { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "WsText2");
        void ShowHint() => hint.Visibility = tb.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        tb.TextChanged += (_, _) => ShowHint(); ShowHint();
        var box = new Grid(); box.Children.Add(tb); box.Children.Add(hint);
        bool editing = false;
        void Lock(bool on)
        {
            if (editing) return;
            tb.IsEnabled = !on; box.Opacity = on ? .5 : 1;
            edit.Content = L.T("Modifier");
            edit.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            browse.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }
        // « Modifier » débloque le champ et devient « Enregistrer » ; Entrée enregistre aussi
        void Commit() { editing = false; Save(); Lock(tb.Text != ""); RefreshWe(); }
        edit.Click += (_, _) =>
        {
            if (editing) { Commit(); return; }
            Lock(false); editing = true;
            edit.Content = L.T("Enregistrer"); edit.Visibility = Visibility.Visible;
            tb.Focus(); tb.SelectAll();
        };
        tb.KeyDown += (_, e) => { if (e.Key != Key.Enter) return; if (editing) Commit(); else Save(); };
        Lock(tb.Text != "");
        lockRows[tb] = (hint, Lock);
        var row = new DockPanel();
        foreach (var b in extra.Append(browse).Append(edit)) { b.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
        row.Children.Add(box);
        return row;
    }
    readonly Dictionary<TextBox, (TextBlock Hint, Action<bool> Lock)> lockRows = new();

    async Task ScanDuplicates(Button scan)
    {
        dupCts?.Cancel();
        var ct = (dupCts = new CancellationTokenSource()).Token;
        var f = folder.Text.Trim();
        scan.IsEnabled = false; dupDelete.Visibility = Visibility.Collapsed; dups = null;
        dupInfo.Text = L.T("Analyse…"); dupInfo.Visibility = Visibility.Visible;
        try
        {
            var groups = await Task.Run(() => Walls.Duplicates(f, (d, t) => Dispatcher.BeginInvoke(() => { if (!ct.IsCancellationRequested) dupInfo.Text = $"Analyse… {d} / {t}"; }), ct), ct);
            int n = groups.Sum(g => g.Count - 1);
            long bytes = groups.Sum(g => g.Skip(1).Sum(p => { try { return new FileInfo(p).Length; } catch { return 0L; } }));
            dups = groups;
            dupInfo.Text = n == 0 ? "Aucun doublon." : $"{n} doublon(s) dans {groups.Count} groupe(s), {Walls.Mo(bytes)}.\nExemple : {Path.GetFileName(groups[0][1])} = {Path.GetFileName(groups[0][0])}";
            dupDelete.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Ex("Doublons", ex); dupInfo.Text = "⚠ " + ex.Message; }
        finally { scan.IsEnabled = true; }
    }

    async Task DeleteDuplicates()
    {
        if (dups == null) return;
        var files = dups.SelectMany(g => g.Skip(1)).ToList();
        if (!AlbumManager.Confirm(this, cfg, L.T($"Mettre {files.Count} doublon(s) à la corbeille ?\nUn exemplaire de chaque image est gardé."))) return;
        dupDelete.IsEnabled = false;
        bool ok = await Task.Run(() => Walls.Recycle(files));
        foreach (var f in files) if (!File.Exists(f)) Library.Forget(f);      // un fichier resté en place (corbeille refusée) garde ses favoris et son historique
        dupDelete.IsEnabled = true; dupDelete.Visibility = Visibility.Collapsed; dups = null;
        dupInfo.Text = ok ? $"{files.Count} doublon(s) mis à la corbeille." : "⚠ Certains fichiers n'ont pas pu être supprimés (utilisés par une autre application ?).";
        RefreshInfo();
    }

    async void RefreshWe()
    {
        var wf = weFolder.Text.Trim();
        var f = await Task.Run(() => Core.FindWE(new Config { WeFolder = wf }));
        if (wf != weFolder.Text.Trim()) return;      // saisie modifiée entre-temps
        weInfo.Text = f == null ? "Aucun fond trouvé. Installe-en via le Workshop Steam ou indique le dossier."
                    : f.Value.Exe == null ? "Wallpaper Engine absent : seuls les fonds vidéo seront lus."
                    : "";
        weInfo.Visibility = weInfo.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        // dossier trouvé tout seul : affiché dans le champ (resté vide, donc toujours automatique), assombri, avec « Modifier »
        if (!lockRows.TryGetValue(weFolder, out var r)) return;
        r.Hint.Text = L.T(f?.Exe != null ? "auto : " + Path.GetDirectoryName(f.Value.Exe) : "Non détecté");
        r.Lock(wf != "" || f?.Exe != null);
    }

    async void RefreshInfo()
    {
        int v = ++infoVer;
        var f = folder.Text.Trim();
        info.Text = "Analyse du dossier…";
        var (code, n) = await Task.Run(() => Core.FolderState(f));
        if (v != infoVer) return;
        info.Text = code switch
        {
            1 => "Aucun dossier choisi. Clique sur « Parcourir… » pour en ajouter un.",
            2 => "Ce dossier est introuvable.",
            3 => "Ce dossier ne contient aucune image (jpg, png, bmp, webp).",
            _ => $"{n} fond(s) d'écran trouvé(s)."
        };
    }

    async void RefreshCache()
    {
        long b = await Task.Run(() => { try { return Walls.CacheSize(); } catch { return 0L; } });
        cacheInfo.Text = "Taille actuelle : " + Walls.Mo(b);
    }

    void AutoSave() { if (loading || !IsLoaded) return; autoSave.Stop(); autoSave.Start(); }

    void Save()
    {
        autoSave.Stop(); dirty = false;
        static bool Time(string s) => TimeSpan.TryParse(s, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1);
        if (!Time(dayStart.Text.Trim()) || !Time(nightStart.Text.Trim())) { msg.Text = "⚠ Heures jour / nuit invalides : utilise le format HH:MM (ex. 07:00)."; return; }

        cfg.Folder = folder.Text.Trim(); cfg.BlurPct = (int)blur.Value; cfg.Blur = (cfg.BlurPct.Value * 3 + 50) / 100; cfg.WeFolder = weFolder.Text.Trim();
        cfg.Style = Math.Max(0, style.SelectedIndex);
        cfg.Accent = accent.IsChecked == true; cfg.Startup = startup.IsChecked == true; cfg.WindowsColors = winColors.IsChecked == true; cfg.StartInBackground = bgStart.IsChecked == true;
        if (cfg.Fit != Math.Max(0, fit.SelectedIndex))      // le fond actuel suit le nouvel ajustement, sans attendre le prochain changement de fond
        {
            cfg.Fit = Math.Max(0, fit.SelectedIndex);
            int f = cfg.Fit;
            if (!cfg.FitFor.ContainsKey(Library.Current?.Image ?? "")) _ = Task.Run(() => { try { Walls.SetFit(f); } catch (Exception ex) { Log.Ex("Ajustement du fond", ex); } });      // le fond actuel a son propre ajustement : il le garde
        }
        cfg.RotateOn = rotOn.IsChecked == true; cfg.RotateShuffle = rotShuffle.IsChecked == true; cfg.RotatePerMonitor = rotPerScreen.IsChecked == true;
        cfg.RotateMinutes = Intervals[Math.Max(0, rotEvery.SelectedIndex)]; cfg.RotateSource = Math.Min(2, Math.Max(0, rotSrc.SelectedIndex)); if (rotSrc.SelectedIndex >= 2) cfg.RotateAlbum = AlbumNames()[rotSrc.SelectedIndex - 2];
        cfg.PauseFullscreen = pauseFull.IsChecked == true; cfg.PauseOnBattery = pauseBattery.IsChecked == true;
        cfg.DayNightOn = dayNight.IsChecked == true; cfg.DayFolder = dayFolder.Text.Trim(); cfg.NightFolder = nightFolder.Text.Trim();
        cfg.DayStart = dayStart.Text.Trim(); cfg.NightStart = nightStart.Text.Trim();
        cfg.MinRes = Math.Max(0, minRes.SelectedIndex); cfg.Orientation = Math.Max(0, orient.SelectedIndex);
        cfg.CacheMB = CacheSizes[Math.Max(0, cacheMax.SelectedIndex)];
        cfg.UiScale = UiScales[Math.Max(0, uiScale.SelectedIndex)];
        cfg.SoundVolume = (int)soundVol.Value; cfg.AnimSpeed = Math.Max(0, animSpeed.SelectedIndex);
        cfg.AnimCascade = animCascade.IsChecked == true; cfg.AnimPress = animPress.IsChecked == true; cfg.AnimRecede = animRecede.IsChecked == true; cfg.AnimWallFade = animWallFade.IsChecked == true;
        Motion.Apply(cfg); Sfx.Volume = cfg.SoundVolume / 100.0;      // effet immédiat
        foreach (var (name, tb) in keys) cfg.SetKey(name, tb.Text.Trim());
        // Apparence
        foreach (var l in same ? new[] { look } : new[] { look, other })      // thème perso choisi : ses modifications y sont gardées
        { int i = Mine(l); if (i >= 0) cfg.MyThemes[i] = l.Clone(); }
        cfg.Look = SLook.Clone(); cfg.SameStyle = same; cfg.GalleryLook = same ? null : GLook.Clone(); cfg.Compact = compact;
        Core.EnsureFolder(cfg); folder.Text = cfg.Folder;      // champ vide = retour au dossier par défaut
        cfg.FirstRunDone = true;
        if (!SaveConfig()) return;
        try { Core.SetStartup(cfg.Startup); } catch (Exception ex) { Log.Ex("Démarrage automatique", ex); }
        if (cfg.WindowsColors) Core.WindowsColors(cfg);
        rot.Restart();
        Widgets.Sync();      // couleurs du thème
        msg.Text = "";      // rien à signaler : seules les erreurs s'affichent
        RefreshInfo();
    }
}
