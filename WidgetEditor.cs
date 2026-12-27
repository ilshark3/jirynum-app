using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WallSwitch;

/// <summary>Éditeur des widgets, plein écran : le bureau en réduction (le fond et les widgets, à glisser et à agrandir), et dessous une barre
/// avec les préréglages, les widgets à activer, la grille et « Terminé ». Tout est enregistré au fur et à mesure.</summary>
sealed class WidgetEditor : Window
{
    /// <summary>Un carreau : environ 20 px, ajusté pour qu'un nombre pair remplisse la zone de travail (lignes sur les bords et au centre).</summary>
    static Size Cell { get { var a = Widgets.Area; return new(a.Width / 2 / Math.Round(a.Width / 40), a.Height / 2 / Math.Round(a.Height / 40)); } }
    const double MinW = 120, MinH = 60;
    readonly Config cfg;
    readonly Canvas cv = new();
    readonly Image back = new();
    readonly System.Windows.Shapes.Path lines = new() { IsHitTestVisible = false, Stroke = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)) };
    readonly ComboBox presets = AlbumManager.Pick(190);
    readonly CheckBox auto = MainWindow.Switch(), grid = MainWindow.Switch();
    readonly StackPanel tiles = new() { Orientation = Orientation.Horizontal }, options = new() { Orientation = Orientation.Horizontal };
    readonly Border optBox = new();      // ligne d'options flottante (horloge, aide)
    readonly TextBlock hint = MainWindow.Small(new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
    readonly StackPanel autoBox = new() { Orientation = Orientation.Horizontal };
    readonly Button delete = MainWindow.IconButton("\uE711", "Supprimer le préréglage");
    readonly List<(WidgetDef Def, WidgetView View, Grid Host, Border Frame)> items = new();
    WidgetDef? sel;
    CalmMap? map;
    bool filling, more, dragging;      // more : réglages du widget choisi ouverts (roue crantée de sa pastille)
    public IEnumerable<WidgetView> Views => items.Select(i => i.View);
    List<WidgetDef> Defs => Widgets.Current(cfg);

    public WidgetEditor(Config c)
    {
        cfg = c;
        // pas de barre de titre (Paint en pose une aux fenêtres qui n'ont pas déjà ce réglage)
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Title = L.T("Jirynum – Widgets");
        WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = 0;
        double sw = Width = SystemParameters.PrimaryScreenWidth, sh = Height = SystemParameters.PrimaryScreenHeight;

        // Le bureau en réduction ; les positions restent celles du vrai écran
        const double foot = 112;      // la barre seule : la ligne d'options flotte au-dessus quand elle sert
        double k = (sh - foot - 24) / sh;
        var a = Widgets.Area;
        double px = k * VisualTreeHelper.GetDpi(this).DpiScaleX; double Px(double v) => (Math.Round(v * px) + .5) / px;      // chaque ligne sur un pixel entier : toutes de la même finesse
        var g = new StreamGeometry();
        using (var c1 = g.Open())
        {
            for (double x = a.X; x < a.Right + 1; x += Cell.Width) { c1.BeginFigure(new Point(Px(x), a.Y), false, false); c1.LineTo(new Point(Px(x), a.Bottom), true, false); }
            for (double y = a.Y; y < a.Bottom + 1; y += Cell.Height) { c1.BeginFigure(new Point(a.X, Px(y)), false, false); c1.LineTo(new Point(a.Right, Px(y)), true, false); }
        }
        g.Freeze(); lines.Data = g; lines.StrokeThickness = 1 / px;
        var stage = new Grid { Width = sw, Height = sh, ClipToBounds = true, Background = Brushes.Black, LayoutTransform = new ScaleTransform(k, k) };
        stage.Children.Add(back); stage.Children.Add(lines); stage.Children.Add(cv);
        // Barre des tâches, à sa vraie place : ce que la zone de travail laisse d'un côté de l'écran
        foreach (var r in new[] { new Rect(0, 0, a.X, sh), new Rect(0, 0, sw, a.Y), new Rect(a.Right, 0, Math.Max(0, sw - a.Right), sh), new Rect(0, a.Bottom, sw, Math.Max(0, sh - a.Bottom)) })
        {
            if (r.Width < 1 || r.Height < 1) continue;
            var name = new TextBlock { Text = L.T("Barre des tâches"), FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (r.Height > r.Width) name.LayoutTransform = new RotateTransform(-90);
            var task = new Border { Width = r.Width, Height = r.Height, Margin = new Thickness(r.X, r.Y, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = name, Opacity = .92, IsHitTestVisible = false };
            task.SetResourceReference(Border.BackgroundProperty, "WsDock"); stage.Children.Insert(2, task);      // sous les widgets
        }
        stage.Clip = new RectangleGeometry(new Rect(0, 0, sw, sh), 20, 20);
        cv.Background = Brushes.Transparent;      // un clic à côté désélectionne
        cv.MouseLeftButtonDown += (_, _) => Select(null);

        // Barre du bas : préréglages | widgets | grille, terminé
        var add = MainWindow.IconButton("", "Nouveau préréglage"); var rename = MainWindow.IconButton("", "Renommer le préréglage");
        presets.Margin = new Thickness(0, 0, 8, 0);
        AutomationProperties.SetName(presets, L.T("Préréglage")); presets.ToolTip = L.T("Préréglage");
        presets.SelectionChanged += (_, _) => { if (filling || presets.SelectedItem is not string n) return; cfg.WidgetPreset = n; Widgets.Save(); sel = null; Build(); };
        add.Click += (_, _) =>
        {
            if (AlbumManager.Ask(this, cfg, "Nouveau préréglage", "") is not { } n) return;
            if (!cfg.WidgetPresets.ContainsKey(n)) cfg.WidgetPresets[n] = new();      // vide : on active les widgets voulus dans la barre
            cfg.WidgetPreset = n; Widgets.Save(); sel = null; Build();
        };
        rename.Click += (_, _) =>
        {
            var old = cfg.WidgetPreset;
            if (AlbumManager.Ask(this, cfg, "Renommer le préréglage", old) is not { } n || n == old) return;
            if (cfg.WidgetPresets.ContainsKey(n)) { hint.Text = L.T("Un préréglage porte déjà ce nom."); optBox.Visibility = Visibility.Visible; return; }
            cfg.WidgetPresets[n] = cfg.WidgetPresets[old]; cfg.WidgetPresets.Remove(old); cfg.WidgetPreset = n; Widgets.Save(); Build();
        };
        delete.Click += (_, _) =>
        {
            if (!AlbumManager.Confirm(this, cfg, string.Format(L.T("Supprimer le préréglage « {0} » ?"), cfg.WidgetPreset))) return;
            cfg.WidgetPresets.Remove(cfg.WidgetPreset); sel = null; Build(); Widgets.Save();
        };
        grid.IsChecked = cfg.WidgetGrid; AutomationProperties.SetName(grid, L.T("Grille"));
        void Grille(bool on) { cfg.WidgetGrid = on; Widgets.Save(); Lines(); }
        grid.Checked += (_, _) => Grille(true); grid.Unchecked += (_, _) => Grille(false);
        var done = MainWindow.Btn("Terminé"); done.Padding = new Thickness(20, 8, 20, 8); done.Margin = new Thickness(16, 0, 0, 0); done.VerticalAlignment = VerticalAlignment.Center;
        done.SetResourceReference(BackgroundProperty, "WsAccent"); done.SetResourceReference(ForegroundProperty, "WsOnAccent");
        done.Click += (_, _) => Close();
        static FrameworkElement Sep() { var b = new Border { Width = 1, Margin = new Thickness(12, 8, 12, 8) }; b.SetResourceReference(Border.BackgroundProperty, "WsBorder"); return b; }
        static TextBlock Lbl(string s) => new() { Text = L.T(s), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var e in new UIElement[] { presets, add, rename, delete, Sep(), tiles, Sep(), Lbl("Grille"), grid, done }) row.Children.Add(e);
        foreach (var b in new[] { add, rename, delete }) b.VerticalAlignment = VerticalAlignment.Center;

        // Au-dessus : le placement automatique de l'horloge, seulement quand elle est choisie
        AutomationProperties.SetName(auto, L.T("Placement automatique"));
        void Auto(bool on) { if (filling || sel == null) return; if (!on) Fix(sel); sel.Auto = on; Widgets.Save(); Layout(); }
        auto.Checked += (_, _) => Auto(true); auto.Unchecked += (_, _) => Auto(false);
        autoBox.Children.Add(Lbl("Placement automatique")); autoBox.Children.Add(auto); autoBox.Margin = new Thickness(0, 0, 16, 0);
        autoBox.ToolTip = L.T("L'horloge va toute seule dans la zone la plus calme du fond d'écran");
        MakeOwn();
        options.Children.Add(hint); options.Children.Add(autoBox); options.Children.Add(own);
        options.Height = 40;
        optBox.Child = new Viewbox { Child = options, StretchDirection = StretchDirection.DownOnly }; optBox.MaxWidth = sw - 32; optBox.Padding = new Thickness(16, 2, 16, 2); optBox.CornerRadius = new CornerRadius(18); optBox.HorizontalAlignment = HorizontalAlignment.Center; optBox.VerticalAlignment = VerticalAlignment.Bottom;
        optBox.SetResourceReference(Border.BackgroundProperty, "WsPanel");

        var bar = new Border { Padding = new Thickness(16, 12, 16, 12), Child = row };
        bar.SetResourceReference(Border.BackgroundProperty, "WsPanel"); bar.SetResourceReference(Border.CornerRadiusProperty, "WsPanelRadius");
        var root = new DockPanel();
        var footBox = new Grid { Height = foot, Children = { new Viewbox { StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(16, 16, 16, 28), VerticalAlignment = VerticalAlignment.Bottom, Child = bar } } };      // petit écran : la barre rétrécit au lieu d'être coupée
        DockPanel.SetDock(footBox, Dock.Bottom); root.Children.Add(footBox);
        stage.VerticalAlignment = VerticalAlignment.Bottom; stage.HorizontalAlignment = HorizontalAlignment.Center;
        root.Children.Add(stage);
        optBox.Margin = new Thickness(0, 0, 0, foot - 4);
        Content = new Grid { Children = { root, optBox } };

        PreviewKeyDown += OnKey;
        Build(); Repaint();
        Loaded += (_, _) => { Motion.Run(stage, OpacityProperty, 0, 1, Motion.Standard); Sfx.Play(Sfx.Kind.Open, Motion.Land(Motion.Standard)); };
        Closed += (_, _) => Sfx.Play(Sfx.Kind.Close);
    }

    /// <summary>Thème et fond d'écran relus (ouverture, ou changés pendant l'édition).</summary>
    public async void Repaint()
    {
        MainWindow.Paint(this, Theme.From(Theme.SettingsLook(cfg)));
        Layout();
        var path = Theme.WallpaperPath(); int pos = Widgets.FitPos(cfg, path), px = (int)(Width * VisualTreeHelper.GetDpi(this).DpiScaleX);
        map = await Task.Run(() => CalmMap.Load(path, pos));
        Layout();
        try { if (path != null) back.Source = await Task.Run(() => Core.Load(path, px)); } catch (Exception ex) { Log.Ex("Widgets : fond", ex); }
        back.Stretch = pos switch { 3 => Stretch.Uniform, 2 => Stretch.Fill, _ => Stretch.UniformToFill };
    }

    void Lines() => lines.Visibility = cfg.WidgetGrid ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Reconstruit tout pour le préréglage en cours.</summary>
    void Build()
    {
        var defs = Defs;
        filling = true;
        presets.ItemsSource = cfg.WidgetPresets.Keys.OrderBy(x => x).ToList(); presets.SelectedItem = cfg.WidgetPreset;
        filling = false;
        delete.IsEnabled = cfg.WidgetPresets.Count > 1; delete.Opacity = delete.IsEnabled ? 1 : .4;
        cv.Children.Clear(); items.Clear(); more = false;
        foreach (var d in defs) Add(d);
        tiles.Children.Clear();
        foreach (var kind in Widgets.Types)
        {
            bool on = defs.Any(d => d.Type == kind.Id);
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var g = MainWindow.Glyph(kind.Glyph, 16); var tx = new TextBlock { Text = L.T(kind.Name), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(g); sp.Children.Add(tx);
            var b = new Button { Content = sp, Padding = new Thickness(14, 9, 16, 9), Margin = new Thickness(0, 0, 8, 0) };
            if (on) { b.SetResourceReference(BackgroundProperty, "WsAccentSoft"); b.SetResourceReference(BorderBrushProperty, "WsAccent"); } else b.Opacity = .75;
            AutomationProperties.SetName(b, L.T(kind.Name)); AutomationProperties.SetHelpText(b, L.T(on ? "Activé" : "Désactivé"));
            b.ToolTip = L.T(on ? "Retirer ce widget" : "Ajouter ce widget");
            b.Click += (_, _) => Toggle(kind);
            tiles.Children.Add(b);
        }
        Lines(); Layout();
    }

    void Toggle(Widgets.Kind kind)
    {
        var defs = Defs;
        if (defs.RemoveAll(d => d.Type == kind.Id) > 0) sel = null;
        else
        {
            var a = Widgets.Area;
            defs.Add(sel = new WidgetDef { Type = kind.Id, Style = kind.Id switch { "media" => 1, "weather" => 2, _ => 0 }, W = kind.W, H = kind.H, X = Math.Round(a.X + (a.Width - kind.W) / 2), Y = Math.Round(a.Y + (a.Height - kind.H) / 2) });      // au centre, prêt à être glissé
        }
        Widgets.Save(); Build();
    }

    void Add(WidgetDef d)
    {
        var view = new WidgetView(d);
        var frame = new Border { BorderThickness = new Thickness(2), Margin = new Thickness(-1), IsHitTestVisible = false };
        frame.SetResourceReference(Border.BorderBrushProperty, "WsAccent");
        var grip = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, -11, -11), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), ToolTip = L.T("Changer la taille") };
        grip.SetResourceReference(Border.BackgroundProperty, "WsAccent");
        var host = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Children = { view, frame, grip } };
        // Sur le widget choisi : ‹ style › au-dessus de lui, et la molette fait défiler les styles
        if (Widgets.Styles.TryGetValue(d.Type, out var styles))
        {
            var prev = MainWindow.IconButton("\uE76B", "Style précédent"); var next = MainWindow.IconButton("\uE76C", "Style suivant");
            prev.Width = next.Width = 36; prev.Height = next.Height = 32;
            prev.Click += (_, _) => SetStyle(d, (d.Style + styles.Length - 1) % styles.Length);
            next.Click += (_, _) => SetStyle(d, (d.Style + 1) % styles.Length);
            var gear = MainWindow.IconButton("\uE713", "Réglages de ce widget"); gear.Width = 36; gear.Height = 32; gear.Click += (_, _) => { more = !more; Layout(); };
            var name = new TextBlock { MinWidth = 96, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var chip = new Border { Padding = new Thickness(4, 2, 4, 2), CornerRadius = new CornerRadius(18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Arrow,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { prev, name, next, gear } } };
            if (d.Type == "bars")
            {
                var side = MainWindow.IconButton("\uE7AD", "Changer de côté (bas, gauche, haut, droite)"); side.Width = 36; side.Height = 32;
                side.Click += (_, _) => { Widgets.Turn(d); Widgets.Save(); Layout(); };
                ((StackPanel)chip.Child).Children.Insert(3, side);
            }
            if (d.Type == "weather")
            {
                var city = MainWindow.IconButton("\uE707", "Ville pour la météo"); city.Width = 36; city.Height = 32;
                city.Click += async (_, _) =>
                {
                    var say = await Weather.Choose(this, cfg);
                    if (say == null) return;
                    if (say == "") { Widgets.Save(); Weather.Tick(cfg); view.InvalidateVisual(); } else { hint.Text = say; optBox.Visibility = Visibility.Visible; }
                };
                ((StackPanel)chip.Child).Children.Insert(3, city);
            }
            chip.SetResourceReference(Border.BackgroundProperty, "WsPanel");
            chip.MouseLeftButtonDown += (_, x) => x.Handled = true;      // pas de glisser depuis la pastille
            AutomationProperties.SetName(chip, L.T("Style du widget"));
            host.Children.Add(chip);
            host.MouseWheel += (_, x) => { if (sel != d) return; SetStyle(d, (d.Style + (x.Delta < 0 ? 1 : styles.Length - 1)) % styles.Length); x.Handled = true; };
        }
        cv.Children.Add(host); items.Add((d, view, host, frame));
        Drag(host, d, false); Drag(grip, d, true);
    }

    void SetStyle(WidgetDef d, int s) { Widgets.SetStyle(d, s); Widgets.Save(); Layout(); }

    // Réglages propres au widget choisi (couleurs, police, fond, arrondi, tuiles du widget Système)
    readonly StackPanel own = new() { Orientation = Orientation.Horizontal }, parts = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0) };
    readonly ComboBox oPal = AlbumManager.Pick(200), oFont = AlbumManager.Pick(130);
    readonly Slider oFill = Bar(100, 5), oRad = Bar(24, 1);
    readonly Button reset = MainWindow.IconButton("\uE7A7", "Reprendre les réglages communs");
    static Slider Bar(double max, double step) => new() { Maximum = max, SmallChange = step, LargeChange = step * 4, TickFrequency = step, IsSnapToTickEnabled = true, Width = 110, VerticalAlignment = VerticalAlignment.Center };
    void MakeOwn()
    {
        void Own(Action<WidgetDef> set) { if (filling || sel == null) return; set(sel); Widgets.Save(); Layout(); }
        oPal.ItemsSource = new[] { "D'après le fond d'écran", "Catppuccin Mocha", "Tokyo Night", "Nord" }.Select(L.T).ToArray();
        oFont.ItemsSource = new[] { "Chasse fixe", "Celle de l'app" }.Select(L.T).ToArray();
        oPal.SelectionChanged += (_, _) => Own(d => d.Palette = oPal.SelectedIndex); oFont.SelectionChanged += (_, _) => Own(d => d.Font = oFont.SelectedIndex);
        oFill.ValueChanged += (_, _) => Own(d => d.Fill = (int)oFill.Value); oRad.ValueChanged += (_, _) => Own(d => d.Radius = (int)oRad.Value);
        reset.Click += (_, _) => Own(d => { d.Palette = d.Font = d.Fill = d.Radius = null; d.Hide = 0; });
        foreach (var (name, c) in new (string, Control)[] { ("Couleurs", oPal), ("Police", oFont), ("Fond", oFill), ("Arrondi", oRad) })
        {
            AutomationProperties.SetName(c, L.T(name));
            if (c is ComboBox) { c.Margin = new Thickness(0, 0, 8, 0); c.ToolTip = L.T(name); own.Children.Add(c); continue; }
            own.Children.Add(new TextBlock { Text = L.T(name), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) }); own.Children.Add(c);
        }
        foreach (var (i, name) in new[] { (0, "CPU"), (1, "RAM"), (2, "Temp. GPU"), (3, "Disque") })
        {
            var b = new Button { Content = L.T(name), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, L.T("Afficher") + " " + L.T(name));
            b.Click += (_, _) => Own(d => { if ((d.Hide ^ 1 << i) != 15) d.Hide ^= 1 << i; });      // il en reste toujours une
            parts.Children.Add(b);
        }
        own.Children.Add(parts); own.Children.Add(reset);
        reset.VerticalAlignment = VerticalAlignment.Center; reset.Margin = new Thickness(8, 0, 0, 0);
    }
    /// <summary>Recopie les réglages du widget choisi dans la ligne (« filling » : sans les réenregistrer).</summary>
    void ShowOwn()
    {
        own.Visibility = sel == null ? Visibility.Collapsed : Visibility.Visible;
        if (sel is not { } d) return;
        oPal.SelectedIndex = Math.Clamp(d.Palette ?? cfg.WidgetPalette, 0, 3); oFont.SelectedIndex = Math.Clamp(d.Font ?? cfg.WidgetFont, 0, 1);
        oFill.Value = d.Fill ?? cfg.WidgetFill; oRad.Value = d.Radius ?? cfg.WidgetRadius;
        parts.Visibility = d.Type == "system" ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < parts.Children.Count; i++)
        {
            var b = (Button)parts.Children[i]; bool on = (d.Hide >> i & 1) == 0;
            if (on) b.SetResourceReference(BackgroundProperty, "WsAccentSoft"); else b.ClearValue(BackgroundProperty);
            b.Opacity = on ? 1 : .6; AutomationProperties.SetHelpText(b, L.T(on ? "Activé" : "Désactivé"));
        }
        bool mine = d.Palette != null || d.Font != null || d.Fill != null || d.Radius != null || d.Hide != 0;
        reset.IsEnabled = mine; reset.Opacity = mine ? 1 : .35;
    }

    /// <summary>Glisser (déplacer) ou tirer la poignée (agrandir), aligné sur la grille si elle est active.</summary>
    void Drag(FrameworkElement e, WidgetDef d, bool size)
    {
        Point from = default; Rect r0 = default; bool moved = false;
        e.MouseLeftButtonDown += (_, x) => { Select(d); from = x.GetPosition(cv); r0 = Widgets.Place(d, Defs, map); moved = false; e.CaptureMouse(); x.Handled = true; };
        e.MouseMove += (_, x) =>
        {
            if (!e.IsMouseCaptured) return;
            var v = x.GetPosition(cv) - from;
            if (!moved && v.Length < 4) return;
            if (!moved) { moved = dragging = true; if (!size) d.Auto = false; }      // déplacée à la main : elle n'est plus placée toute seule
            if (size) Resize(d, r0, r0.Width + v.X, r0.Height + v.Y); else Move(d, r0.X + v.X, r0.Y + v.Y);
            Layout();
        };
        e.LostMouseCapture += (_, _) => { if (!dragging) return; dragging = false; Layout(); };
        e.MouseLeftButtonUp += (_, _) => { if (!e.IsMouseCaptured) return; e.ReleaseMouseCapture(); if (moved) Widgets.Save(); };
    }

    static double Round(double v, double cell) => Math.Round(v / cell) * cell;
    static double Fit(double len, double min, double cell) => Math.Max(Math.Ceiling(min / cell - .001) * cell, Round(len, cell));
    void Move(WidgetDef d, double x, double y)
    {
        var a = Widgets.Area;
        if (cfg.WidgetGrid)      // la taille aussi tombe juste : les quatre bords sont sur des lignes
        {
            var c = Cell;
            d.W = Fit(d.W, d.Type == "bars" ? MinH : MinW, c.Width); d.H = Fit(d.H, MinH, c.Height);
            x = a.X + Round(x - a.X, c.Width); y = a.Y + Round(y - a.Y, c.Height);
        }
        var r = Widgets.Clamp(new Rect(x, y, d.W, d.H));
        d.X = r.X; d.Y = r.Y;
    }
    void Resize(WidgetDef d, Rect r0, double w, double h)
    {
        var a = Widgets.Area;
        if (cfg.WidgetGrid) { var c = Cell; w = a.X + Round(r0.X + w - a.X, c.Width) - r0.X; h = a.Y + Round(r0.Y + h - a.Y, c.Height) - r0.Y; }
        w = Math.Clamp(w, d.Type == "bars" ? MinH : MinW, a.Right - r0.X); h = Math.Clamp(h, MinH, a.Bottom - r0.Y);
        if (d is { Type: "clock", Style: 1 }) w = h = Math.Min(w, h);
        d.X = r0.X; d.Y = r0.Y; d.W = w; d.H = h;
    }
    /// <summary>L'horloge automatique reste où elle est quand on reprend la main.</summary>
    void Fix(WidgetDef d) { var r = Widgets.Place(d, Defs, map); d.X = r.X; d.Y = r.Y; }

    void Select(WidgetDef? d) { if (sel == d) return; sel = d; more = false; Layout(); }

    /// <summary>Place et repeint chaque widget, et la ligne de réglages du widget choisi.</summary>
    void Layout()
    {
        var theme = Theme.From(Theme.SettingsLook(cfg)); var defs = Defs;
        foreach (var (d, view, host, frame) in items)
        {
            var r = Widgets.Place(d, defs, map);
            Canvas.SetLeft(host, r.X); Canvas.SetTop(host, r.Y); host.Width = r.Width; host.Height = r.Height;
            view.Paint(theme, map?.Mean(r) ?? 0, r);
            var vis = d == sel ? Visibility.Visible : Visibility.Hidden;
            frame.Visibility = host.Children[2].Visibility = vis;
            if (host.Children.Count > 3 && host.Children[3] is Border { Child: StackPanel { Children: [_, TextBlock name, ..] } } chip)
            {
                chip.Visibility = dragging ? Visibility.Hidden : vis;      // rien par-dessus les autres widgets pendant qu'on déplace
                name.Text = L.T(Widgets.Styles[d.Type][Math.Clamp(d.Style, 0, Widgets.Styles[d.Type].Length - 1)].Name);
                double cx = r.X + r.Width / 2, dx = Math.Clamp(cx, 190, Width - 190) - cx;      // près d'un bord : décalée pour rester entière
                chip.Margin = r.Y - Widgets.Area.Y >= 56 ? new Thickness(-200 + dx, -54, -200 - dx, 0) : r.Bottom + 60 < Widgets.Area.Bottom ? new Thickness(-200 + dx, r.Height + 14, -200 - dx, -56)
                    : new Thickness(-200 + dx, 14, -200 - dx, 0);      // au-dessus ; en haut de l'écran : en dessous ; sur toute la hauteur : dedans
            }
            Panel.SetZIndex(host, -(int)(r.Width * r.Height));      // le plus petit devant : un grand widget n'empêche jamais d'en prendre un autre
        }
        bool clock = sel?.Type == "clock";
        hint.Text = sel != null ? L.T(Widgets.Types.First(k => k.Id == sel.Type).Name) : items.Count == 0 ? L.T("Choisis un widget ci-dessous pour l'ajouter") : "";
        optBox.Visibility = items.Count == 0 || sel != null && more && !dragging ? Visibility.Visible : Visibility.Collapsed;
        bool top = sel != null && sel.Y + sel.H / 2 > Widgets.Area.Y + Widgets.Area.Height / 2;      // du côté opposé au widget choisi
        optBox.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom; optBox.Margin = new Thickness(0, top ? 40 : 0, 0, top ? 0 : 108);
        autoBox.Visibility = clock ? Visibility.Visible : Visibility.Collapsed;
        filling = true;
        if (clock) auto.IsChecked = sel!.Auto;
        ShowOwn();
        filling = false;
    }

    void OnKey(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !presets.IsDropDownOpen && !oPal.IsDropDownOpen && !oFont.IsDropDownOpen) { Close(); e.Handled = true; return; }
        if (sel == null || Keyboard.FocusedElement is ComboBox or ComboBoxItem or Slider) return;
        if (e.Key == Key.Delete) { Toggle(Widgets.Types.First(k => k.Id == sel.Type)); e.Handled = true; return; }
        var (dx, dy) = e.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
        if (dx == 0 && dy == 0) return;
        if (sel.Auto) { Fix(sel); sel.Auto = false; }
        var n = cfg.WidgetGrid ? Cell : new Size(4, 4);
        Move(sel, sel.X + dx * n.Width, sel.Y + dy * n.Height); Widgets.Save(); Layout(); e.Handled = true;
    }
}
