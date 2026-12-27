using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace WallSwitch;

// Un style = quelques paramètres. Pour en ajouter un, ajoute une ligne dans Styles.
//          nom, largeur/hauteur centre, largeur/hauteur côtés, écart, inclinaison, relevé, arrondi
record St(string Name, double W0, double H0, double SW, double SH, double Gap,
          double Skew, double Rise, double Radius);

class Card
{
    public Item It = null!;
    public Border Box = null!;
    public ImageBrush B = new() { Stretch = Stretch.UniformToFill };
    public CancellationToken Ct;   // annulé quand la liste est remplacée (page suivante, nouvelle recherche…)
    public int State;              // 0 vide, 1 chargement, 2 chargé, 3 erreur
    public bool Near, Hd;          // Hd : image pleine définition demandée (carte sélectionnée)
    public double Aspect = 16.0 / 9;      // largeur / hauteur de l'image : forme « entière » de la carte quand elle est sélectionnée
}

class Overlay : Window
{
    internal static readonly St[] Styles =
    {
        new("Arc",     640, 360, 200, 340,  16, -9,  0, 14),
        new("Bandes",  560, 320,  60, 320,  10,  0,  0,  6),
        new("Cartes",  600, 338, 420, 236, -90,  0, 50, 22),
        new("Pellicule", 560, 315, 320, 180, 12,  0,  0,  4),
        new("Vitrine", 960, 540, 180, 100,  24,  0,  0, 16),
        new("Cascade", 600, 338, 300, 170,  20,  0, -60, 14),
        new("Inclinées", 600, 338, 300, 338, 8, 12,  0, 10),
    };
    internal static string[] StyleNames => Styles.Select(s => s.Name).ToArray();

    static Brush Placeholder = new SolidColorBrush(Color.FromRgb(38, 38, 52));
    static Brush Edge = new SolidColorBrush(Color.FromArgb(210, 255, 255, 255));
    ControlTemplate tpl = null!;       // modèle des boutons, construit d'après le thème (lu une fois, partagé)
    Theme T = null!;

