using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    readonly CheckBox startup = new() { Content = "Lancer WallSwitch au démarrage de Windows", Margin = new Thickness(0, 16, 0, 0) };
    readonly CheckBox accent = new() { Content = "Adapter la couleur d'accent Windows au fond d'écran", Margin = new Thickness(0, 8, 0, 0) };
    readonly ComboBox style = Combo();
    readonly ComboBox fit = Combo();
    readonly TextBlock info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    readonly TextBlock msg = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
    readonly Dictionary<string, TextBox> keys = new();
    readonly ContentControl host = new() { Margin = new Thickness(28, 22, 28, 10) };
    readonly Dictionary<string, UIElement> pages = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    int infoVer;

    // Rotation
    readonly CheckBox rotOn = new() { Content = "Changer de fond d'écran automatiquement", Margin = new Thickness(0, 4, 0, 0) };
    readonly ComboBox rotEvery = Combo(), rotSrc = Combo(), minRes = Combo(), orient = Combo(), cacheMax = Combo();
    readonly CheckBox rotShuffle = new() { Content = "Ordre aléatoire (chaque image passe une fois avant de revenir)", Margin = new Thickness(0, 12, 0, 0) };
    readonly CheckBox rotPerScreen = new() { Content = "Une image différente sur chaque écran", Margin = new Thickness(0, 8, 0, 0) };
    readonly CheckBox dayNight = new() { Content = "Fonds différents le jour et la nuit", Margin = new Thickness(0, 4, 0, 0) };
    readonly TextBox dayFolder = new(), nightFolder = new();
    readonly TextBox dayStart = new() { Width = 70, HorizontalAlignment = HorizontalAlignment.Left }, nightStart = new() { Width = 70, HorizontalAlignment = HorizontalAlignment.Left };

    // Cache, doublons
    readonly TextBlock cacheInfo = new() { Opacity = .8, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock dupInfo = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Opacity = .85 };
    readonly Button dupDelete = new() { Content = "Mettre les doublons à la corbeille", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    List<List<string>>? dups;
    CancellationTokenSource? dupCts;

    static ComboBox Combo() => new() { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 220 };
    static TextBlock H(string t) => new() { Text = t, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
    static TextBlock H2(string t) => new() { Text = t, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 26, 0, 0) };
    static TextBlock L(string t) => new() { Text = t, Margin = new Thickness(0, 16, 0, 5), Opacity = .85, TextWrapping = TextWrapping.Wrap };
    static TextBlock Hint(string t) => new() { Text = t, Opacity = .6, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap };
    static Button Btn(string t, Thickness? m = null) => new() { Content = t, Margin = m ?? new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 4, 14, 4) };
    static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 12, 0) };

    public MainWindow(Config c, HotkeyHost h, Rotation r, string page)
    {
        cfg = c; hotkeys = h; rot = r;
        ThemeMode = c.Theme == 0 ? ThemeMode.System : Theme.Resolve(c).Dark ? ThemeMode.Dark : ThemeMode.Light;                      // thème Windows clair/sombre (Fluent)
        Title = "WallSwitch"; Width = 900; Height = 660; MinWidth = 720; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        folder.Text = c.Folder; weFolder.Text = c.WeFolder;
        startup.IsChecked = c.Startup; accent.IsChecked = c.Accent;
        style.ItemsSource = Overlay.StyleNames;
        style.SelectedIndex = Math.Clamp(c.Style, 0, Overlay.Styles.Length - 1);
        blur.ItemsSource = new[] { "Désactivé", "Léger", "Moyen", "Fort" };
        blur.SelectedIndex = Math.Clamp(c.Blur, 0, 3);
        theme.ItemsSource = Theme.Names;
        theme.SelectedIndex = Math.Clamp(c.Theme, 0, Theme.Names.Length - 1);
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

        var nav = new ListBox { BorderThickness = new Thickness(0), Margin = new Thickness(8), Background = null };
        foreach (var n in Pages) nav.Items.Add(new ListBoxItem { Content = n, Padding = new Thickness(12, 9, 12, 9), FontSize = 14 });
        nav.SelectionChanged += (_, _) => { if (nav.SelectedItem is ListBoxItem li) host.Content = pages[(string)li.Content]; };

        var title = new TextBlock { Text = "WallSwitch", FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(20, 18, 20, 8) };
        var left = new DockPanel { Width = 210 };
        DockPanel.SetDock(title, Dock.Top);
        left.Children.Add(title); left.Children.Add(nav);

        var save = new Button { Content = "Enregistrer", Padding = new Thickness(20, 6, 20, 6) };
        save.Click += (_, _) => Save();
        var footer = new DockPanel { Margin = new Thickness(28, 0, 28, 18) };
        DockPanel.SetDock(save, Dock.Left);
        footer.Children.Add(save); footer.Children.Add(msg);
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

    static string Every(int m) => m < 60 ? $"Toutes les {m} minutes" : m == 60 ? "Toutes les heures" : m < 1440 ? $"Toutes les {m / 60} heures" : "Une fois par jour";

    // ---------- Raccourcis ----------
    /// <summary>Champ de saisie d'un raccourci global. Les raccourcis optionnels se désactivent avec Suppr ou Retour arrière.</summary>
    UIElement HotkeyField(int id, Func<string> get, Action<string> set, bool optional)
    {
        var tb = new TextBox { IsReadOnly = true, Text = get() == "" ? "(désactivé)" : get() };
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
        sp.Children.Add(L("Raccourci clavier pour ouvrir la galerie"));
        sp.Children.Add(HotkeyField(HotkeyHost.Gallery, () => cfg.Hotkey, v => cfg.Hotkey = v, false));
        sp.Children.Add(L("Raccourci « fond suivant » (sans ouvrir la galerie)"));
        sp.Children.Add(HotkeyField(HotkeyHost.Next, () => cfg.HotkeyNext, v => cfg.HotkeyNext = v, true));
        sp.Children.Add(L("Raccourci « fond précédent » (remonte l'historique)"));
        sp.Children.Add(HotkeyField(HotkeyHost.Prev, () => cfg.HotkeyPrev, v => cfg.HotkeyPrev = v, true));
        sp.Children.Add(Hint("Clique dans un champ, puis appuie sur la combinaison (avec Ctrl, Alt, Maj ou Win). Elle est appliquée tout de suite ; Échap annule, Suppr désactive (suivant / précédent)."));
        sp.Children.Add(startup);
        sp.Children.Add(accent);
        sp.Children.Add(L("Style de galerie"));
        sp.Children.Add(style);
        sp.Children.Add(Hint("Dans la galerie, la touche Tab change aussi de style."));
        sp.Children.Add(L("Flou de l'arrière-plan à l'ouverture de la galerie"));
        sp.Children.Add(blur);
        sp.Children.Add(L("Thème graphique (appliqué à la prochaine ouverture de la galerie)"));
        sp.Children.Add(theme);

        sp.Children.Add(H2("Cache"));
        sp.Children.Add(L("Taille maximale (miniatures, images téléchargées, conversions)"));
        sp.Children.Add(cacheMax);
        sp.Children.Add(cacheInfo);
        var clear = Btn("Vider le cache", new Thickness(0, 10, 0, 0));
        clear.HorizontalAlignment = HorizontalAlignment.Left;
        clear.Click += async (_, _) =>
        {
            clear.IsEnabled = false;
            var keep = Library.Protected();
            var (n, b) = await Task.Run(() => Walls.TrimCache(0, keep));
            msg.Text = $"✓ Cache vidé : {n} fichier(s), {Walls.Mo(b)} libérés (favoris et derniers fonds gardés)";
            clear.IsEnabled = true;
            RefreshCache();
        };
        sp.Children.Add(clear);

        var log = Btn("Ouvrir le journal de diagnostic", new Thickness(0, 22, 0, 0));
        log.HorizontalAlignment = HorizontalAlignment.Left;
        log.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true })?.Dispose(); } catch { msg.Text = "Aucun journal pour l'instant."; } };
        sp.Children.Add(log);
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
        sp.Children.Add(H("Fonds d'écran locaux"));
        sp.Children.Add(L("Dossier contenant tes fonds d'écran"));
        var openF = Btn("Ouvrir le dossier");
        openF.Click += (_, _) => Core.OpenFolder(folder.Text.Trim());
        sp.Children.Add(FolderRow(folder, "Dossier de fonds d'écran", openF));
        sp.Children.Add(info);
        var packs = Btn("Télécharger des collections de fonds d'écran (GitHub)…", new Thickness(0, 14, 0, 0));
        packs.HorizontalAlignment = HorizontalAlignment.Left;
        packs.Click += (_, _) => { Core.EnsureFolder(cfg); new PackWindow(cfg).Show(); };      // utilise le dossier enregistré
        sp.Children.Add(packs);
        sp.Children.Add(Hint("Dossier par défaut : " + Core.DefaultFolder + " (créé automatiquement). Dépose-y tes images (jpg, png, bmp, webp). Clique sur « Enregistrer » après un changement."));

        sp.Children.Add(L("Ajustement de l'image à l'écran"));
        sp.Children.Add(fit);
        sp.Children.Add(Hint("« Remplir » couvre tout l'écran (bords recadrés) ; « Ajuster » montre l'image entière ; « Étendre » répartit une seule image sur tous les écrans."));

        sp.Children.Add(H2("Doublons"));
        sp.Children.Add(Hint("Cherche les images identiques (même contenu, même si le nom diffère) dans le dossier de fonds d'écran. Un exemplaire de chaque image est toujours gardé."));
        var scan = Btn("Rechercher les doublons", new Thickness(0, 10, 0, 0));
        scan.HorizontalAlignment = HorizontalAlignment.Left;
        scan.Click += async (_, _) => await ScanDuplicates(scan);
        dupDelete.Click += async (_, _) => await DeleteDuplicates();
        sp.Children.Add(scan); sp.Children.Add(dupInfo); sp.Children.Add(dupDelete);
        return sp;
    }

    async Task ScanDuplicates(Button scan)
    {
        dupCts?.Cancel();
        var ct = (dupCts = new CancellationTokenSource()).Token;
        var f = folder.Text.Trim();
        scan.IsEnabled = false; dupDelete.Visibility = Visibility.Collapsed; dups = null;
        dupInfo.Text = "Analyse…";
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
        sp.Children.Add(H("Rotation automatique"));
        sp.Children.Add(rotOn);
        sp.Children.Add(L("Fréquence"));
        sp.Children.Add(rotEvery);
        sp.Children.Add(L("Images utilisées"));
        sp.Children.Add(rotSrc);
        sp.Children.Add(Hint("Favoris : dans la galerie, Ctrl+D ajoute ou retire le fond sélectionné."));
        sp.Children.Add(rotShuffle);
        sp.Children.Add(rotPerScreen);
        int screens = Walls.Monitors().Count;
        if (screens < 2) { rotPerScreen.IsEnabled = false; rotPerScreen.ToolTip = "Un seul écran détecté"; }
        var now = Btn("Changer de fond maintenant", new Thickness(0, 14, 0, 0));
        now.HorizontalAlignment = HorizontalAlignment.Left;
        now.Click += async (_, _) => { Save(); await rot.Next(); };
        sp.Children.Add(now);
        sp.Children.Add(Hint("Le menu de l'icône WallSwitch (zone de notification) permet aussi de passer au fond suivant / précédent et de suspendre la rotation."));

        sp.Children.Add(H2("Jour et nuit"));
        sp.Children.Add(dayNight);
        sp.Children.Add(Hint("Utilise un dossier pour la journée et un autre pour la nuit ; le fond change tout seul au passage de l'un à l'autre. Avec la rotation, les images sont alors tirées de ces dossiers. Dossier vide = dossier de fonds principal."));
        sp.Children.Add(L("Dossier du jour"));
        sp.Children.Add(FolderRow(dayFolder, "Fonds d'écran du jour"));
        sp.Children.Add(L("Dossier de la nuit"));
        sp.Children.Add(FolderRow(nightFolder, "Fonds d'écran de la nuit"));
        var times = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        times.Children.Add(new TextBlock { Text = "Le jour commence à", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        times.Children.Add(dayStart);
        times.Children.Add(new TextBlock { Text = "et la nuit à", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) });
        times.Children.Add(nightStart);
        sp.Children.Add(times);
        sp.Children.Add(Hint("Format HH:MM, par exemple 07:00 et 20:30."));
        return sp;
    }

    UIElement SourcesPage()
    {
        var sp = new StackPanel();
        sp.Children.Add(H("Sources en ligne"));
        sp.Children.Add(new TextBlock { Text = "Colle ici une clé API pour activer une source. Elle apparaîtra ensuite dans le bouton « Source » de la galerie. Les clés sont chiffrées pour ton compte Windows.", TextWrapping = TextWrapping.Wrap, Opacity = .85 });

        sp.Children.Add(H2("Filtres"));
        sp.Children.Add(L("Résolution minimale"));
        sp.Children.Add(minRes);
        sp.Children.Add(L("Orientation"));
        sp.Children.Add(orient);
        sp.Children.Add(Hint("S'appliquent à Wallhaven, Pexels et Unsplash. Dans la galerie, le bouton « Couleur » filtre aussi par teinte dominante."));

        var weCard = new StackPanel { Margin = new Thickness(0, 26, 0, 0) };
        weCard.Children.Add(new TextBlock { Text = "Wallpaper Engine", FontSize = 16, FontWeight = FontWeights.SemiBold });
        weCard.Children.Add(new TextBlock { Text = "Tous tes fonds installés apparaissent dans la galerie. Les vidéos sont lues par WallSwitch lui-même ; les scènes, pages web et applications sont affichées par Wallpaper Engine (lancé automatiquement). Choisir une image d'une autre source ferme Wallpaper Engine. Détection automatique : le dossier ci-dessous n'est utile que si elle échoue.", Opacity = .7, Margin = new Thickness(0, 2, 0, 6), TextWrapping = TextWrapping.Wrap });
        var weStore = Btn("Ouvrir la boutique Wallpaper Engine", new Thickness(0, 10, 0, 0));
        weStore.HorizontalAlignment = HorizontalAlignment.Left;
        weStore.Click += (_, _) => { try { Core.OpenStore(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
        weCard.Children.Add(FolderRow(weFolder, "Dossier de Wallpaper Engine (contient wallpaper64.exe)")); weCard.Children.Add(weInfo); weCard.Children.Add(weStore);
        sp.Children.Add(weCard);
        foreach (var s in Core.Sources)
        {
            var tb = new TextBox { Text = cfg.GetKey(s.Name) };
            keys[s.Name] = tb;
            var get = Btn("Obtenir une clé");
            get.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(s.Url) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
            var row = new DockPanel();
            DockPanel.SetDock(get, Dock.Right);
            row.Children.Add(get); row.Children.Add(tb);
            var card = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
            card.Children.Add(new TextBlock { Text = s.Name, FontSize = 16, FontWeight = FontWeights.SemiBold });
            card.Children.Add(new TextBlock { Text = s.Desc, Opacity = .7, Margin = new Thickness(0, 2, 0, 6), TextWrapping = TextWrapping.Wrap });
            card.Children.Add(row);
            sp.Children.Add(card);
        }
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
