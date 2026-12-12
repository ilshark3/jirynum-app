using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace WallSwitch;

/// <summary>Vraie page d'application : raccourci, dossier local, clés API.</summary>
class MainWindow : Window
{
    static readonly string[] Pages = { "Général", "Fonds d'écran", "Sources en ligne" };

    readonly Config cfg;
    readonly HotkeyHost hotkeys;
    readonly ComboBox theme = new() { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 220 };
    readonly TextBox weFolder = new();
    readonly TextBlock weInfo = new() { TextWrapping = TextWrapping.Wrap, Opacity = .8, Margin = new Thickness(0, 8, 0, 0) };
    readonly ComboBox blur = new() { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 220 };
    readonly TextBox hk = new() { IsReadOnly = true };
    readonly TextBox folder = new();
    readonly CheckBox startup = new() { Content = "Lancer WallSwitch au démarrage de Windows", Margin = new Thickness(0, 16, 0, 0) };
    readonly CheckBox accent = new() { Content = "Adapter la couleur d'accent Windows au fond d'écran", Margin = new Thickness(0, 8, 0, 0) };
    readonly ComboBox style = new() { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 220 };
    readonly TextBlock info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    readonly TextBlock msg = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    readonly Dictionary<string, TextBox> keys = new();
    readonly ContentControl host = new() { Margin = new Thickness(28, 22, 28, 10) };
    readonly Dictionary<string, UIElement> pages = new();

    static TextBlock H(string t) => new() { Text = t, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
    static TextBlock L(string t) => new() { Text = t, Margin = new Thickness(0, 16, 0, 5), Opacity = .85, TextWrapping = TextWrapping.Wrap };
    static TextBlock Hint(string t) => new() { Text = t, Opacity = .6, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap };

    public MainWindow(Config c, HotkeyHost h, string page)
    {
        cfg = c; hotkeys = h;
        ThemeMode = c.Theme == 0 ? ThemeMode.System : Theme.Resolve(c).Dark ? ThemeMode.Dark : ThemeMode.Light;                      // thème Windows clair/sombre (Fluent)
        Title = "WallSwitch"; Width = 880; Height = 620; MinWidth = 720; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        hk.Text = c.Hotkey; folder.Text = c.Folder; weFolder.Text = c.WeFolder;
        weFolder.TextChanged += (_, _) => RefreshWe();
        startup.IsChecked = c.Startup; accent.IsChecked = c.Accent;
        style.ItemsSource = Overlay.StyleNames;
        style.SelectedIndex = Math.Clamp(c.Style, 0, Overlay.Styles.Length - 1);
        blur.ItemsSource = new[] { "Désactivé", "Léger", "Moyen", "Fort" };
        blur.SelectedIndex = Math.Clamp(c.Blur, 0, 3);
        theme.ItemsSource = Theme.Names;
        theme.SelectedIndex = Math.Clamp(c.Theme, 0, Theme.Names.Length - 1);
        hk.PreviewKeyDown += CaptureKey;
        hk.GotKeyboardFocus += (_, _) => { hotkeys.Suspend(); hk.Text = "Appuie sur la combinaison…"; };
        hk.LostKeyboardFocus += (_, _) => { hotkeys.Resume(); hk.Text = cfg.Hotkey; };
        Closed += (_, _) => hotkeys.Resume();
        folder.TextChanged += (_, _) => RefreshInfo();

        pages[Pages[0]] = GeneralPage();
        pages[Pages[1]] = FolderPage();
        pages[Pages[2]] = SourcesPage();

        var nav = new ListBox { BorderThickness = new Thickness(0), Margin = new Thickness(8), Background = null };
        foreach (var n in Pages) nav.Items.Add(new ListBoxItem { Content = n, Padding = new Thickness(12, 9, 12, 9), FontSize = 14 });
        nav.SelectionChanged += (_, _) => { if (nav.SelectedItem is ListBoxItem li) host.Content = pages[(string)li.Content]; };

        var title = new TextBlock { Text = "WallSwitch", FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(20, 18, 20, 8) };
        var left = new DockPanel { Width = 210 };
        DockPanel.SetDock(title, Dock.Top);
        left.Children.Add(title); left.Children.Add(nav);

        var save = new Button { Content = "Enregistrer", Padding = new Thickness(20, 6, 20, 6) };
        save.Click += (_, _) => Save();
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(28, 0, 28, 18) };
        footer.Children.Add(save); footer.Children.Add(msg);
        var right = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        right.Children.Add(footer); right.Children.Add(host);

        var root = new DockPanel();
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left); root.Children.Add(right);
        Content = root;