    [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [System.Runtime.InteropServices.DllImport("gdi32")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, uint rop);

    // Prend vraiment le premier plan : Windows refuse parfois à une appli en arrière-plan, et la frappe part alors dans l'autre application.
    static void ForceForeground(IntPtr h)
    {
        uint me = GetCurrentThreadId(), other = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        bool attach = other != 0 && other != me && AttachThreadInput(me, other, true);
        SetForegroundWindow(h);
        if (attach) AttachThreadInput(me, other, false);
    }

    readonly Config cfg;
    readonly Action openSettings;
    readonly Func<string, Task>? choose;      // mode « choisir une image » (écran de verrouillage) : reçoit le fichier choisi au lieu de l'appliquer en fond
    readonly Canvas cv = new();
    readonly List<Card> cards = new();
    readonly TextBox jump = new() { MinWidth = 16, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBlock jumpTotal = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = .6 };
    readonly TextBlock counterChev = new() { Text = "\uE70D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Opacity = .7, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    Button counter = null!; Border jumpBox = null!;      // compteur cliquable (pastille) et son champ « aller à »
    readonly TextBlock status = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), MaxWidth = 280, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBox search = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, CaretBrush = Brushes.White, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(2, 7, 2, 7) };
    readonly TextBlock hint = new() { Foreground = Brushes.White, Opacity = .5, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
    readonly ProgressBar loadingBar = new() { IsIndeterminate = true, Height = 3, Margin = new Thickness(4, 8, 4, 0), Foreground = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed };
    readonly TextBlock emptyTitle = new() { Foreground = Brushes.White, FontSize = 24, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock emptySub = new() { Foreground = Brushes.White, Opacity = .8, FontSize = 14, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    Button emptyBtn = null!, styleBtn = null!, sourceBtn = null!, storeBtn = null!, colorBtn = null!, screenBtn = null!, sortBtn = null!, shuffleBtn = null!;
    string? restoreAt;      // fond à resélectionner au premier chargement (galerie rouverte là où on l'avait laissée)
    readonly List<(string Id, Walls.RECT Rect)> monitors = Walls.Monitors();
    int screen = -1, color;          // écran ciblé (-1 = tous), filtre de couleur (sources en ligne)
    Action? confirmAct;              // Suppr : confirmation en attente
    Border empty = null!, bar = null!;
    readonly Border bgA = new() { IsHitTestVisible = false }, bgB = new() { IsHitTestVisible = false, Opacity = 0 };   // fond flou + calque de fondu

    readonly TextBlock caption = new() { Foreground = Brushes.White, FontSize = 20, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 900 };
    int capSel = -1, capCount = -1;
    double[] wArr = Array.Empty<double>(), hArr = Array.Empty<double>(), xArr = Array.Empty<double>();
    readonly DispatcherTimer searchTimer = new();
    readonly DispatcherTimer hdTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };     // on reste un instant sur une carte : version nette
    Action? emptyAct;
    CancellationTokenSource? listCts, applyCts;
    string source = "Local";
    int page = 1, reqVer, applyVer, bgVer;
    double pos, target;
    int srcEnter;          // changement de source : sens d'arrivée des nouvelles cartes (0 = pas d'animation)
    bool peeked;           // galerie retirée pour laisser voir le bureau pendant un changement de fond
    CancellationTokenSource? holdCts;      // attente « voir le nouveau fond » : un clic ou une touche l'écourte
    readonly Grid root = new();
    bool ticking, closed, loading, applying, hasNext, relayout;
    int Sel => (int)Math.Round(target);

    public Overlay(Config c, Action openSettings, Func<string, Task>? choose = null)
    {
        cfg = c; this.openSettings = openSettings; this.choose = choose;
        ReadTheme();
        Core.WallpaperChanged += Recolor;
        Placeholder = new SolidColorBrush(T.Dark ? Color.FromRgb(38, 38, 52) : Color.FromRgb(222, 224, 232));
        Edge = Br(t => t.Edge);                        // contour de la carte sélectionnée (accent par défaut)
        FontFamily = T.Font; FontSize = T.FontSize;
        var txt = Br(t => t.Text);
        status.Foreground = txt; search.Foreground = txt; search.CaretBrush = txt; hint.Foreground = txt;
        jump.Foreground = txt; jump.CaretBrush = txt; jumpTotal.Foreground = txt; counterChev.Foreground = txt;
        emptyTitle.Foreground = txt; emptySub.Foreground = txt; caption.Foreground = txt;
        loadingBar.Foreground = Br(t => t.Accent);
        foreach (var tb in new[] { status, hint, caption, emptyTitle, emptySub }) L.Hook(tb);      // textes traduits en anglais
        if (cfg.Style < 0 || cfg.Style >= Styles.Length) cfg.Style = 0;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        // Arrière-plan : capture du bureau légèrement floutée (jamais assombrie). Sans flou : fenêtre quasi invisible.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));      // invisible, mais capte les clics
        var blurred = Capture(cfg.BlurLevel);
        if (blurred != null) bgA.Background = new ImageBrush(blurred) { Stretch = Stretch.Fill };
        Title = L.T("Jirynum – Galerie");      // nom lu par les lecteurs d'écran et Alt+Tab
        Topmost = true; ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize;
        Left = 0; Top = 0;
        Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight;

        root.Children.Add(bgA); root.Children.Add(bgB);
        root.Children.Add(cv);
        // Barre, pied de page et panneau central grandissent avec l'écran, comme les cartes (base : 1920 px de large)
        double z = Math.Max(1, Width / 1920.0) * Math.Clamp(cfg.UiScale, 50, 300) / 100.0;      // échelle de l'interface (Général)
        if (cfg.ShuffleSeed == 0) cfg.ShuffleSeed = Random.Shared.Next(1, int.MaxValue);
        if (choose == null && Core.ActiveSources(cfg).Contains(cfg.GallerySource))      // on reprend où on en était (pas pour le choix de l'écran de verrouillage)
        {
            source = cfg.GallerySource; page = Math.Max(1, cfg.GalleryPage); restoreAt = cfg.GalleryAt;
            if (cfg.GalleryColor > 0 && cfg.GalleryColor < Core.Colors.Length && (source == "Local" || !Core.IsOffline(source))) color = cfg.GalleryColor;
        }
        foreach (var e in new[] { (FrameworkElement)MakeEmpty(), foot = (FrameworkElement)MakeFoot(), (FrameworkElement)MakeBar() })
        {
            double s = e == bar ? z * T.BarScale : z;      // la barre a sa propre taille (Apparence)
            e.LayoutTransform = new ScaleTransform(s, s);
            root.Children.Add(e);
        }
        if (choose == null)      // bouton « Widgets », en bas à droite
        {
            var wb = IconBtn("\uE80A", "Widgets", "Placer des widgets sur le bureau", () => { Close(); Widgets.Edit(); });
            widgets = Skin(new Border { Child = wb, Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 24), LayoutTransform = new ScaleTransform(z, z) });
            root.Children.Add(widgets);
        }
        Content = root;
        PlaceBar();

        PreviewMouseDown += (_, e) => { if (menu?.IsOpen == true) { CloseMenu(); e.Handled = true; } else if (peeked) { Back(); e.Handled = true; } };      // un clic hors de la liste la referme seulement ; galerie retirée : il la fait revenir tout de suite
        MouseLeftButtonDown += (_, e) => { if (!NearShown(e.GetPosition(this))) Close(); };
        MouseWheel += (_, e) => Go(Sel - Math.Sign(e.Delta));
        PreviewKeyDown += OnKey;
        // Alt relâché seul = « menu système » Windows, qui avale la frappe suivante : on l'ignore.
        PreviewKeyUp += (_, e) => { if (e.Key == Key.System || e.Key is Key.LeftAlt or Key.RightAlt) e.Handled = true; };
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); _ = Reload(); };
        hdTimer.Tick += (_, _) => { hdTimer.Stop(); if (cards.Count > 0) LoadHd(cards[Math.Clamp(Sel, 0, cards.Count - 1)]); };
        Closed += (_, _) => { if (menu != null) menu.IsOpen = false; };      // StaysOpen : la liste ne part pas seule avec la fenêtre
        Deactivated += (_, _) => { CloseMenu(); if (!closed) { status.Text = Inactive; Log.Write("Galerie désactivée"); } };
        Activated += (_, _) => { if (status.Text == Inactive) status.Text = ""; };
        // « Tape pour chercher » : une lettre tapée hors du champ l'y envoie directement.
        PreviewTextInput += (_, e) =>
        {
            if (Keyboard.FocusedElement is TextBox || e.Text.Length != 1 || char.IsControl(e.Text[0])) return;

            search.Focus(); search.Text += e.Text; search.CaretIndex = search.Text.Length; e.Handled = true;
        };
        // On force le premier plan : sinon la frappe dans la recherche peut partir vers l'application précédente.
        Loaded += async (_, _) => { Shown = true; Motion.Run(this, OpacityProperty, 0, 1, Motion.Standard); Sfx.Play(Sfx.Kind.Open, Motion.Land(Motion.Standard));      // ouverture : la fenêtre apparaît, puis les cartes arrivent en cascade quand elles sont prêtes (Reload)
            ForceForeground(new WindowInteropHelper(this).Handle); Activate(); Focus();
            Log.Write("Galerie ouverte (fenêtre active : " + IsActive + ")");
            await Reload(false); };
        bool fading = false;
        Closing += (_, e) =>      // fermeture : court fondu, puis vraie fermeture
        {
            if (!Motion.On || fading) return;
            e.Cancel = true; fading = true; IsHitTestVisible = false; Sfx.Play(Sfx.Kind.Close);
            Motion.Run(this, OpacityProperty, Opacity, 0, Motion.ExitOf(Motion.Standard), () => Dispatcher.BeginInvoke(Close), Motion.In);
        };
        Closed += (_, _) => { Shown = false; Core.WallpaperChanged -= Recolor; SavePlace(); closed = true; searchTimer.Stop(); hdTimer.Stop(); listCts?.Cancel(); CompositionTarget.Rendering -= Tick; cards.Clear(); cv.Children.Clear();
        };
    }

    /// <summary>Galerie ouverte : elle couvre l'écran, mais le bureau se voit au travers et doit continuer à vivre (widgets, fond vidéo).</summary>
    internal static bool Shown { get; private set; }

    // ---------- Couleurs : un pinceau partagé par rôle, pour suivre un nouveau fond d'écran sans rouvrir la galerie ----------
    readonly Dictionary<string, (SolidColorBrush Brush, Func<Theme, Color> Of)> brushes = new();
    readonly List<Border> skins = new();
    SolidColorBrush Br(Func<Theme, Color> of, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(of))] string role = "")
    {
        if (!brushes.TryGetValue(role, out var b)) brushes[role] = b = (new SolidColorBrush(of(T)), of);
        return b.Brush;
    }
    void ReadTheme()
    {
        T = Theme.From(Theme.GalleryLook(cfg));
        var pan = Color.FromRgb(T.Panel.R, T.Panel.G, T.Panel.B);       // texte illisible sur les panneaux (thème perso mal réglé) : blanc ou noir à la place
        if (Theme.Contrast(T.Text, pan) < 3) T.Text = Theme.Contrast(Colors.White, pan) >= Theme.Contrast(Colors.Black, pan) ? Colors.White : Colors.Black;
        tpl = (ControlTemplate)XamlReader.Parse(T.ButtonXaml());
    }
    /// <summary>Fond d'écran changé pendant que la galerie est ouverte : elle prend ses couleurs, en fondu.</summary>
    void Recolor() => Dispatcher.BeginInvoke(() =>
    {
        if (closed) return;
        CloseMenu();
        var old = tpl; ReadTheme();
        foreach (var (brush, of) in brushes.Values)
        {
            if (Motion.On) brush.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(of(T), TimeSpan.FromMilliseconds(Motion.Standard * Motion.Speed)));
            else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = of(T); }
        }
        if (cfg.Ambiance) foreach (var b in skins) if (b.Background != null) b.Background = MainWindow.Ambient(T);
        void Walk(DependencyObject o)
        {
            if (o is Button b && b.Template == old) b.Template = tpl;
            if (o is FrameworkElement { ToolTip: ToolTip { Content: string s } } f) f.ToolTip = Tip(s);
            foreach (var x in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) Walk(x);
        }
        Walk(root);
    });

    /// <summary>Retient la source, la couleur, la page et le fond sélectionné pour la prochaine ouverture.</summary>
    void SavePlace()
    {
        if (choose != null || loading) return;
        cfg.GallerySource = source; cfg.GalleryColor = color; cfg.GalleryPage = page;
        int i = Math.Clamp(Sel, 0, Math.Max(0, cards.Count - 1));
        cfg.GalleryIndex = i; cfg.GalleryAt = cards.Count > i && cards[i].It.Nav == 0 ? cards[i].It.Key : "";
        try { cfg.Save(); } catch (Exception ex) { Log.Ex("Galerie : position", ex); }
    }

    const string Inactive = "Fenêtre inactive : clique pour taper";
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    Button Btn(string t, Action a)
    {
        var b = new Button { Content = L.T(t), Template = tpl, Foreground = Br(t => t.Text), Margin = new Thickness(2, 0, 2, 0), Cursor = Cursors.Hand, Height = 34 };
        b.Click += (_, _) => a();
        return b;
    }

    /// <summary>Bulle d'aide aux couleurs de la galerie (sinon WPF prend le style de Windows), même fond que les listes déroulantes.</summary>
    ToolTip Tip(string text)
    {
        static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        var bg = Theme.Over(T.Field, Color.FromRgb(T.Panel.R, T.Panel.G, T.Panel.B));
        return new ToolTip
        {
            Content = text, Foreground = Br(t => t.Text), FontSize = 12, HasDropShadow = false,
            Template = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToolTip'>" +
                $"<Border Background='{Hex(bg)}' BorderBrush='{Hex(T.Border)}' BorderThickness='1' CornerRadius='{(int)Math.Max(4, T.ButtonRadius - 4)}' Padding='10,6'><ContentPresenter/></Border></ControlTemplate>")
        };
    }

    // Bouton de la barre : icône + libellé (le libellé change avec SetLabel), bulle d'aide au survol
    Button IconBtn(string glyph, string label, string tip, Action a)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = L.T(label), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(label == "" ? 0 : 8, 0, 0, 0) });
        var b = Btn("", a);
        b.Content = sp; b.ToolTip = Tip(L.T(tip));
        System.Windows.Automation.AutomationProperties.SetName(b, L.T(tip));      // lecteurs d'écran (le bouton ⚙ n'a pas de texte)
        return b;
    }

    static void SetLabel(Button b, string t) => ((TextBlock)((StackPanel)b.Content).Children[1]).Text = L.T(t);

    Border Sep() => new() { Tag = "sep", Width = 1, Margin = new Thickness(6, 7, 6, 7), Background = Br(t => t.Border) };

    TextBlock Glyph(string g, Action a)
    {
        var t = new TextBlock { Text = g, FontFamily = IconFont, FontSize = 14, Foreground = Br(t => t.Text), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0), Cursor = Cursors.Hand, Opacity = .8 };
        t.MouseLeftButtonUp += (_, _) => { Sfx.Play(Sfx.Kind.Clic); a(); };
        return t;
    }

    /// <summary>Panneau de la galerie (barre, pied, panneau vide) : fond du thème, filet de 1 px, aucun effet.</summary>
    Border Skin(Border b)
    {
        skins.Add(b);
        b.Background = cfg.Ambiance ? MainWindow.Ambient(T) : Br(t => t.Panel); b.CornerRadius = new CornerRadius(T.Radius);
        b.BorderBrush = Br(t => t.Border); b.BorderThickness = new Thickness(1);
        return b;
    }
    // Barre : [Source] | [ 🔍 recherche ✕ ] [Couleur] [Tri] | [Disposition] [Favoris] | [⚙]  état + barre de chargement
    UIElement MakeBar()
    {
        sourceBtn = IconBtn("", source, "Source des fonds d'écran (clic pour changer)", ShowSources);
        AddChevron(sourceBtn, Core.ActiveSources(cfg));
        styleBtn = IconBtn("", Styles[cfg.Style].Name, "Disposition des cartes (Tab)", CycleStyle);
        storeBtn = IconBtn("", "Boutique", "Ouvrir la boutique Wallpaper Engine", OpenStore);
        storeBtn.Visibility = Visibility.Collapsed;      // visible seulement avec la source Wallpaper Engine
        colorBtn = IconBtn("", Core.Colors[0].Name, "Filtrer par couleur dominante", ShowColors);
        AddChevron(colorBtn, Core.Colors.Select(x => x.Name));
        colorBtn.Visibility = source == "Local" || !Core.IsOffline(source) ? Visibility.Visible : Visibility.Collapsed;
        SetLabel(colorBtn, Core.Colors[color].Name);
        SetLabel(sourceBtn, source);
        storeBtn.Visibility = source == Core.WE ? Visibility.Visible : Visibility.Collapsed;
        shuffleBtn = IconBtn("\uE8B1", "", "Mélanger à nouveau", Reshuffle);      // visible seulement en ordre aléatoire
        sortBtn = IconBtn("\uE8CB", Sorts["Local"][0], "Trier par", ShowSort);
        AddChevron(sortBtn, Sorts.Values.SelectMany(x => x));
        AddChevron(styleBtn, StyleNames, false);      // largeur du plus long nom : changer de disposition ne change pas la barre
        UpdateSort();
        screenBtn = IconBtn("", "Tous les écrans", "Écran sur lequel appliquer l'image", CycleScreen);
        screenBtn.Visibility = monitors.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) { searchTimer.Stop(); _ = Reload(); FocusManager.SetFocusedElement(this, null); Keyboard.ClearFocus(); Focus(); } };   // sans SetFocusedElement, Focus() rendait le clavier au champ   // Entrée : cherche puis rend les flèches à la galerie
        UpdateHint();

        var clear = Glyph("\uE711", ClearSearch);
        clear.Visibility = Visibility.Collapsed;
        search.TextChanged += (_, _) =>
        {
            bool has = search.Text != "";
            hint.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            clear.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            ScheduleSearch();                                   // la recherche se lance toute seule après la frappe
        };
        var icon = Glyph("\uE721", () => _ = Reload());
        var field = new Grid();
        field.Children.Add(hint); field.Children.Add(search);
        var inner = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(clear, Dock.Right);
        inner.Children.Add(icon); inner.Children.Add(clear); inner.Children.Add(field);
        Brush rest = Brushes.Transparent;
        var pill = new Border { Width = 340, Height = 34, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(T.ButtonRadius), Background = Br(t => t.Field),
            BorderThickness = new Thickness(1), BorderBrush = rest, Child = inner, Cursor = Cursors.IBeam };

        pill.MouseLeftButtonDown += (_, _) => { if (!IsActive) Activate(); search.Focus(); Keyboard.Focus(search); };
        search.GotKeyboardFocus += (_, _) => pill.BorderBrush = Br(t => t.Accent);   // le champ est actif
        search.LostKeyboardFocus += (_, _) => pill.BorderBrush = rest;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (choose != null)      // ce que fait Entrée dans ce mode : écrit en tête de barre
        {
            var lockLbl = new TextBlock { Text = L.T("Écran de verrouillage"), Foreground = Br(t => t.Accent), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
            row.Children.Add(new TextBlock { Text = "\uE72E", FontFamily = IconFont, FontSize = 15, Foreground = lockLbl.Foreground, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
            row.Children.Add(lockLbl); row.Children.Add(Sep());
        }
        row.Children.Add(sourceBtn); row.Children.Add(Sep());
        row.Children.Add(pill); row.Children.Add(colorBtn); row.Children.Add(sortBtn); row.Children.Add(shuffleBtn); row.Children.Add(Sep());
        row.Children.Add(styleBtn); row.Children.Add(IconBtn("\uE734", "Favoris", "Choisir les favoris", OpenFavs)); row.Children.Add(IconBtn("\uE8F1", "Albums", "Gérer les albums", OpenAlbumManager)); row.Children.Add(screenBtn); row.Children.Add(storeBtn); row.Children.Add(Sep());
        row.Children.Add(IconBtn("", "", "Paramètres", openSettings));
                status.FontSize = 12; status.Opacity = .75; status.Margin = new Thickness(10, 0, 12, 0); status.VerticalAlignment = VerticalAlignment.Center;
        // la barre prend la taille de son contenu : sans texte, le compteur disparaît (pas de vide à droite)
        // Compteur : une pastille comme les autres boutons (fond au survol, petite flèche) ; un clic l'ouvre en champ « aller à »
        status.Margin = new Thickness(0); status.Opacity = 1;
        var cRow = new StackPanel { Orientation = Orientation.Horizontal }; cRow.Children.Add(status); cRow.Children.Add(counterChev);
        counter = Btn("", OpenJump); counter.Content = cRow; counter.Margin = new Thickness(2, 0, 4, 0);
        System.Windows.Automation.AutomationProperties.SetName(counter, L.T("Aller à un numéro"));
        var fieldBg = Br(t => t.Field);
        void ShowCounter() { counter.Visibility = string.IsNullOrEmpty(status.Text) || jumpBox.IsVisible ? Visibility.Collapsed : Visibility.Visible; bool c = Counting; counterChev.Visibility = c ? Visibility.Visible : Visibility.Collapsed; counter.IsHitTestVisible = c; counter.ToolTip = c ? Tip(L.T("Aller à un numéro, ou « p 3 » pour une page")) : null; }
        var jRow = new StackPanel { Orientation = Orientation.Horizontal };
        jRow.Children.Add(new TextBlock { Text = "\uE8AD", FontFamily = IconFont, FontSize = 13, Foreground = Br(t => t.Accent), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        jRow.Children.Add(jump); jRow.Children.Add(jumpTotal);
        jumpBox = new Border { Child = jRow, Height = 34, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(2, 0, 4, 0), CornerRadius = new CornerRadius(T.ButtonRadius), Background = fieldBg,
            BorderBrush = Br(t => t.Accent), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed, Cursor = Cursors.IBeam };
        jumpBox.MouseLeftButtonDown += (_, e) => { jump.Focus(); e.Handled = true; };
        L.Watch(status, ShowCounter);
        ShowCounter();
        // Clic : le champ s'ouvre avec le numéro actuel déjà sélectionné ; on tape un numéro (« 123 ») ou une page (« p 3 »), Entrée pour y aller, Échap pour annuler
        void OpenJump()
        {
            if (cards.Count == 0 || loading || !Counting) return;
            var parts = status.Text.Split(" / ");
            jump.Text = parts[0].Trim(); jumpTotal.Text = parts.Length > 1 ? " / " + parts[1].Trim() : "";
            jumpBox.Visibility = Visibility.Visible; counter.Visibility = Visibility.Collapsed;
            if (!IsActive) Activate();
            jump.Focus(); Keyboard.Focus(jump); jump.SelectAll();
        }
        jump.KeyDown += (_, e) => { if (e.Key == Key.Enter) { var s = jump.Text; EndJump(); JumpTo(s); e.Handled = true; } };
        jump.LostKeyboardFocus += (_, _) => EndJump();
        row.Children.Add(counter); row.Children.Add(jumpBox);
        if (cfg.Interface == 1) row.HorizontalAlignment = HorizontalAlignment.Center;
        if (cfg.Interface == 2)      // îlots : un panneau par groupe de boutons, au lieu d'une seule barre
        {
            var all = row.Children.Cast<UIElement>().ToList(); row.Children.Clear();
            StackPanel? part = null;
            foreach (var e in all)
            {
                if (e is Border { Tag: "sep" }) { part = null; continue; }
                if (part == null) row.Children.Add(Skin(new Border { Child = part = new StackPanel { Orientation = Orientation.Horizontal }, Padding = new Thickness(5), Margin = new Thickness(5, 0, 5, 0) }));
                part!.Children.Add(e);
            }
        }
        var col = new StackPanel();
        col.Children.Add(row); col.Children.Add(loadingBar);

        bar = Skin(new Border
        {
            Padding = new Thickness(6), Child = col,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 24, 0, 0)
        });
        if (cfg.Interface == 1) { bar.CornerRadius = default; bar.BorderThickness = new Thickness(0, 0, 0, 1); }
        if (cfg.Interface == 2) { bar.Background = null; bar.BorderThickness = default; }
        bar.Loaded += (_, _) => Dispatcher.BeginInvoke(PlaceBar, System.Windows.Threading.DispatcherPriority.Loaded);
        return bar;
    }

    // La barre ne bouge jamais : hauteur = au-dessus de la plus haute des dispositions ; bord gauche fixé au premier affichage
    // (un bouton qui apparaît ou un texte plus long l'allonge vers la droite, sans la décaler)
    double barLeft = -1;
    void PlaceBar()
    {
        if (cfg.Interface == 1) { bar.HorizontalAlignment = HorizontalAlignment.Stretch; bar.Margin = default; return; }      // onglets : collée en haut, d'un bord à l'autre
        double k = Width / 1920.0, top = Styles.Min(s => Height / 2 + 30 - Math.Max(s.H0 * 1.25, s.SH) * k / 2 - s.Rise * k);
        bar.VerticalAlignment = VerticalAlignment.Bottom;
        if (barLeft < 0 && bar.IsLoaded) { barLeft = Math.Max(0, (ActualWidth - bar.TransformToAncestor(this).TransformBounds(new Rect(bar.RenderSize)).Width) / 2); bar.HorizontalAlignment = HorizontalAlignment.Left; }
        if (cfg.Interface == 3)      // dock : la barre en bas, le nom du fond juste au-dessus
        {
            bar.Margin = new Thickness(Math.Max(0, barLeft), 0, 0, 24);
            if (bar.IsLoaded) foot.Margin = new Thickness(0, 0, 0, 36 + bar.ActualHeight * bar.LayoutTransform.Value.M22);
            return;
        }
        bar.Margin = new Thickness(Math.Max(0, barLeft), 0, 0, Math.Min(Height - top + 28 * k, Height - 90 * k));
    }

    void ScheduleSearch()
    {
        searchTimer.Interval = TimeSpan.FromMilliseconds(Core.IsOffline(source) ? 250 : 600);   // plus long en ligne : ménage les quotas des API
        searchTimer.Stop(); searchTimer.Start();
    }

    void UpdateHint() => hint.Text = (Core.IsOffline(source) ? "Filtrer les fonds…" : "Rechercher sur " + source + "…");
    void OpenStore() { try { Core.OpenStore(); Close(); } catch (Exception ex) { status.Text = "Erreur : " + ex.Message; } }   // la galerie se ferme pour laisser voir Steam
    void ClearSearch() { search.Clear(); searchTimer.Stop(); _ = Reload(); }

    // Panneau « vide / erreur » : titre, détail, et un bouton d'action optionnel
    UIElement MakeEmpty()
    {
        emptyBtn = Btn("", () => emptyAct?.Invoke());
        emptyBtn.Margin = new Thickness(0, 18, 0, 0);
        emptyBtn.HorizontalAlignment = HorizontalAlignment.Center;
        var sp = new StackPanel { MaxWidth = 520 };
        sp.Children.Add(emptyTitle); sp.Children.Add(emptySub); sp.Children.Add(emptyBtn);
        empty = Skin(new Border
        {
            Padding = new Thickness(32), Child = sp, Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
        return empty;
    }

    void ShowEmpty(string? title, string? sub, string? btn, Action? act)
    {
        if (title == null) { empty.Visibility = Visibility.Collapsed; return; }
        emptyTitle.Text = title; emptySub.Text = sub ?? "";
        emptyAct = act; emptyBtn.Content = btn == null ? null : L.T(btn);
        emptyBtn.Visibility = btn != null ? Visibility.Visible : Visibility.Collapsed;
        empty.Visibility = Visibility.Visible;
    }

    // ---------- Raccourcis de la galerie : modifiables dans Paramètres > Raccourcis (Échap ferme toujours) ----------
    internal record GalleryKey(string Id, string Name, string Default);
    internal static readonly GalleryKey[] GalleryKeys =
    {
        new("prev", "Fond précédent", "Left"), new("next", "Fond suivant", "Right"),
        new("apply", "Appliquer le fond", "Enter"), new("fav", "Ajouter aux favoris / retirer", "Ctrl+D"),
        new("random", "Fond au hasard", "Ctrl+R"), new("reveal", "Montrer dans l'Explorateur", "Ctrl+E"),
        new("delete", "Mettre à la corbeille", "Delete"), new("layout", "Changer de disposition", "Tab"),
        new("search", "Aller à la recherche", "Ctrl+F"), new("hide", "Exclure de la rotation / remettre", "Ctrl+H"), new("prevpage", "Page précédente", "PageUp"), new("nextpage", "Page suivante", "PageDown"),
        new("album", "Ranger dans un album", "Ctrl+K"), new("fit", "Ajustement de cette image", "Ctrl+J"),
    };
    internal static string KeyOf(Config c, string id) => c.GalleryKeys.TryGetValue(id, out var k) ? k : GalleryKeys.First(g => g.Id == id).Default;

    /// <summary>Combinaison au format « Ctrl+Alt+Shift+Touche », comme les raccourcis globaux.</summary>
    internal static string Combo(Key k, ModifierKeys m)
    {
        var p = new List<string>();
        if (m.HasFlag(ModifierKeys.Control)) p.Add("Ctrl");
        if (m.HasFlag(ModifierKeys.Alt)) p.Add("Alt");
        if (m.HasFlag(ModifierKeys.Shift)) p.Add("Shift");
        if (m.HasFlag(ModifierKeys.Windows)) p.Add("Win");
        p.Add(k.ToString());
        return string.Join("+", p);
    }

    // Comparaison par valeur de touche : « Enter » et « Return », « PageUp » et « Prior » sont la même touche
    static bool Match(string combo, Key k, ModifierKeys m)
    {
        var p = combo.Split('+');
        if (!Enum.TryParse<Key>(p[^1], true, out var key) || key != k) return false;
        var mods = ModifierKeys.None;
        foreach (var x in p[..^1]) mods |= x switch { "Ctrl" => ModifierKeys.Control, "Alt" => ModifierKeys.Alt, "Shift" => ModifierKeys.Shift, "Win" => ModifierKeys.Windows, _ => ModifierKeys.None };
        return mods == m;
    }

    /// <summary>Nom lisible d'une combinaison (« Return » → « Entrée »…).</summary>
    internal static string Pretty(string combo) => string.Join("+", combo.Split('+').Select(x => x switch
    {
        "Return" or "Enter" => "Entrée", "Delete" => "Suppr", "Escape" => "Échap", "Left" => "←", "Right" => "→", "Up" => "↑", "Down" => "↓",
        "PageUp" or "Prior" => "Page préc.", "PageDown" or "Next" => "Page suiv.", "Back" => "Retour arrière", "Space" => "Espace", "Shift" => "Maj",
        _ => x.StartsWith("D") && x.Length == 2 && char.IsDigit(x[1]) ? x[1..] : x
    }).Select(L.T));

    void OnKey(object s, KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        var m = Keyboard.Modifiers;
        if (peeked) Back();      // galerie retirée : elle revient tout de suite, et la touche sert quand même
        if (k == Key.Escape && menu?.IsOpen == true) { CloseMenu(); e.Handled = true; return; }
        if (k == Key.Escape && jumpBox.IsVisible) { EndJump(); e.Handled = true; return; }
        if (k == Key.Escape)
        {
            if (confirmAct != null || empty.Visibility == Visibility.Visible && cards.Count > 0) { confirmAct = null; ShowEmpty(null, null, null, null); }   // ferme d'abord la question
            else Close();
            e.Handled = true; return;
        }
        var act = GalleryKeys.FirstOrDefault(g => Match(KeyOf(cfg, g.Id), k, m))?.Id;
        if (act == null) return;
        // Dans la recherche, une touche sans Ctrl ni Alt sert à écrire (sauf Tab)
        if (Keyboard.FocusedElement is TextBox && (m & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && k != Key.Tab) return;
        switch (act)
        {
            case "prev": Go(Sel - 1); break;
            case "next": Go(Sel + 1); break;
            case "apply": if (cards.Count > 0) Pick(cards[Sel]); break;
            case "fav": ToggleFavorite(); break;
            case "random": RandomPick(); break;
            case "reveal": RevealSelected(); break;
            case "delete": AskDelete(); break;
            case "layout": CycleStyle(); break;
            case "search": search.Focus(); break;
            case "hide": ToggleHidden(); break;
            case "prevpage": ChangePage(-1); break;
            case "nextpage": ChangePage(1); break;
            case "album": OpenAlbums(); break;
            case "fit": CycleFit(); break;
        }
        e.Handled = true;
    }

    // Pied de page : nom du fond sélectionné, puis sa taille en chiffres
    readonly TextBlock meta = new() { FontSize = 12, Opacity = .7, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
    UIElement MakeFoot()
    {
        var sp = new StackPanel();
        caption.FontSize = 15; caption.FontWeight = FontWeights.Normal;
        meta.FontFamily = Theme.Mono; meta.Foreground = Br(t => t.Text);
        sp.Children.Add(caption); sp.Children.Add(meta);
        return Skin(new Border
        {
            Padding = new Thickness(20, 10, 20, 10), Child = sp, Visibility = T.ShowFooter ? Visibility.Visible : Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24), IsHitTestVisible = false
        });
    }
    void UpdateCaption()
    {
        if (cards.Count == 0) { caption.Text = meta.Text = ""; return; }
        var it = cards[Math.Clamp(Sel, 0, cards.Count - 1)].It;
        string name = it.Nav < 0 ? "Page précédente" : it.Nav > 0 ? "Page suivante"
            : it.Project != null ? TypeLabel(it.Type) + (it.Video == null ? " (WE)" : "") + " · " + it.Title
            : it.Title ?? (it.Local != null ? System.IO.Path.GetFileNameWithoutExtension(it.Local) : it.Id);
        bool hidden = it.Local != null && cfg.Hidden.Contains(it.Local, StringComparer.OrdinalIgnoreCase);
        caption.Text = (it.Nav == 0 && Library.IsFavorite(it.Key) ? "★ " : "") + (hidden ? "⊘ " : "") + name;
        meta.Text = (it.W > 0 ? it.W + " × " + it.H : "") + (it.Size > 0 ? (it.W > 0 ? " · " : "") + (it.Size / 1048576.0).ToString("0.0") + (L.En ? " MB" : " Mo") : "");
        meta.Visibility = meta.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        status.Text = (Sel + 1) + " / " + cards.Count + (Core.IsOffline(source) ? "" : " · page " + page);      // position, à la place du nombre d'images
    }

    // Ctrl+R : choisit et applique un fond au hasard dans la liste affichée
    void RandomPick()
    {
        var real = cards.Where(c => c.It.Nav == 0).ToList();
        if (real.Count == 0) return;
        var pick = real[Random.Shared.Next(real.Count)];
        Go(cards.IndexOf(pick));
        Apply(pick.It);
    }

    // Bouton « Favoris » : grille pour cocher les favoris de chaque source ; la galerie se met à jour ensuite
    void OpenFavs()
    {
        var w = new FavWindow(cfg) { Owner = this };
        w.ShowDialog();
        Activate();
        if (!w.Changed) return;
        if (source == Core.Fav) _ = Reload(false); else { capSel = -1; Layout(); }
    }

    void CycleStyle()
    {
        cfg.Style = (cfg.Style + 1) % Styles.Length;
        SetLabel(styleBtn, Styles[cfg.Style].Name);
        PlaceBar();
        try { cfg.Save(); } catch { }
        Layout();
    }

    void ShowSources() => ShowMenu(sourceBtn, Core.ActiveSources(cfg).Where(s => s != source).Select(s => (s, (string?)null, (Action)(() => SetSource(s)))));

    void ShowColors() => ShowMenu(colorBtn, Enumerable.Range(0, Core.Colors.Length).Where(i => i != color)
        .Select(i => (Core.Colors[i].Name, i == 0 ? null : "#" + Core.Colors[i].Wh, (Action)(() => SetColor(i)))));

    // ▾ : ouvre la liste. Le texte du bouton prend la largeur du plus long choix : la liste, de la même largeur, n'en coupe aucun
    static void AddChevron(Button b, IEnumerable<string> choices, bool chevron = true)
    {
        var lbl = (TextBlock)((StackPanel)b.Content).Children[1];
        lbl.Loaded += (_, _) => lbl.MinWidth = choices.Max(s => new FormattedText(L.T(s), System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(lbl.FontFamily, lbl.FontStyle, lbl.FontWeight, lbl.FontStretch), lbl.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(lbl).PixelsPerDip).WidthIncludingTrailingWhitespace);
        var still = new ScaleTransform(1, 1); still.Freeze(); b.RenderTransform = still;      // bouton à liste : ne s'enfonce pas à l'appui (Motion.HookPress l'ignore), sa liste reste collée au pixel près
        if (chevron) ((StackPanel)b.Content).Children.Add(new TextBlock { Text = "", FontFamily = IconFont, FontSize = 10, Opacity = .6, Margin = new Thickness(8, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center });
    }

    // Liste déroulante sous un bouton de la barre (sources, couleurs, tri)
    System.Windows.Controls.Primitives.Popup? menu;
    long menuClosedAt;
    void ShowMenu(Button btn, IEnumerable<(string Label, string? Swatch, Action Pick)> items)
    {
        if (Environment.TickCount64 - menuClosedAt < 300) return;      // le clic qui vient de fermer la liste ne la rouvre pas
        static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        var bg = Theme.Over(T.Field, Color.FromRgb(T.Panel.R, T.Panel.G, T.Panel.B));      // même couleur que le bouton, mais opaque : la liste passe par-dessus
        var rowTpl = (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
            $"<Border x:Name='b' Background='Transparent' CornerRadius='{(int)Math.Max(0, T.ButtonRadius - 4)}' Padding='10,0,2,0'><ContentPresenter VerticalAlignment='Center'/></Border>" +
            $"<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{Hex(T.FieldHover)}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
        var lbl = (TextBlock)((StackPanel)btn.Content).Children[1];      // même texte que le bouton
        var list = new StackPanel { Margin = new Thickness(0, 2, 0, 4) };
        foreach (var (label, swatch, pick) in items)
        {
            var row = new DockPanel();      // le texte prend la place restante : trop long, il finit par « … »
            if (swatch != null)      // pastille à la place de l'icône du bouton
                row.Children.Add(new System.Windows.Shapes.Ellipse { Width = 11, Height = 11, Margin = new Thickness(2, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    Fill = (Brush)new BrushConverter().ConvertFromString(swatch)!, Stroke = Br(t => t.Border), StrokeThickness = 1 });
            row.Children.Add(new TextBlock { Text = L.T(label), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(swatch == null ? 23 : 0, 0, 0, 0), FontSize = lbl.FontSize, FontFamily = lbl.FontFamily });      // 23 : aligné sur le texte du bouton (icône + espace)
            var b = new Button { Template = rowTpl, Height = 30, Margin = new Thickness(4, 0, 2, 2), Cursor = Cursors.Hand, Foreground = Br(t => t.Text), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = row };
            System.Windows.Automation.AutomationProperties.SetName(b, L.T(label));      // lecteurs d'écran : le contenu n'est pas un simple texte
            b.Click += (_, _) => { CloseMenu(); pick(); };
            list.Children.Add(b);
        }
        list.SetValue(TextElement.ForegroundProperty, Br(t => t.Text));      // une Popup n'hérite pas du texte de la galerie

        // Le bouton reste tel quel ; la liste sort de son bord bas, exactement de sa largeur, coins du haut carrés : un seul bloc
        // Bouton et liste sur la même grille de pixels : le bord du bouton est calé au pixel le plus proche (SnapsToDevicePixels),
        // la liste est placée et dimensionnée d'après ces mêmes pixels. Sinon un bord à virgule laisse une colonne à demi teintée (cran d'½ px).
        var face = (Border)btn.Template.FindName("b", btn);
        face.SnapsToDevicePixels = true;
        double dpi = VisualTreeHelper.GetDpi(btn).DpiScaleX, k = bar.LayoutTransform.Value.M11;
        Point tl = btn.PointToScreen(new Point(0, 0)), br = btn.PointToScreen(new Point(btn.ActualWidth, btn.ActualHeight));
        double left = Math.Round(tl.X), right = Math.Round(br.X), bottom = Math.Round(br.Y);
        double r = T.ButtonRadius;
        var fill = new SolidColorBrush(bg);
        // Le fond est hors de l'agrandissement de la barre (sinon sa largeur retombe à virgule) : pile la largeur du bouton en pixels
        var box = new Border { Background = fill, Width = (right - left) / dpi, CornerRadius = new CornerRadius(0, 0, r * k, r * k), SnapsToDevicePixels = true,
            Child = new ContentControl { Content = list, LayoutTransform = bar.LayoutTransform } };      // pas de liseré : la liste prolonge le bouton, d'une seule couleur      // une Popup n'hérite pas de l'agrandissement de la barre
        bool up = cfg.Interface == 3;      // dock : la barre est en bas, la liste s'ouvre vers le haut
        if (up) { box.CornerRadius = new CornerRadius(r * k, r * k, 0, 0); box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); }
        var chev = (TextBlock)((StackPanel)btn.Content).Children[2];
        face.CornerRadius = up ? new CornerRadius(0, 0, r, r) : new CornerRadius(r, r, 0, 0); chev.Text = "\uE70E";
        face.Background = fill;      // liste ouverte : le bouton prend exactement la couleur de la liste (plus de survol ni d'appui plus clair : un seul bloc, sans « ombre »)
        menu = new System.Windows.Controls.Primitives.Popup
        {
            Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint, HorizontalOffset = left / dpi, VerticalOffset = up ? Math.Round(tl.Y) / dpi - box.DesiredSize.Height : bottom / dpi,
            StaysOpen = true, AllowsTransparency = true, Child = box      // StaysOpen : fermeture gérée ici (CloseMenu), pour pouvoir l'animer
        };
        if (btn.ToolTip is ToolTip tip) tip.IsOpen = false;
        ToolTipService.SetIsEnabled(btn, false);      // la bulle d'aide ne vient pas se poser sur la liste ouverte
        menu.Closed += (_, _) => { face.CornerRadius = new CornerRadius(r); face.ClearValue(Border.BackgroundProperty); chev.Text = "\uE70D"; menuClosedAt = Environment.TickCount64; ToolTipService.SetIsEnabled(btn, true); };
        menu.IsOpen = true;
        var st = new ScaleTransform(1, 1); box.RenderTransformOrigin = new Point(.5, up ? 1 : 0); box.RenderTransform = st;      // ouverture : la liste se déplie depuis le bouton, vite puis lentement
        Motion.Run(st, ScaleTransform.ScaleYProperty, .82, 1, Motion.Slow);
        Motion.Run(box, OpacityProperty, 0, 1, Motion.Standard);
    }
    /// <summary>Fermeture : la liste se replie vers le bouton (lent puis vite), puis la Popup disparaît.</summary>
    void CloseMenu()
    {
        if (menu is not { IsOpen: true } m || m.Tag != null) return;
        m.Tag = this; menuClosedAt = Environment.TickCount64;      // Tag : fermeture déjà en cours
        var box = (Border)m.Child;
        Motion.Run((ScaleTransform)box.RenderTransform, ScaleTransform.ScaleYProperty, 1, .82, Motion.ExitOf(Motion.Slow), null, Motion.In);
        Motion.Run(box, OpacityProperty, 1, 0, Motion.ExitOf(Motion.Slow), () => m.IsOpen = false, Motion.In);
    }
    void CycleSource()
    {
        var l = Core.ActiveSources(cfg);
        Sfx.Play(Sfx.Kind.Clic); SetSource(l[(l.IndexOf(source) + 1) % l.Count]);      // au clavier : pas de bouton cliqué, donc pas de son automatique
    }

    void SetSource(string s)
    {
        if (s == source) return;
        var l = Core.ActiveSources(cfg);
        srcEnter = l.IndexOf(s) >= l.IndexOf(source) ? 1 : -1;
        source = s;
        SetLabel(sourceBtn, source);
        storeBtn.Visibility = source == Core.WE ? Visibility.Visible : Visibility.Collapsed;
        colorBtn.Visibility = source == "Local" || !Core.IsOffline(source) ? Visibility.Visible : Visibility.Collapsed;      // dossier local : couleurs calculées ici
        UpdateSort();
        UpdateHint();
        _ = Reload();
    }

    // Tri : seulement pour les sources qui en proposent un (Favoris, Récents et Pexels ont leur propre ordre). Choix retenu par source.
    internal static readonly Dictionary<string, string[]> Sorts = new()
    {
        ["Local"] = new[] { "Nom", "Plus récents", "Plus anciens", "Aléatoire" },
        ["Wallhaven"] = new[] { "Populaires", "Plus récents", "Plus vus", "Plus aimés", "Tendances" },      // ordre = valeurs lues par Core.Online
        [Core.Fav] = new[] { "Aléatoire", "Plus récents", "Plus anciens" },                                    // date = ajout aux favoris
    };
    internal static int SortOf(Config cfg, string s) => Sorts.TryGetValue(s, out var o) && cfg.Sort.TryGetValue(s, out var i) && i > 0 && i < o.Length ? i : 0;
    int SortOf(string s) => SortOf(cfg, s);
    // date = dernière modification du fichier (≈ date d'ajout) ; à date égale (images ajoutées par lots), ordre aléatoire
    internal static List<Item> SortLocal(List<Item> items, int so, int seed = 0)
    {
        if (so == 0 || items.Count < 2) return items;
        var r = seed == 0 ? Random.Shared : new Random(seed);      // graine retenue : le même mélange à la réouverture
        var all = items.OrderBy(i => i.Local, StringComparer.OrdinalIgnoreCase).OrderBy(_ => r.Next()).ToList();
        return so == 3 ? all : so == 1 ? all.OrderByDescending(i => System.IO.File.GetLastWriteTimeUtc(i.Local!)).ToList() : all.OrderBy(i => System.IO.File.GetLastWriteTimeUtc(i.Local!)).ToList();
    }
    void UpdateSort()
    {
        sortBtn.Visibility = Sorts.ContainsKey(source) ? Visibility.Visible : Visibility.Collapsed;
        if (Sorts.TryGetValue(source, out var o)) SetLabel(sortBtn, o[SortOf(source)]);
        bool random = Sorts.TryGetValue(source, out var s) && s[SortOf(source)] == "Aléatoire";
        if (shuffleBtn != null) shuffleBtn.Visibility = random ? Visibility.Visible : Visibility.Collapsed;
    }
    void Reshuffle()
    {
        cfg.ShuffleSeed = Random.Shared.Next(1, int.MaxValue);
        try { cfg.Save(); } catch (Exception ex) { Log.Ex("Mélange", ex); }
        _ = Reload();
    }
    void ShowSort() => ShowMenu(sortBtn, Sorts[source].Select((n, i) => (n, i)).Where(x => x.i != SortOf(source))
        .Select(x => (x.n, (string?)null, (Action)(() => SetSort(x.i)))));
    void SetSort(int i)
    {
        cfg.Sort[source] = i;
        try { cfg.Save(); } catch (Exception ex) { Log.Ex("Tri", ex); }
        UpdateSort();
        _ = Reload();
    }

    void SetColor(int c)
    {
        if (c == color) return;
        color = c;
        SetLabel(colorBtn, Core.Colors[color].Name);
        _ = Reload();
    }

    // Écran ciblé par « Entrée » (images seulement : Wallpaper Engine et les vidéos gèrent l'écran eux-mêmes)
    void CycleScreen()
    {
        screen = screen + 1 >= monitors.Count ? -1 : screen + 1;
        SetLabel(screenBtn, screen < 0 ? "Tous les écrans" : "Écran " + (screen + 1));
    }

    Card? Current() => cards.Count == 0 ? null : cards[Math.Clamp(Sel, 0, cards.Count - 1)] is { It.Nav: 0 } c ? c : null;

    // Ctrl+D : favori. Une image en ligne est d'abord téléchargée puis copiée dans <dossier>\Favoris, pour la garder même si le cache est vidé.
    async void ToggleFavorite()
    {
        var c = Current();
        if (c == null) return;
        try
        {
            if (!Library.IsFavorite(c.It.Key) && c.It.Project == null && c.It.Local == null) status.Text = "Téléchargement…";
            bool on = await Library.ToggleFavorite(c.It, cfg);
            status.Text = on ? "Ajouté aux favoris" : "Retiré des favoris";
            capSel = -1; Layout();
            if (!on && source == Core.Fav) _ = Reload(false);
        }
        catch (Exception ex) { Log.Ex("Favori", ex); status.Text = "Erreur : " + ex.Message; }
    }

    // Ctrl+H : exclut l'image de la rotation (ou l'y remet), sans la supprimer
    void ToggleHidden()
    {
        var f = Current()?.It.Local;
        if (f == null) { status.Text = "Seules les images locales passent dans la rotation."; return; }
        bool was = cfg.Hidden.RemoveAll(h => string.Equals(h, f, StringComparison.OrdinalIgnoreCase)) > 0;
        if (!was) cfg.Hidden.Add(f);
        try { cfg.Save(); } catch (Exception ex) { Log.Ex("Exclusion", ex); }
        status.Text = was ? "Remis dans la rotation" : "Exclu de la rotation";
        capSel = -1; Layout();
    }

    // Ctrl+K : range l'image locale dans un ou plusieurs albums (petite fenêtre : cases à cocher + nouvel album)
    void OpenAlbums()
    {
        var f = Current()?.It.Local;
        if (f == null) { status.Text = "Seules les images sur le disque vont dans un album (Ctrl+D les garde d'abord en favori)."; return; }
        new AlbumWindow(cfg, f) { Owner = this }.ShowDialog();
        Activate();
        if (source.StartsWith(Core.AlbumPrefix)) _ = Reload(false);      // image retirée de l'album affiché
    }

    // Bouton « Albums » de la barre : le gestionnaire, ouvert sur l'album affiché s'il y en a un
    void OpenAlbumManager()
    {
        var shown = source.StartsWith(Core.AlbumPrefix) ? source[Core.AlbumPrefix.Length..] : null;
        new AlbumManager(cfg, shown) { Owner = this }.ShowDialog();
        Activate();
        if (shown == null) return;
        if (!Core.ActiveSources(cfg).Contains(source)) SetSource("Local");      // album supprimé, renommé ou vidé
        else _ = Reload(false);
    }

    // Ctrl+J : ajustement propre à cette image (par défaut, puis chaque ajustement) ; le fond actuel suit tout de suite
    void CycleFit()
    {
        var f = Current()?.It.Local;
        if (f == null) { status.Text = "Seules les images sur le disque ont leur propre ajustement."; return; }
        int n = Walls.Fits.Length, next = cfg.FitFor.TryGetValue(f, out var cur) ? cur + 1 : 0;
        if (next == cfg.Fit) next++;      // même valeur que le réglage général : rien à retenir
        if (next >= n) cfg.FitFor.Remove(f); else cfg.FitFor[f] = next;
        try { cfg.Save(); } catch (Exception ex) { Log.Ex("Ajustement par image", ex); }
        status.Text = cfg.FitFor.TryGetValue(f, out var v) ? L.T("Ajustement de cette image : ") + L.T(Walls.FitNames[v]) : L.T("Ajustement par défaut pour cette image");
        if (string.Equals(Library.Current?.Image, f, StringComparison.OrdinalIgnoreCase))
        {
            int fit = cfg.FitOf(f);
            _ = Task.Run(() => { try { Walls.SetFit(fit); } catch (Exception ex) { Log.Ex("Ajustement du fond", ex); } });
        }
    }

    // Ctrl+E : montre le fichier dans l'Explorateur (galerie fermée pour le laisser voir)
    void RevealSelected()
    {
        var it = Current()?.It;
        var f = it?.Local ?? it?.Project;
        if (f == null) { status.Text = "Ce fond n'est pas encore sur le disque."; return; }
        Walls.Reveal(f);
        Close();
    }

    // Suppr : met l'image locale à la corbeille, après confirmation
    void AskDelete()
    {
        var c = Current();
        var f = c?.It.Local;
        if (c == null || f == null || c.It.Project != null) { status.Text = "Seules les images locales peuvent être supprimées."; return; }
        confirmAct = () =>
        {
            confirmAct = null;
            ShowEmpty(null, null, null, null);
            if (!Walls.Recycle(new[] { f })) { status.Text = "Suppression impossible (fichier utilisé ?)"; return; }
            Library.Forget(f);
            int i = cards.IndexOf(c);
            cv.Children.Remove(c.Box);
            cards.Remove(c);
            wArr = Array.Empty<double>();
            if (cards.Count == 0) { _ = Reload(); return; }
            pos = target = Math.Clamp(i, 0, cards.Count - 1);
            capSel = -1; Layout();
            status.Text = "Mis à la corbeille";
        };
        ShowEmpty("Mettre cette image à la corbeille ?", System.IO.Path.GetFileName(f) + "\nTu pourras la récupérer depuis la corbeille de Windows. Échap pour annuler.", "Mettre à la corbeille", confirmAct);
    }

    // ---------- Pagination (sources en ligne) ----------
    // « Page précédente » / « Page suivante » sont des cartes à part, placées tout au début et tout à la fin de la liste.
    void Pick(Card c) { if (c.It.Nav != 0) ChangePage(c.It.Nav); else Apply(c.It); }

    void ChangePage(int dir)
    {
        if (loading || Core.IsOffline(source)) return;            // pas d'appels multiples pendant un chargement
        int p = page + dir;
        if (p < 1 || (dir > 0 && !hasNext)) return;               // limites : première / dernière page
        page = p;
        _ = Reload(false, dir);
    }

    bool Counting => System.Text.RegularExpressions.Regex.IsMatch(status.Text, @"^\d+ / \d+");      // le texte est bien le compteur (pas « Chargement… »)

    void EndJump()
    {
        if (!jumpBox.IsVisible) return;
        jumpBox.Visibility = Visibility.Collapsed;
        counter.Visibility = string.IsNullOrEmpty(status.Text) ? Visibility.Collapsed : Visibility.Visible;
        Keyboard.ClearFocus(); Focus();      // les flèches reviennent à la galerie
    }

    // « 123 » : la carte n° 123 (compté comme le compteur) ; « p 3 » / « page 3 » : la page 3 (sources en ligne)
    void JumpTo(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s.Trim().ToLowerInvariant(), @"^(p(age)?\s*)?(\d{1,7})$");
        if (!m.Success || cards.Count == 0) return;
        int n = int.Parse(m.Groups[3].Value);
        if (m.Groups[1].Success)
        {
            if (Core.IsOffline(source) || loading || n < 1 || n == page) return;
            int dir = Math.Sign(n - page);
            page = n;
            _ = Reload(false, dir);
            return;
        }
        double t = Math.Clamp(n - 1, 0, cards.Count - 1);
        if (Math.Abs(t - pos) > 6) pos = t - Math.Sign(t - pos) * 6;      // saut lointain : on part juste à côté, sans faire défiler des milliers de cartes
        Go(t);
    }

    void SetLoading(bool on) { loading = on; Busy(); }

    void Busy() => loadingBar.Visibility = applying ? Visibility.Visible : Visibility.Collapsed;      // pas de barre au chargement d'une liste (changement de source…), seulement pendant l'application d'un fond

    // ---------- Chargement de la liste (le dernier appel gagne, les précédents sont annulés) ----------
    async Task Reload(bool resetPage = true, int dir = 0)
    {
        if (resetPage) page = 1;
        listCts?.Cancel();
        var ct = (listCts = new CancellationTokenSource()).Token;
        int v = ++reqVer;
        SetLoading(true);
        status.Text = "Chargement…";
        ShowEmpty(null, null, null, null);

        var q = search.Text.Trim();
        List<Item> items = new();
        bool next = false;
        string? title = null, sub = null, btn = null;
        Action? act = null;
        try
        {
            if (source == "Local")
            {
                var folder = cfg.Folder;
                int code;
                (code, items) = await Task.Run(() =>      // hors du thread de l'interface : un gros dossier ne fige plus la galerie
                {
                    var l = Core.ListImages(folder);
                    int c = string.IsNullOrWhiteSpace(folder) ? 1 : !System.IO.Directory.Exists(folder) ? 2 : l.Count == 0 ? 3 : 0;
                    return (c, l);
                }, ct);
                if (q != "")
                    items = items.Where(i => System.IO.Path.GetFileName(i.Local!).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
                if (color > 0 && items.Count > 0)
                {
                    int n = items.Count; var all = items;
                    var prog = new Progress<int>(d => { if (v == reqVer) status.Text = L.T("Analyse des couleurs… " + d + " / " + n); });
                    items = await Task.Run(() => Core.FilterByColor(all, color, ((IProgress<int>)prog).Report, ct), ct);
                    if (items.Count == 0) code = 4;
                }
                int so = SortOf("Local"); var unsorted = items;
                int seed = cfg.ShuffleSeed; if (so > 0) items = await Task.Run(() => SortLocal(unsorted, so, seed), ct);
                if (items.Count == 0)
                {
                    btn = "Ouvrir les paramètres"; act = openSettings;
                    switch (code)
                    {
                        case 1: title = "Aucun dossier de fonds d'écran"; sub = "Ajoute un dossier dans les paramètres pour commencer."; break;
                        case 2: title = "Dossier introuvable"; sub = cfg.Folder; break;
                        case 3:
                            title = "Aucun fond d'écran dans ce dossier";
                            sub = cfg.Folder + "\nDépose tes images dedans (jpg, png, bmp, webp), puis rouvre la galerie.";
                            btn = "Ouvrir le dossier"; act = () => { Core.OpenFolder(cfg.Folder); Close(); };
                            break;
                        case 4: title = "Aucun résultat"; sub = "Aucune image " + Core.Colors[color].Name.ToLowerInvariant() + " dans ce dossier."; btn = "Toutes les couleurs"; act = () => SetColor(0); break;
                        default: title = "Aucun résultat"; sub = "Aucun fichier ne correspond à « " + q + " »."; btn = "Effacer la recherche"; act = ClearSearch; break;
                    }
                }
            }
            else if (source is Core.Fav or Core.Recent)
            {
                int fs = SortOf(Core.Fav); var favRnd = new Random(cfg.ShuffleSeed);
                var src = source == Core.Fav ? (fs == 1 ? Library.Favorites.OrderByDescending(f => f.When) : fs == 2 ? Library.Favorites.OrderBy(f => f.When) : Library.Favorites.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase).OrderBy(_ => favRnd.Next())).ToList() : Library.History.AsEnumerable().Reverse().DistinctBy(h => h.Key).ToList();
                items = await Task.Run(() => src.Where(e => e.Exists).Select(e => e.ToItem())
                    .Where(i => q == "" || (i.Title ?? System.IO.Path.GetFileName(i.Local ?? "")).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList(), ct);
                if (items.Count == 0)
                {
                    title = q != "" ? "Aucun résultat pour « " + q + " »" : source == Core.Fav ? "Aucun favori" : "Aucun fond récent";
                    sub = source == Core.Fav ? "Dans la galerie, Ctrl+D ajoute le fond sélectionné aux favoris." : "Les fonds appliqués apparaîtront ici.";
                    if (q != "") { btn = "Effacer la recherche"; act = ClearSearch; }
                }
            }
            else if (source.StartsWith(Core.AlbumPrefix))
            {
                var files = cfg.Albums.TryGetValue(source[Core.AlbumPrefix.Length..], out var al) ? al.ToList() : new();
                items = await Task.Run(() => files.Where(System.IO.File.Exists).Select(p => new Item { Local = p })
                    .Where(i => q == "" || System.IO.Path.GetFileName(i.Local!).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList(), ct);
                if (items.Count == 0)
                {
                    title = q != "" ? "Aucun résultat pour « " + q + " »" : "Album vide";
                    sub = "Dans la galerie, Ctrl+K range l'image sélectionnée dans un album.";
                    if (q != "") { btn = "Effacer la recherche"; act = ClearSearch; }
                }
            }
            else if (source == Core.WE)
            {
                items = await Task.Run(() => Core.ListWE(cfg, q), ct);      // tous les fonds installés : vidéo, scène, web, application
                if (items.Count == 0)
                {
                    bool none = q == "";
                    title = none ? "Aucun fond Wallpaper Engine trouvé" : "Aucun résultat pour « " + q + " »";
                    sub = none ? "Ouvre la boutique pour t'abonner à des fonds, ou indique le dossier de Wallpaper Engine dans les paramètres."
                               : "Essaie un autre mot-clé ou un type : video, scene, web.";
                    btn = none ? "Ouvrir la boutique" : "Effacer la recherche"; act = none ? OpenStore : ClearSearch;
                }
            }
            else if (source != "Wallhaven" && cfg.GetKey(source) == "" && Core.Sources.Any(s => s.Name == source))
            {
                title = source + " n'est pas initialisé";
                sub = "Il faut une clé API gratuite : crée-la sur le site, puis colle-la dans Paramètres › Sources en ligne.";
                var url = Core.Sources.First(s => s.Name == source).Url;
                btn = "Créer une clé"; act = () => { try { Core.OpenUrl(url); } catch (Exception ex) { Log.Ex("Lien de clé API", ex); } };
            }
            else
            {
                (items, next) = await Core.Online(source, q, page, color, cfg, ct);
                if (items.Count == 0)
                {
                    title = q == "" ? "Rien à afficher" : "Aucun résultat pour « " + q + " »";
                    sub = color > 0 || cfg.MinRes > 0 ? "Essaie un autre mot-clé, une autre couleur ou une résolution minimale plus basse (paramètres)." : "Essaie un autre mot-clé.";
                    if (q != "") { btn = "Effacer la recherche"; act = ClearSearch; }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }   // remplacé par un appel plus récent
        catch (Exception ex)
        {
            Log.Ex("Chargement " + source, ex);
            title = "Impossible de charger " + source;
            sub = ex is OperationCanceledException ? "Délai dépassé." : ex.Message;
            btn = "Réessayer"; act = () => _ = Reload(false);
            if (ex.Message.Contains("clé API")) { sub = "Clé API invalide ou refusée : vérifie-la dans Paramètres › Sources en ligne."; btn = "Ouvrir les paramètres"; act = openSettings; }   // réessayer ne changerait rien
        }
        if (closed || v != reqVer) return;

        hasNext = next;
        cv.Children.Clear(); cards.Clear();
        bool prev = !Core.IsOffline(source) && page > 1;
        if (prev) cards.Add(MakeCard(new Item { Nav = -1 }, ct));
        foreach (var it in items) cards.Add(MakeCard(it, ct));
        if (hasNext) cards.Add(MakeCard(new Item { Nav = 1 }, ct));
        // on arrive sur la première image (page suivante) ou la dernière (page précédente)
        pos = target = dir < 0 ? Math.Max(0, cards.Count - 1 - (hasNext ? 1 : 0)) : (prev && items.Count > 0 ? 1 : 0);
        if (restoreAt != null && cards.Count > 0)      // réouverture : même fond sélectionné (sinon même rang)
        {
            int at = restoreAt == "" ? -1 : cards.FindIndex(c => c.It.Nav == 0 && c.It.Key == restoreAt);
            pos = target = at >= 0 ? at : Math.Clamp(cfg.GalleryIndex, 0, cards.Count - 1);
        }
        restoreAt = null;
        SetLoading(false);
        Layout();
        if (firstShow || srcEnter != 0) { CascadeCards(firstShow ? 1 : srcEnter); firstShow = false; srcEnter = 0; }      // ouverture ou nouvelle source : les cartes arrivent en cascade
        capSel = -1; if (items.Count == 0) status.Text = "";      // le compteur « position / total » est réécrit au prochain affichage
        ShowEmpty(title, sub, btn, act);
    }

    static string TypeLabel(string? t) => L.T(t switch { "video" => "VIDÉO", "scene" => "SCÈNE", "web" => "WEB", "application" => "APP", null or "" => "FOND", _ => t.ToUpperInvariant() });

    Card MakeCard(Item it, CancellationToken ct)
    {
        var c = new Card { It = it, Ct = ct };
        c.Box = new Border { Background = Placeholder, Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(.5, .5), BorderBrush = Edge };
        c.Box.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            int i = cards.IndexOf(c);
            if (it.Nav != 0) ChangePage(it.Nav);      // action directe
            else if (i == Sel) Apply(it); else Go(i);
        };
        if (it.Nav != 0)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = it.Nav < 0 ? "‹" : "›", FontSize = 56, Foreground = Br(t => t.Text), HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = L.T(it.Nav < 0 ? "Page précédente" : "Page suivante"), FontSize = 15, Foreground = Br(t => t.Text), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 6, 0) });
            c.Box.Background = Br(t => t.Field);
            c.Box.Child = sp; c.Box.ClipToBounds = true;
        }
        if (it.Project != null)      // fond Wallpaper Engine : étiquette « TYPE · titre »
        {
            c.Box.Child = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), CornerRadius = new CornerRadius(Math.Min(6, T.ButtonRadius)), Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Child = new TextBlock { Text = TypeLabel(it.Type) + (it.Video == null ? " (WE)" : "") + " · " + it.Title, Foreground = Brushes.White, FontSize = 12, MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis }
            };
            c.Box.ClipToBounds = true;
        }
        cv.Children.Add(c.Box);
        return c;
    }

    void Go(double t)
    {
        if (cards.Count == 0) return;
        double was = target;
        target = Math.Clamp(t, 0, cards.Count - 1);
        if (Math.Round(target) != Math.Round(was)) Sfx.Play(Sfx.Kind.Tick);
        if (!Motion.On) { pos = target; Layout(); return; }      // sans animations : on saute directement
        if (!ticking) { ticking = true; CompositionTarget.Rendering += Tick; }
    }

    void Tick(object? s, EventArgs e)
    {
        pos += (target - pos) * .2;      // décélération douce, sans dépassement
        if (Math.Abs(target - pos) < .003) { pos = target; CompositionTarget.Rendering -= Tick; ticking = false; }
        Layout();
    }

    bool firstShow = true;
    /// <summary>Les cartes visibles arrivent en cascade, la carte sélectionnée d'abord puis ses voisines (de loin en loin) ;
    /// sens : +1 du bas, -1 du haut. Le carrousel reprend la main à la fin (Arrive libère opacité et position).</summary>
    void CascadeCards(int dir)
    {
        if (!Motion.On || !Motion.CascadeOn) return;
        Motion.Measure("cascade cartes", Motion.Standard + Motion.StaggerSteps * Motion.Stagger);
        int sel = Sel;
        for (int i = 0; i < cards.Count; i++)
        {
            var b = cards[i].Box;
            if (b.Visibility != Visibility.Visible) continue;
            int step = Math.Abs(i - sel);
            Motion.Arrive(b, OpacityProperty, 0, 1, step);
            Motion.Arrive(b, Canvas.TopProperty, Canvas.GetTop(b) + Motion.Rise * 2 * dir, Canvas.GetTop(b), step);      // cartes plus grandes : montée doublée
        }
    }

    static void Place(FrameworkElement e, double x, double y, double w, double h, double op)
    {
        Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
        e.Width = w; e.Height = h; e.Opacity = op; e.Visibility = Visibility.Visible;
    }

    // La galerie occupe toute la largeur de l'écran. Les cartes éloignées ont toutes la même taille ; en devenant la carte
    // sélectionnée, une carte s'agrandit jusqu'à la forme ENTIÈRE de son image (même format, aucun recadrage).
    // Les positions sont cumulées : l'espacement reste juste quelle que soit la forme des cartes.
    void Layout()
    {
        if (Sel != capSel || cards.Count != capCount) { capSel = Sel; capCount = cards.Count; UpdateCaption(); hdTimer.Stop(); hdTimer.Start(); }
        int n = cards.Count;
        if (n == 0) return;
        var s = Styles[cfg.Style];
        double k = Width / 1920.0, cx = Width / 2, cy = Height / 2 + 30;
        double SW = s.SW * k, SH = s.SH * k, Gap = s.Gap * k;
        double maxW = s.W0 * k, maxH = s.H0 * k * 1.25;       // zone maximale de la carte sélectionnée
        if (wArr.Length != n) { wArr = new double[n]; hArr = new double[n]; xArr = new double[n]; }

        double acc = 0;
        for (int i = 0; i < n; i++)
        {
            double t = Math.Min(Math.Abs(i - pos), 1);
            double a = cards[i].Aspect, cw = Math.Min(maxW, maxH * a), ch = cw / a;      // forme entière de l'image, dans la zone maximale
            wArr[i] = cw + (SW - cw) * t; hArr[i] = ch + (SH - ch) * t;
            xArr[i] = acc; acc += wArr[i] + Gap;
        }
        int k0 = Math.Clamp((int)Math.Floor(pos), 0, n - 1), k1 = Math.Min(k0 + 1, n - 1);
        double f = pos - k0, c0 = xArr[k0] + wArr[k0] / 2, c1 = xArr[k1] + wArr[k1] / 2;
        double shift = cx - (c0 + (c1 - c0) * f);              // la position « pos » est toujours au centre de l'écran

        for (int i = 0; i < n; i++)
        {
            var c = cards[i];
            double ad = Math.Abs(i - pos), t = Math.Min(ad, 1);
            double w = wArr[i], h = hArr[i], x = xArr[i] + shift, y = cy - h / 2 - s.Rise * k * t;
            c.Near = ad <= 40 && x + w > -60 && x < Width + 60;
            if (!c.Near)
            {
                c.Box.Visibility = Visibility.Collapsed;
                Unload(c);
                continue;
            }
            Transform tr = s.Skew == 0 ? Transform.Identity : new SkewTransform(s.Skew, 0);

            Place(c.Box, x, y, w, h, 1);
            c.Box.CornerRadius = new CornerRadius((T.CardRadius >= 0 ? T.CardRadius : s.Radius) * k);
            c.Box.BorderThickness = new Thickness(T.EdgeWidth * (1 - t));
            c.Box.RenderTransform = tr;
            Panel.SetZIndex(c.Box, 100 - (int)(ad * 10));
            EnsureLoaded(c);
        }
    }

    // Zone de la galerie : un clic entre deux fonds d'écran ne fait rien ; un clic au-dessus/en dessous ferme.
    // Un clic ne ferme la galerie que loin (20 px) de tout ce qui est affiché : barre, message, pied, fonds
    FrameworkElement foot = null!;
    Border? widgets;
    bool NearShown(Point p)
    {
        foreach (var e in new[] { bar, (FrameworkElement)empty, foot }.Concat(widgets == null ? [] : new FrameworkElement[] { widgets }).Concat(cards.Select(c => (FrameworkElement)c.Box)))
        {
            if (!e.IsVisible || e.Opacity < .05 || e.ActualWidth == 0) continue;
            var r = e.TransformToAncestor(this).TransformBounds(new Rect(e.RenderSize));
            r.Inflate(20, 20);
            if (r.Contains(p)) return true;
        }
        return false;
    }

    // ---------- Flou de l'arrière-plan : capture du bureau, réduite puis floutée (léger, sans assombrir) ----------
    static BitmapSource? Capture(int level)
    {
        if (level <= 0) return null;
        try
        {
            var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            int div = 2 + level * 4 / 100, rad = Math.Clamp((level + 20) / 35, 1, 3);      // level en % : 33 = ancien « léger », 66 = « moyen », 100 = « fort »
            int sw = Math.Max(1, b.Width / div), sh = Math.Max(1, b.Height / div);
            var fmt = System.Drawing.Imaging.PixelFormat.Format32bppArgb;
            using var small = new System.Drawing.Bitmap(sw, sh, fmt);
            using (var g = System.Drawing.Graphics.FromImage(small))
            {
                // réduction directe écran -> petite image (GDI « halftone ») : aucune grande image intermédiaire en mémoire
                var dst = g.GetHdc();
                var src = GetDC(IntPtr.Zero);
                SetStretchBltMode(dst, 4);
                StretchBlt(dst, 0, 0, sw, sh, src, b.Left, b.Top, b.Width, b.Height, 0x00CC0020);
                ReleaseDC(IntPtr.Zero, src);
                g.ReleaseHdc(dst);
            }
            var data = small.LockBits(new System.Drawing.Rectangle(0, 0, sw, sh), System.Drawing.Imaging.ImageLockMode.ReadOnly, fmt);
            int stride = data.Stride;
            var px = new byte[stride * sh];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, px.Length);
            small.UnlockBits(data);
            BoxBlur(px, sw, sh, stride, rad); BoxBlur(px, sw, sh, stride, rad);
            var bs = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgr32, null, px, stride);
            bs.Freeze();
            return bs;
        }
        catch { return null; }
    }

    static void BoxBlur(byte[] p, int w, int h, int stride, int r)
    {
        var tmp = new byte[p.Length];
        int n = 2 * r + 1;
        for (int y = 0; y < h; y++)
            for (int c = 0; c < 3; c++)
            {
                int row = y * stride, sum = 0;
                for (int x = -r; x <= r; x++) sum += p[row + Math.Clamp(x, 0, w - 1) * 4 + c];
                for (int x = 0; x < w; x++)
                {
                    tmp[row + x * 4 + c] = (byte)(sum / n);
                    sum += p[row + Math.Min(w - 1, x + r + 1) * 4 + c] - p[row + Math.Max(0, x - r) * 4 + c];
                }
            }
        for (int x = 0; x < w; x++)
            for (int c = 0; c < 3; c++)
            {
                int sum = 0;
                for (int y = -r; y <= r; y++) sum += tmp[Math.Clamp(y, 0, h - 1) * stride + x * 4 + c];
                for (int y = 0; y < h; y++)
                {
                    p[y * stride + x * 4 + c] = (byte)(sum / n);
                    sum += tmp[Math.Min(h - 1, y + r + 1) * stride + x * 4 + c] - tmp[Math.Max(0, y - r) * stride + x * 4 + c];
                }
            }
    }

    // Fond flou « live » : après un choix, le flou se fond en douceur vers une nouvelle capture de l'écran, prise pendant que la galerie
    // est retirée (Peek) : le nouveau fond avec la barre des tâches et les applis, comme à l'ouverture (et non l'image seule).
    async Task SwapBackdrop()
    {
        int v = ++bgVer;
        var bs = await Task.Run(() => Capture(cfg.BlurLevel));
        if (closed || v != bgVer || bs == null) return;
        double from = bgB.Opacity;
        bgB.Background = new ImageBrush(bs) { Stretch = Stretch.UniformToFill };
        var anim = new System.Windows.Media.Animation.DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(Motion.On ? Motion.Slow * Motion.Speed : 0))
        { EasingFunction = Motion.Flow };      // fondu sur place : doux aux deux bouts
        anim.Completed += (_, _) =>
        {
            if (v != bgVer) return;
            bgA.Background = bgB.Background;
            bgB.BeginAnimation(OpacityProperty, null);
            bgB.Opacity = 0;
        };
        bgB.BeginAnimation(OpacityProperty, anim);
    }

    // Seules les miniatures proches de l'écran sont en mémoire.
    async void EnsureLoaded(Card c)
    {
        if (c.State != 0 || c.It.Nav != 0) return;
        c.State = 1;
        try
        {
            var img = await Task.Run(() => Core.Thumb(c.It, c.Ct), c.Ct);
            if (closed || !c.Near) { c.State = 0; return; }
            c.B.ImageSource = img;
            // vraies dimensions si la source les donne : les miniatures en ligne sont souvent recadrées (Wallhaven : toujours 16:9)
            double a = Math.Clamp(c.It.W > 0 && c.It.H > 0 ? c.It.W / (double)c.It.H : img.PixelWidth / (double)img.PixelHeight, 0.5, 2.4);
            if (Math.Abs(a - c.Aspect) > .01 && !relayout) { relayout = true; _ = Dispatcher.BeginInvoke(() => { relayout = false; if (!closed) Layout(); }); }   // différé : on est peut-être dans Layout
            c.Aspect = a;
            c.Box.Background = c.B;
            c.State = 2;
        }
        catch { c.State = c.Ct.IsCancellationRequested ? 0 : 3; }
    }

    // Carte sélectionnée : image pleine définition (les miniatures font 432 à 640 px, la carte du centre bien plus sur un grand écran).
    // En ligne, le fichier téléchargé est celui qu'« appliquer » utilisera : l'application devient alors immédiate.
    async void LoadHd(Card c)
    {
        var it = c.It;
        if (c.Hd || c.State != 2 || it.Nav != 0 || it.Project != null || (it.Local == null && it.FullUrl == null)) return;
        c.Hd = true;
        int w = (int)(Styles[cfg.Style].W0 * Width / 1920 * 1.25);
        try
        {
            var file = it.Local ?? await Core.Download(it, c.Ct);
            var img = await Task.Run(() => Core.Load(file, w), c.Ct);
            if (closed || c.State != 2) return;
            c.B.ImageSource = img;
        }
        catch (Exception ex) { c.Hd = false; if (!c.Ct.IsCancellationRequested) Log.Write("Image nette : " + ex.Message); }
    }

    void Unload(Card c)
    {
        c.Hd = false;
        if (c.State != 2) return;
        c.B.ImageSource = null;
        c.Box.Background = Placeholder;
        c.State = 0;
    }

    // Dernier clic gagnant : choisir un autre fond annule le téléchargement en cours.
    // Tout est hors du thread UI ; la barre de chargement reste visible pendant l'opération.
    async void Apply(Item it)
    {
        if (choose != null) { Choose(it); return; }
        applyCts?.Cancel();
        var ct = (applyCts = new CancellationTokenSource()).Token;
        int v = ++applyVer;
        applying = true; Busy();
        Sfx.Play(Sfx.Kind.Apply);      // tout de suite, avec le second clic (ou Entrée) : pas à la fin de l'application
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            bool we = it.Project != null;      // Wallpaper Engine : c'est lui qui affiche le fond (vidéo, scène, web…)
            status.Text = we || it.Local != null ? "Application…" : "Téléchargement…";
            string? image = we ? null : it.Local ?? await Core.Download(it, ct);
            Motion.Step("téléchargement", sw);
            status.Text = "Application…";
            if (Motion.On && Motion.RecedeOn) await Peek(true);      // la galerie se retire : on voit le bureau changer de fond
            Motion.Step("recul", sw);
            if (v != applyVer) return;
            var e = Entry.From(it, image);
            if (!we && screen >= 0 && screen < monitors.Count) e.Monitor = monitors[screen].Id;
            var p = await Walls.ApplyAsync(e, cfg, ct, t => status.Text = t);     // p : image servant à la couleur d'accent et au flou
            Motion.Step("Walls.ApplyAsync", sw);
            if (v != applyVer) return;
            Core.SyncAccent(cfg, p);      // couleurs de Windows et paramètres ouverts : tout de suite
            Motion.Step("accent", sw);
            if (we && !IsActive) { ForceForeground(new WindowInteropHelper(this).Handle); Activate(); }   // Wallpaper Engine qui démarre prend le premier plan : le clavier revient à la galerie
            status.Text = "Fond d'écran appliqué" + (e.Monitor != null ? " (écran " + (screen + 1) + ")" : "");
            var swap = cfg.BlurLevel > 0 && peeked ? SwapBackdrop() : Task.CompletedTask;      // galerie restée visible : on garde la capture de l'ouverture
            if (peeked)      // le temps de voir le nouveau fond, puis la galerie revient (plus tôt au premier clic ou à la première touche)
            {
                holdCts = new CancellationTokenSource();
                try { await Task.Delay(1100, holdCts.Token); } catch (OperationCanceledException) { }
                await swap;
            }
            Motion.Step("capture + attente", sw);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Ex("Application du fond", ex);
            if (v == applyVer)
            {
                status.Text = "Erreur";
                ShowEmpty("Impossible d'appliquer ce fond", ex is OperationCanceledException ? "Délai dépassé." : ex.Message, "OK", () => ShowEmpty(null, null, null, null));
            }
        }
        finally { if (v == applyVer) { applying = false; Busy(); _ = Peek(false).ContinueWith(_ => Motion.Step("retour", sw)); } }
    }

    // Mode « choisir une image » : télécharge si besoin, passe le fichier à « choose », puis la galerie se ferme
    async void Choose(Item it)
    {
        if (it.Project != null || it.Video != null) { status.Text = "Seules les images peuvent aller sur l'écran de verrouillage."; return; }
        applyCts?.Cancel();
        var ct = (applyCts = new CancellationTokenSource()).Token;
        int v = ++applyVer;
        applying = true; Busy();
        Sfx.Play(Sfx.Kind.Apply);
        try
        {
            status.Text = it.Local != null ? "Application…" : "Téléchargement…";
            var file = it.Local ?? await Core.Download(it, ct);
            if (v != applyVer) return;
            status.Text = "Application…";
            await choose!(file);
            Close();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Ex("Écran de verrouillage", ex);
            if (v == applyVer) { status.Text = "Erreur"; ShowEmpty("Impossible de changer l'écran de verrouillage", ex.Message, "OK", () => ShowEmpty(null, null, null, null)); }
        }
        finally { if (v == applyVer) { applying = false; Busy(); } }
    }

    void Back() { holdCts?.Cancel(); _ = Peek(false); }

    Task Peek(bool away)
    {
        if (peeked == away || closed) return Task.CompletedTask;
        peeked = away; root.IsHitTestVisible = !away;
        var tcs = new TaskCompletionSource();
        Motion.Recede(root, away, () => tcs.TrySetResult());
        return Task.WhenAny(tcs.Task, Task.Delay(700));      // filet : une animation interrompue ne bloque jamais l'application
    }
}
