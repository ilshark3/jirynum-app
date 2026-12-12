using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WallSwitch;

/// <summary>Vraie page d'application : raccourcis, dossier local, rotation, sources en ligne.</summary>
class MainWindow : Window
{
    static readonly string[] Pages = { "Général", "Fonds d'écran", "Rotation", "Sources en ligne" };
    static readonly int[] Intervals = { 5, 10, 15, 30, 60, 120, 240, 720, 1440 };
    static readonly int[] CacheSizes = { 100, 250, 500, 1000, 2000, 5000 };

    readonly Config cfg;
    readonly HotkeyHost hotkeys;
    readonly Rotation rot;
    readonly ComboBox theme = Combo();
    readonly TextBox weFolder = new();
    readonly TextBlock weInfo = new() { TextWrapping = TextWrapping.Wrap, Opacity = .8, Margin = new Thickness(0, 8, 0, 0) };
    readonly ComboBox blur = Combo();
    readonly TextBox folder = new();
    readonly CheckBox startup = Switch(), accent = Switch();
    readonly ComboBox style = Combo();
    readonly ComboBox fit = Combo();
    readonly TextBlock info = new();
    readonly TextBlock msg = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
    readonly Dictionary<string, TextBox> keys = new();
    readonly ContentControl host = new() { Margin = new Thickness(8, 6, 0, 0) };
    readonly Dictionary<string, UIElement> pages = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    int infoVer;

    // Rotation
    readonly CheckBox rotOn = Switch(), rotShuffle = Switch(), rotPerScreen = Switch(), dayNight = Switch();
    readonly ComboBox rotEvery = Combo(), rotSrc = Combo(), minRes = Combo(), orient = Combo(), cacheMax = Combo();
    readonly TextBox dayFolder = new(), nightFolder = new();
    readonly TextBox dayStart = new() { Width = 70, TextAlignment = TextAlignment.Center }, nightStart = new() { Width = 70, TextAlignment = TextAlignment.Center };