        nav.SelectedIndex = Math.Max(0, Array.IndexOf(Pages, page));
        RefreshInfo(); RefreshWe();
    }

    UIElement GeneralPage()
    {
        var sp = new StackPanel();
        sp.Children.Add(H("Général"));
        sp.Children.Add(L("Raccourci clavier pour ouvrir la galerie"));
        sp.Children.Add(hk);
        sp.Children.Add(Hint("Clique dans le champ, puis appuie sur la combinaison (avec Ctrl, Alt, Maj ou Win). Elle est appliquée tout de suite ; Échap annule."));
        sp.Children.Add(startup);
        sp.Children.Add(accent);
        sp.Children.Add(L("Style de galerie"));
        sp.Children.Add(style);
        sp.Children.Add(Hint("Dans la galerie, la touche Tab change aussi de style."));
        sp.Children.Add(L("Flou de l'arrière-plan à l'ouverture de la galerie"));
        sp.Children.Add(blur);
        sp.Children.Add(L("Thème graphique (appliqué à la prochaine ouverture de la galerie)"));
        sp.Children.Add(theme);
        var log = new Button { Content = "Ouvrir le journal de diagnostic", Margin = new Thickness(0, 22, 0, 0), Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left };
        log.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true }); } catch { msg.Text = "Aucun journal pour l'instant."; } };
        sp.Children.Add(log);
        return sp;
    }

    UIElement FolderPage()
    {
        var sp = new StackPanel();
        sp.Children.Add(H("Fonds d'écran locaux"));
        sp.Children.Add(L("Dossier contenant tes fonds d'écran"));
        var browse = new Button { Content = "Parcourir…", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 4, 14, 4) };
        browse.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = "Dossier de fonds d'écran" };
            if (Directory.Exists(folder.Text)) d.InitialDirectory = folder.Text;
            if (d.ShowDialog(this) == true) folder.Text = d.FolderName;
        };
        var row = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        var openF = new Button { Content = "Ouvrir le dossier", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 4, 14, 4) };
        openF.Click += (_, _) => Core.OpenFolder(folder.Text.Trim());
        DockPanel.SetDock(openF, Dock.Right);
        row.Children.Add(openF); row.Children.Add(browse); row.Children.Add(folder);
        sp.Children.Add(row);
        sp.Children.Add(info);
        var packs = new Button { Content = "Télécharger des collections de fonds d'écran (GitHub)…", Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left };
        packs.Click += (_, _) => { Core.EnsureFolder(cfg); new PackWindow(cfg).Show(); };      // utilise le dossier enregistré
        sp.Children.Add(packs);
        sp.Children.Add(Hint("Dossier par défaut : " + Core.DefaultFolder + " (créé automatiquement). Dépose-y tes images (jpg, png, bmp, webp). Clique sur « Enregistrer » après un changement."));
        return sp;
    }

    UIElement SourcesPage()
    {
        var sp = new StackPanel();
        sp.Children.Add(H("Sources en ligne"));
        sp.Children.Add(new TextBlock { Text = "Colle ici une clé API pour activer une source. Elle apparaîtra ensuite dans le bouton « Source » de la galerie.", TextWrapping = TextWrapping.Wrap, Opacity = .85 });
        var weBrowse = new Button { Content = "Parcourir…", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        weBrowse.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = "Dossier de Wallpaper Engine (contient wallpaper64.exe)" };
            if (d.ShowDialog(this) == true) weFolder.Text = d.FolderName;
        };
        var weRow = new DockPanel();
        DockPanel.SetDock(weBrowse, Dock.Right);
        weRow.Children.Add(weBrowse); weRow.Children.Add(weFolder);
        var weCard = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
        weCard.Children.Add(new TextBlock { Text = "Wallpaper Engine", FontSize = 16, FontWeight = FontWeights.SemiBold });
        weCard.Children.Add(new TextBlock { Text = "Tous tes fonds installés apparaissent dans la galerie. Les vidéos sont lues par WallSwitch lui-même ; les scènes, pages web et applications sont affichées par Wallpaper Engine (lancé automatiquement). Choisir une image d'une autre source ferme Wallpaper Engine. Détection automatique : le dossier ci-dessous n'est utile que si elle échoue.", Opacity = .7, Margin = new Thickness(0, 2, 0, 6), TextWrapping = TextWrapping.Wrap });
        var weStore = new Button { Content = "Ouvrir la boutique Wallpaper Engine", Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left };
        weStore.Click += (_, _) => { try { Core.OpenStore(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
        weCard.Children.Add(weRow); weCard.Children.Add(weInfo); weCard.Children.Add(weStore);
        sp.Children.Add(weCard);
        foreach (var s in Core.Sources)
        {
            var tb = new TextBox { Text = cfg.GetKey(s.Name) };
            keys[s.Name] = tb;
            var get = new Button { Content = "Obtenir une clé", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
            get.Click += (_, _) => Process.Start(new ProcessStartInfo(s.Url) { UseShellExecute = true });
            var row = new DockPanel();
            DockPanel.SetDock(get, Dock.Right);
            row.Children.Add(get); row.Children.Add(tb);
            var card = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
            card.Children.Add(new TextBlock { Text = s.Name, FontSize = 16, FontWeight = FontWeights.SemiBold });
            card.Children.Add(new TextBlock { Text = s.Desc, Opacity = .7, Margin = new Thickness(0, 2, 0, 6), TextWrapping = TextWrapping.Wrap });
            card.Children.Add(row);
            sp.Children.Add(card);
        }
        return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    void CaptureKey(object s, KeyEventArgs e)
    {
        e.Handled = true;
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var m = Keyboard.Modifiers;
        if (k == Key.Escape && m == ModifierKeys.None) { Keyboard.ClearFocus(); return; }
        if (m == ModifierKeys.None) { msg.Text = "⚠ Ajoute Ctrl, Alt, Maj ou Win à la touche."; return; }
        var parts = new List<string>();
        if (m.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (m.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (m.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (m.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(k.ToString());
        var combo = string.Join("+", parts);
        if (hotkeys.Register(combo))
        {
            cfg.Hotkey = combo; cfg.Save();
            msg.Text = "✓ Raccourci enregistré : " + combo;
            Keyboard.ClearFocus();
        }
        else msg.Text = "⚠ " + combo + " est invalide ou déjà utilisé par une autre application.";
    }

    void RefreshWe()
    {
        var f = Core.FindWE(new Config { WeFolder = weFolder.Text.Trim() });
        weInfo.Text = f == null ? "Aucun fond trouvé. Installe des fonds via le Workshop Steam, ou indique le dossier de Wallpaper Engine (celui qui contient wallpaper64.exe)."
                    : f.Value.Exe == null ? "✓ Fonds du Workshop trouvés. Wallpaper Engine est absent : seuls les fonds vidéo seront lus."
                    : "✓ Détecté : " + System.IO.Path.GetDirectoryName(f.Value.Exe);
    }

    void RefreshInfo()
    {
        var (code, n) = Core.FolderState(folder.Text.Trim());
        info.Text = code switch
        {
            1 => "Aucun dossier choisi. Clique sur « Parcourir… » pour en ajouter un.",
            2 => "Ce dossier est introuvable.",
            3 => "Ce dossier ne contient aucune image (jpg, png, bmp, webp).",
            _ => $"{n} fond(s) d'écran trouvé(s)."
        };
    }

    void Save()
    {
        cfg.Folder = folder.Text.Trim(); cfg.Blur = Math.Max(0, blur.SelectedIndex); cfg.Theme = Math.Max(0, theme.SelectedIndex); cfg.WeFolder = weFolder.Text.Trim();
        cfg.Style = Math.Max(0, style.SelectedIndex);
        cfg.Accent = accent.IsChecked == true; cfg.Startup = startup.IsChecked == true;
        foreach (var (name, tb) in keys) cfg.Keys[name] = tb.Text.Trim();
        Core.EnsureFolder(cfg); folder.Text = cfg.Folder;      // champ vide = retour au dossier par défaut
        cfg.FirstRunDone = true;
        cfg.Save();
        try { Core.SetStartup(cfg.Startup); } catch { }
        msg.Text = "✓ Enregistré";
        RefreshInfo();
    }
}