    // Cache, doublons
    readonly TextBlock cacheInfo = new();
    readonly TextBlock dupInfo = new() { TextWrapping = TextWrapping.Wrap };
    readonly Button dupDelete = new() { Content = "Mettre les doublons à la corbeille", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    List<List<string>>? dups;
    CancellationTokenSource? dupCts;

    // ---------- Briques d'interface, façon « Paramètres » de Windows 11 (couleurs du thème Fluent de WPF) ----------
    const string Icons = "Segoe Fluent Icons, Segoe MDL2 Assets";

    static ComboBox Combo() => new() { MinWidth = 220 };
    static Button Btn(string t, Thickness? m = null) => new() { Content = t, Margin = m ?? new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 5, 14, 5) };
    static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(20, 0, 28, 20) };
    static T Res<T>(T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }
    static TextBlock Secondary(string t) => Res(new TextBlock { Text = t, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }, TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
    static TextBlock H(string t) => new() { Text = t, FontSize = 28, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 18) };

    // Interrupteur (case à cocher redessinée) : piste arrondie, pastille qui glisse, couleur d'accent quand il est activé
    static readonly string SwitchXaml =
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
        "<Grid Background='Transparent' Width='40' Height='20'>" +
        "<Border x:Name='track' CornerRadius='10' BorderThickness='1' Background='{DynamicResource ControlAltFillColorSecondaryBrush}' BorderBrush='{DynamicResource ControlStrongStrokeColorDefaultBrush}'/>" +
        "<Ellipse x:Name='knob' Width='12' Height='12' HorizontalAlignment='Left' Margin='4,0,0,0' Fill='{DynamicResource TextFillColorSecondaryBrush}'/></Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='knob' Property='Width' Value='14'/><Setter TargetName='knob' Property='Height' Value='14'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='track' Property='Background' Value='{DynamicResource AccentFillColorDefaultBrush}'/>" +
        "<Setter TargetName='track' Property='BorderBrush' Value='{DynamicResource AccentFillColorDefaultBrush}'/><Setter TargetName='knob' Property='Fill' Value='{DynamicResource TextOnAccentFillColorPrimaryBrush}'/>" +
        "<Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/><Setter TargetName='knob' Property='Margin' Value='0,0,4,0'/></Trigger>" +
        "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.4'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";
    static ControlTemplate? switchTpl;
    static CheckBox Switch() => new() { Template = switchTpl ??= (ControlTemplate)System.Windows.Markup.XamlReader.Parse(SwitchXaml), Cursor = Cursors.Hand, MinWidth = 0, MinHeight = 0, Width = 40, Height = 20, Padding = new Thickness(0) };

    /// <summary>Ligne de réglage : titre + description à gauche, contrôle à droite (ou en dessous pour les champs larges).
    /// La description peut être un texte fixe ou un TextBlock mis à jour par l'application.</summary>
    static UIElement Row(string title, object? desc, UIElement? ctrl, bool below = false)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        if (desc is string s) text.Children.Add(Secondary(s));
        else if (desc is TextBlock tb) { tb.FontSize = 12; tb.TextWrapping = TextWrapping.Wrap; tb.Margin = new Thickness(0, 2, 0, 0); tb.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush"); text.Children.Add(tb); }
        var g = new Grid { Margin = new Thickness(16, 12, 16, 12), MinHeight = 40 };
        g.Children.Add(text);
        if (ctrl == null) return g;
        var fe = (FrameworkElement)ctrl;
        if (below)
        {
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());
            fe.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(fe, 1);
        }
        else
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fe.Margin = new Thickness(24, 0, 0, 0); fe.VerticalAlignment = VerticalAlignment.Center; fe.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(fe, 1);
        }
        g.Children.Add(fe);
        return g;
    }

    /// <summary>Carte regroupant plusieurs lignes, séparées par un trait fin, avec un titre de section au-dessus.</summary>
    static UIElement Group(string? header, params UIElement[] rows)
    {
        var sp = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) sp.Children.Add(Res(new Border { Height = 1 }, Border.BackgroundProperty, "DividerStrokeColorDefaultBrush"));
            sp.Children.Add(rows[i]);
        }
        var card = new Border { BorderThickness = new Thickness(1), Child = sp };
        card.SetResourceReference(Border.CornerRadiusProperty, "WsCardRadius");      // suit le thème choisi
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
        if (header != null) outer.Children.Add(new TextBlock { Text = header, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 0, 8) });
        outer.Children.Add(card);
        return outer;
    }

    /// <summary>Texte d'aide en bas d'une carte.</summary>
    static UIElement Note(string t) { var tb = Secondary(t); tb.Margin = new Thickness(16, 10, 16, 12); return tb; }

    public MainWindow(Config c, HotkeyHost h, Rotation r, string page)
    {
        cfg = c; hotkeys = h; rot = r;
        ApplyTheme(c.Theme);
        UseAccent(Theme.AccentColor());
        Title = "WallSwitch"; Width = 1000; Height = 720; MinWidth = 760; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        folder.Text = c.Folder; weFolder.Text = c.WeFolder;
        startup.IsChecked = c.Startup; accent.IsChecked = c.Accent;
        style.ItemsSource = Overlay.StyleNames;
        style.SelectedIndex = Math.Clamp(c.Style, 0, Overlay.Styles.Length - 1);
        blur.ItemsSource = new[] { "Désactivé", "Léger", "Moyen", "Fort" };
        blur.SelectedIndex = Math.Clamp(c.Blur, 0, 3);
        theme.ItemsSource = Theme.Names;
        theme.SelectedIndex = Math.Clamp(c.Theme, 0, Theme.Names.Length - 1);
        theme.SelectionChanged += (_, _) => ApplyTheme(theme.SelectedIndex);      // aperçu immédiat dans cette fenêtre
        fit.ItemsSource = Walls.FitNames;
        fit.SelectedIndex = Math.Clamp(c.Fit, 0, Walls.Fits.Length - 1);
        rotOn.IsChecked = c.RotateOn; rotShuffle.IsChecked = c.RotateShuffle; rotPerScreen.IsChecked = c.RotatePerMonitor;
        rotEvery.ItemsSource = Intervals.Select(Every).ToArray();
        int ri = Array.IndexOf(Intervals, c.RotateMinutes);
        rotEvery.SelectedIndex = ri >= 0 ? ri : 3;
        rotSrc.ItemsSource = new[] { "Dossier de fonds d'écran", "Favoris" };
        rotSrc.SelectedIndex = Math.Clamp(c.RotateSource, 0, 1);
        dayNight.IsChecked = c.DayNightOn; dayFolder.Text = c.DayFolder; nightFolder.Text = c.NightFolder;
        dayStart.Text = c.DayStart; nightStart.Text = c.NightStart;
        minRes.ItemsSource = Core.Resolutions.Select(x => x.Name).ToArray();
        minRes.SelectedIndex = Math.Clamp(c.MinRes, 0, Core.Resolutions.Length - 1);
        orient.ItemsSource = Core.Orientations;
        orient.SelectedIndex = Math.Clamp(c.Orientation, 0, 2);
        cacheMax.ItemsSource = CacheSizes.Select(x => Walls.Mo(x * 1048576L)).ToArray();
        int ci = Array.IndexOf(CacheSizes, c.CacheMB);
        cacheMax.SelectedIndex = ci >= 0 ? ci : 2;

        // Le dossier n'est relu qu'une fois la frappe terminée, et hors du thread de l'interface
        debounce.Tick += (_, _) => { debounce.Stop(); RefreshInfo(); RefreshWe(); };
        folder.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
        weFolder.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
        Closed += (_, _) => { hotkeys.Resume(); dupCts?.Cancel(); debounce.Stop(); };

        pages[Pages[0]] = Scroll(GeneralPage());
        pages[Pages[1]] = Scroll(FolderPage());
        pages[Pages[2]] = Scroll(RotationPage());
        pages[Pages[3]] = Scroll(SourcesPage());

        // Menu de gauche : une icône Fluent + le nom de la page
        var nav = new ListBox { BorderThickness = new Thickness(0), Margin = new Thickness(6, 4, 6, 8), Background = null };
        string[] glyphs = { "", "", "", "" };     // engrenage, image, rotation, globe
        for (int i = 0; i < Pages.Length; i++)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal };
            item.Children.Add(new TextBlock { Text = glyphs[i], FontFamily = new FontFamily(Icons), FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
            item.Children.Add(new TextBlock { Text = Pages[i], FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            nav.Items.Add(new ListBoxItem { Content = item, Tag = Pages[i], Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 1, 0, 1) });
        }
        nav.SelectionChanged += (_, _) => { if (nav.SelectedItem is ListBoxItem li) host.Content = pages[(string)li.Tag]; };

        // En-tête : petite tuile aux couleurs d'accent + nom de l'application
        var logo = Res(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 12, 0),
            Child = Res(new TextBlock { Text = "", FontFamily = new FontFamily(Icons), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush") },
            Border.BackgroundProperty, "AccentFillColorDefaultBrush");
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 20, 20, 14) };
        title.Children.Add(logo);
        title.Children.Add(new TextBlock { Text = "WallSwitch", FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var left = new DockPanel { Width = 250 };
        DockPanel.SetDock(title, Dock.Top);
        left.Children.Add(title); left.Children.Add(nav);

        // Pied de page : bouton d'accent « Enregistrer » + message de résultat
        var save = new Button { Content = "Enregistrer", Padding = new Thickness(24, 6, 24, 6), MinWidth = 130 };
        save.SetResourceReference(StyleProperty, "AccentButtonStyle");
        save.Click += (_, _) => Save();
        var footerRow = new DockPanel { Margin = new Thickness(28, 12, 28, 14) };
        DockPanel.SetDock(save, Dock.Left);
        footerRow.Children.Add(save); footerRow.Children.Add(msg);
        var footer = Res(new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = footerRow }, Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        var right = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        right.Children.Add(footer); right.Children.Add(host);

        var root = new DockPanel();
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left); root.Children.Add(right);
        Content = root;

        nav.SelectedIndex = Math.Max(0, Array.IndexOf(Pages, page));
        RefreshInfo(); RefreshWe(); RefreshCache();
    }

    // Le thème Fluent de WPF ne suit pas toujours la couleur d'accent (WallSwitch la change d'après le fond d'écran) :
    // on impose celle de Windows, lue dans le registre, à tous les éléments « accent » de la fenêtre.
    void UseAccent(Color a)
    {
        bool light = 0.299 * a.R + 0.587 * a.G + 0.114 * a.B > 165;           // accent clair : texte noir dessus
        var on = new SolidColorBrush(light ? Colors.Black : Colors.White);
        var fill = new SolidColorBrush(a);
        var hover = new SolidColorBrush(Color.FromArgb(230, a.R, a.G, a.B));
        var press = new SolidColorBrush(Color.FromArgb(200, a.R, a.G, a.B));
        foreach (var k in new[] { "AccentFillColorDefaultBrush", "AccentButtonBackground", "AccentButtonBorderBrush", "AccentTextFillColorPrimaryBrush" }) Resources[k] = fill;
        foreach (var k in new[] { "AccentFillColorSecondaryBrush", "AccentButtonBackgroundPointerOver", "AccentButtonBorderBrushPointerOver" }) Resources[k] = hover;
        foreach (var k in new[] { "AccentFillColorTertiaryBrush", "AccentButtonBackgroundPressed", "AccentButtonBorderBrushPressed" }) Resources[k] = press;
        foreach (var k in new[] { "TextOnAccentFillColorPrimaryBrush", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" }) Resources[k] = on;
        Resources["AccentControlElevationBorderBrush"] = Brushes.Transparent;
    }

    // Couleurs et arrondis du thème graphique (Theme.cs, comme la galerie) imposés aux éléments Fluent de la fenêtre.
    // « Windows (auto) » garde le style Fluent d'origine.
    static readonly string[] Palette = { "CardBackgroundFillColorDefaultBrush", "CardStrokeColorDefaultBrush", "DividerStrokeColorDefaultBrush", "ControlStrokeColorDefaultBrush",
        "ControlFillColorDefaultBrush", "ControlFillColorSecondaryBrush", "ControlFillColorTertiaryBrush", "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush" };
    void ApplyTheme(int i)
    {
        var t = Theme.Resolve(new Config { Theme = i });
        ThemeMode = i == 0 ? ThemeMode.System : t.Dark ? ThemeMode.Dark : ThemeMode.Light;
        Resources["WsCardRadius"] = new CornerRadius(i == 0 ? 8 : Math.Min(t.Radius, 12));
        if (i == 0) { foreach (var k in Palette) Resources.Remove(k); ClearValue(BackgroundProperty); ClearValue(ForegroundProperty); return; }
        static SolidColorBrush B(Color c) => new(c);
        Background = B(Color.FromRgb(t.Panel.R, t.Panel.G, t.Panel.B));       // opaque : la fenêtre n'est pas transparente
        Foreground = B(t.Text);
        Resources["CardBackgroundFillColorDefaultBrush"] = Resources["ControlFillColorDefaultBrush"] = B(t.Field);
        Resources["ControlFillColorSecondaryBrush"] = B(t.FieldHover);
        Resources["ControlFillColorTertiaryBrush"] = B(t.FieldPress);
        Resources["CardStrokeColorDefaultBrush"] = Resources["DividerStrokeColorDefaultBrush"] = Resources["ControlStrokeColorDefaultBrush"] = B(t.Border);
        Resources["TextFillColorPrimaryBrush"] = B(t.Text);
        Resources["TextFillColorSecondaryBrush"] = B(Color.FromArgb(170, t.Text.R, t.Text.G, t.Text.B));
    }

    static string Every(int m) => m < 60 ? $"Toutes les {m} minutes" : m == 60 ? "Toutes les heures" : m < 1440 ? $"Toutes les {m / 60} heures" : "Une fois par jour";

    // ---------- Raccourcis ----------
    /// <summary>Champ de saisie d'un raccourci global. Les raccourcis optionnels se désactivent avec Suppr ou Retour arrière.</summary>
    UIElement HotkeyField(int id, Func<string> get, Action<string> set, bool optional)
    {
        var tb = new TextBox { IsReadOnly = true, Text = get() == "" ? "(désactivé)" : get(), Width = 220, TextAlignment = TextAlignment.Center, Cursor = Cursors.Hand };
        tb.GotKeyboardFocus += (_, _) => { hotkeys.Suspend(); tb.Text = "Appuie sur la combinaison…"; };
        tb.LostKeyboardFocus += (_, _) => { hotkeys.Resume(); tb.Text = get() == "" ? "(désactivé)" : get(); };
        tb.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            var m = Keyboard.Modifiers;
            if (k == Key.Escape && m == ModifierKeys.None) { Keyboard.ClearFocus(); return; }
            if (optional && k is Key.Delete or Key.Back && m == ModifierKeys.None)
            {
                hotkeys.Register(id, ""); set(""); cfg.Save();
                msg.Text = "✓ Raccourci désactivé"; Keyboard.ClearFocus(); return;
            }
            if (m == ModifierKeys.None) { msg.Text = "⚠ Ajoute Ctrl, Alt, Maj ou Win à la touche."; return; }
            var parts = new List<string>();
            if (m.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (m.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (m.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (m.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(k.ToString());
            var combo = string.Join("+", parts);
            var others = new[] { cfg.Hotkey, cfg.HotkeyNext, cfg.HotkeyPrev }.Where(x => x != get());
            if (others.Contains(combo, StringComparer.OrdinalIgnoreCase)) { msg.Text = "⚠ " + combo + " est déjà utilisé par un autre raccourci de WallSwitch."; return; }
            if (hotkeys.Register(id, combo))
            {
                set(combo); cfg.Save();
                msg.Text = "✓ Raccourci enregistré : " + combo;
                Keyboard.ClearFocus();
            }
            else msg.Text = "⚠ " + combo + " est invalide ou déjà utilisé par une autre application.";
        };
        return tb;
    }

    UIElement GeneralPage()
    {
        var sp = new StackPanel();
        sp.Children.Add(H("Général"));
        sp.Children.Add(Group("Raccourcis clavier",
            Row("Ouvrir la galerie", null, HotkeyField(HotkeyHost.Gallery, () => cfg.Hotkey, v => cfg.Hotkey = v, false)),
            Row("Fond suivant", "Sans ouvrir la galerie", HotkeyField(HotkeyHost.Next, () => cfg.HotkeyNext, v => cfg.HotkeyNext = v, true)),
            Row("Fond précédent", "Remonte l'historique", HotkeyField(HotkeyHost.Prev, () => cfg.HotkeyPrev, v => cfg.HotkeyPrev = v, true)),
            Note("Clique dans un champ, puis appuie sur la combinaison (avec Ctrl, Alt, Maj ou Win). Elle est appliquée tout de suite ; Échap annule, Suppr désactive (suivant / précédent).")));

        sp.Children.Add(Group("Apparence",
            Row("Thème graphique", "Change cette fenêtre tout de suite ; la galerie à sa prochaine ouverture", theme),
            Row("Style de galerie", "Dans la galerie, la touche Tab change aussi de style", style),
            Row("Flou de l'arrière-plan", "Derrière la galerie, à son ouverture", blur),
            Row("Adapter la couleur d'accent", "La couleur d'accent de Windows suit le fond d'écran choisi", accent)));

        sp.Children.Add(Group("Système",
            Row("Lancer WallSwitch au démarrage de Windows", null, startup)));

        var clear = Btn("Vider le cache");
        clear.Click += async (_, _) =>
        {
            clear.IsEnabled = false;
            var keep = Library.Protected();
            var (n, b) = await Task.Run(() => Walls.TrimCache(0, keep));
            msg.Text = $"✓ Cache vidé : {n} fichier(s), {Walls.Mo(b)} libérés (favoris et derniers fonds gardés)";
            clear.IsEnabled = true;
            RefreshCache();
        };
        var log = Btn("Ouvrir le journal");
        log.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true })?.Dispose(); } catch { msg.Text = "Aucun journal pour l'instant."; } };
        sp.Children.Add(Group("Stockage",
            Row("Taille maximale du cache", "Miniatures, images téléchargées, conversions", cacheMax),
            Row("Vider le cache", cacheInfo, clear),
            Row("Journal de diagnostic", "Erreurs et événements notés par WallSwitch", log)));
        return sp;
    }

    /// <summary>Ligne « champ + Parcourir… » pour choisir un dossier.</summary>
    DockPanel FolderRow(TextBox tb, string title, params Button[] extra)
    {
        var browse = Btn("Parcourir…");
        browse.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = title };
            if (Directory.Exists(tb.Text)) d.InitialDirectory = tb.Text;
            if (d.ShowDialog(this) == true) tb.Text = d.FolderName;
        };
        var row = new DockPanel();
        foreach (var b in extra) { DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse); row.Children.Add(tb);
        return row;
    }

    UIElement FolderPage()
    {
        var sp = new StackPanel();
        sp.Children.Add(H("Fonds d'écran"));
        var openF = Btn("Ouvrir");
        openF.Click += (_, _) => Core.OpenFolder(folder.Text.Trim());
        var packs = Btn("Parcourir les collections…");
        packs.Click += (_, _) => { Core.EnsureFolder(cfg); new PackWindow(cfg).Show(); };      // utilise le dossier enregistré
        sp.Children.Add(Group("Dossier local",
            Row("Dossier de fonds d'écran", info, FolderRow(folder, "Dossier de fonds d'écran", openF), below: true),
            Row("Collections GitHub", "Télécharge des packs de fonds d'écran dans ce dossier", packs),
            Note("Dossier par défaut : " + Core.DefaultFolder + " (créé automatiquement). Dépose-y tes images (jpg, png, bmp, webp). Clique sur « Enregistrer » après un changement.")));

        sp.Children.Add(Group("Affichage",
            Row("Ajustement de l'image à l'écran", "« Remplir » couvre tout l'écran (bords recadrés) ; « Ajuster » montre l'image entière ; « Étendre » répartit une seule image sur tous les écrans.", fit)));

        var scan = Btn("Rechercher");
        scan.Click += async (_, _) => await ScanDuplicates(scan);
        dupDelete.Click += async (_, _) => await DeleteDuplicates();
        var results = new StackPanel();
        results.Children.Add(Row("Doublons", "Cherche les images identiques (même contenu, même si le nom diffère). Un exemplaire de chaque image est toujours gardé.", scan));
        var res = new StackPanel { Margin = new Thickness(16, 0, 16, 0) };
        res.Children.Add(dupInfo); res.Children.Add(dupDelete);
        dupInfo.Margin = new Thickness(0, 0, 0, 12); dupDelete.Margin = new Thickness(0, 0, 0, 14);
        dupInfo.Visibility = Visibility.Collapsed;      // affiché après la première analyse
        results.Children.Add(res);
        sp.Children.Add(Group("Nettoyage", results));
        return sp;
    }

    async Task ScanDuplicates(Button scan)
    {
        dupCts?.Cancel();
        var ct = (dupCts = new CancellationTokenSource()).Token;
        var f = folder.Text.Trim();
        scan.IsEnabled = false; dupDelete.Visibility = Visibility.Collapsed; dups = null;
        dupInfo.Text = "Analyse…"; dupInfo.Visibility = Visibility.Visible;
        try
        {
            var groups = await Task.Run(() => Walls.Duplicates(f, (d, t) => Dispatcher.BeginInvoke(() => { if (!ct.IsCancellationRequested) dupInfo.Text = $"Analyse… {d} / {t}"; }), ct), ct);
            int n = groups.Sum(g => g.Count - 1);
            long bytes = groups.Sum(g => g.Skip(1).Sum(p => { try { return new FileInfo(p).Length; } catch { return 0L; } }));
            dups = groups;
            dupInfo.Text = n == 0 ? "✓ Aucun doublon." : $"{n} doublon(s) dans {groups.Count} groupe(s), {Walls.Mo(bytes)}.\nExemple : {Path.GetFileName(groups[0][1])} = {Path.GetFileName(groups[0][0])}";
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
        if (MessageBox.Show(this, $"Mettre {files.Count} doublon(s) à la corbeille ?\nUn exemplaire de chaque image est gardé.", "WallSwitch", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        dupDelete.IsEnabled = false;
        bool ok = await Task.Run(() => Walls.Recycle(files));
        foreach (var f in files) Library.Forget(f);
        dupDelete.IsEnabled = true; dupDelete.Visibility = Visibility.Collapsed; dups = null;
        dupInfo.Text = ok ? $"✓ {files.Count} doublon(s) mis à la corbeille." : "⚠ Certains fichiers n'ont pas pu être supprimés (utilisés par une autre application ?).";
        RefreshInfo();
    }

    UIElement RotationPage()
    {
        var sp = new StackPanel();
        sp.Children.Add(H("Rotation"));
        int screens = Walls.Monitors().Count;
        if (screens < 2) rotPerScreen.IsEnabled = false;
        var now = Btn("Fond suivant");
        now.Click += async (_, _) => { Save(); await rot.Next(); };
        sp.Children.Add(Group("Rotation automatique",
            Row("Changer de fond d'écran automatiquement", null, rotOn),
            Row("Fréquence", null, rotEvery),
            Row("Images utilisées", "Favoris : dans la galerie, Ctrl+D ajoute ou retire le fond sélectionné", rotSrc),
            Row("Ordre aléatoire", "Chaque image passe une fois avant de revenir", rotShuffle),
            Row("Une image différente sur chaque écran", screens < 2 ? "Un seul écran détecté" : null, rotPerScreen),
            Row("Changer de fond maintenant", "Le menu de l'icône WallSwitch (zone de notification) permet aussi de passer au fond suivant / précédent et de suspendre la rotation", now)));

        var times = new StackPanel { Orientation = Orientation.Horizontal };
        times.Children.Add(new TextBlock { Text = "Jour", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        times.Children.Add(dayStart);
        times.Children.Add(new TextBlock { Text = "Nuit", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) });
        times.Children.Add(nightStart);
        sp.Children.Add(Group("Jour et nuit",
            Row("Fonds différents le jour et la nuit", "Un dossier pour la journée, un autre pour la nuit ; le fond change tout seul au passage de l'un à l'autre. Avec la rotation, les images sont tirées de ces dossiers.", dayNight),
            Row("Dossier du jour", "Vide = dossier de fonds principal", FolderRow(dayFolder, "Fonds d'écran du jour"), below: true),
            Row("Dossier de la nuit", "Vide = dossier de fonds principal", FolderRow(nightFolder, "Fonds d'écran de la nuit"), below: true),
            Row("Horaires", "Format HH:MM, par exemple 07:00 et 20:30", times)));
        return sp;
    }

    UIElement SourcesPage()
    {
        var sp = new StackPanel();
        sp.Children.Add(H("Sources en ligne"));

        sp.Children.Add(Group("Filtres",
            Row("Résolution minimale", null, minRes),
            Row("Orientation", null, orient),
            Note("S'appliquent à Wallhaven, Pexels et Unsplash. Dans la galerie, le bouton « Couleur » filtre aussi par teinte dominante.")));

        var weStore = Btn("Ouvrir la boutique");
        weStore.Click += (_, _) => { try { Core.OpenStore(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
        sp.Children.Add(Group("Wallpaper Engine",
            Row("Fonds installés", "Ils apparaissent tous dans la galerie. Les vidéos sont lues par WallSwitch lui-même ; les scènes, pages web et applications sont affichées par Wallpaper Engine (lancé automatiquement). Choisir une image d'une autre source ferme Wallpaper Engine.", weStore),
            Row("Dossier de Wallpaper Engine", weInfo, FolderRow(weFolder, "Dossier de Wallpaper Engine (contient wallpaper64.exe)"), below: true),
            Note("Détection automatique : le dossier n'est utile que si elle échoue.")));

        var rows = new List<UIElement>();
        foreach (var s in Core.Sources)
        {
            var tb = new TextBox { Text = cfg.GetKey(s.Name) };
            keys[s.Name] = tb;
            var get = Btn("Obtenir une clé");
            get.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(s.Url) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
            var row = new DockPanel();
            DockPanel.SetDock(get, Dock.Right);
            row.Children.Add(get); row.Children.Add(tb);
            rows.Add(Row(s.Name, s.Desc, row, below: true));
        }
        rows.Add(Note("Colle une clé API pour activer une source : elle apparaîtra ensuite dans le bouton « Source » de la galerie. Les clés sont chiffrées pour ton compte Windows."));
        sp.Children.Add(Group("Clés API", rows.ToArray()));
        return sp;
    }

    async void RefreshWe()
    {
        var wf = weFolder.Text.Trim();
        var f = await Task.Run(() => Core.FindWE(new Config { WeFolder = wf }));
        if (wf != weFolder.Text.Trim()) return;      // saisie modifiée entre-temps
        weInfo.Text = f == null ? "Aucun fond trouvé. Installe des fonds via le Workshop Steam, ou indique le dossier de Wallpaper Engine (celui qui contient wallpaper64.exe)."
                    : f.Value.Exe == null ? "✓ Fonds du Workshop trouvés. Wallpaper Engine est absent : seuls les fonds vidéo seront lus."
                    : "✓ Détecté : " + Path.GetDirectoryName(f.Value.Exe);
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

    void Save()
    {
        static bool Time(string s) => TimeSpan.TryParse(s, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1);
        if (!Time(dayStart.Text.Trim()) || !Time(nightStart.Text.Trim())) { msg.Text = "⚠ Heures jour / nuit invalides : utilise le format HH:MM (ex. 07:00)."; return; }

        cfg.Folder = folder.Text.Trim(); cfg.Blur = Math.Max(0, blur.SelectedIndex); cfg.Theme = Math.Max(0, theme.SelectedIndex); cfg.WeFolder = weFolder.Text.Trim();
        cfg.Style = Math.Max(0, style.SelectedIndex);
        cfg.Accent = accent.IsChecked == true; cfg.Startup = startup.IsChecked == true;
        cfg.Fit = Math.Max(0, fit.SelectedIndex);
        cfg.RotateOn = rotOn.IsChecked == true; cfg.RotateShuffle = rotShuffle.IsChecked == true; cfg.RotatePerMonitor = rotPerScreen.IsChecked == true;
        cfg.RotateMinutes = Intervals[Math.Max(0, rotEvery.SelectedIndex)]; cfg.RotateSource = Math.Max(0, rotSrc.SelectedIndex);
        cfg.DayNightOn = dayNight.IsChecked == true; cfg.DayFolder = dayFolder.Text.Trim(); cfg.NightFolder = nightFolder.Text.Trim();
        cfg.DayStart = dayStart.Text.Trim(); cfg.NightStart = nightStart.Text.Trim();
        cfg.MinRes = Math.Max(0, minRes.SelectedIndex); cfg.Orientation = Math.Max(0, orient.SelectedIndex);
        cfg.CacheMB = CacheSizes[Math.Max(0, cacheMax.SelectedIndex)];
        foreach (var (name, tb) in keys) cfg.SetKey(name, tb.Text.Trim());
        Core.EnsureFolder(cfg); folder.Text = cfg.Folder;      // champ vide = retour au dossier par défaut
        cfg.FirstRunDone = true;
        try { cfg.Save(); }
        catch (Exception ex) { Log.Ex("Enregistrement", ex); msg.Text = "⚠ Enregistrement impossible : " + ex.Message; return; }
        try { Core.SetStartup(cfg.Startup); } catch (Exception ex) { Log.Ex("Démarrage automatique", ex); }
        rot.Restart();
        msg.Text = "✓ Enregistré";
        RefreshInfo();
    }
}
