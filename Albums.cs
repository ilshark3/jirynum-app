using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WallSwitch;

/// <summary>Ctrl+K dans la galerie : une case par album pour y ranger l'image (ou l'en retirer), et un champ pour créer un album.
/// Les albums ne copient rien : ce sont des listes de chemins dans config.json.</summary>
sealed class AlbumWindow : Window
{
    public AlbumWindow(Config cfg, string file)
    {
        MainWindow.Paint(this, Theme.From(Theme.GalleryLook(cfg)));
        Title = L.T("Jirynum – Albums");
        Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = L.T("Ranger dans un album"), FontSize = 20, FontWeight = FontWeights.SemiBold });
        root.Children.Add(MainWindow.Small(new TextBlock { Text = System.IO.Path.GetFileName(file), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 16) }));
        var list = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        void Save() { try { cfg.Save(); } catch (Exception ex) { Log.Ex("Albums", ex); } }
        void Fill()
        {
            list.Children.Clear();
            if (cfg.Albums.Count == 0) list.Children.Add(MainWindow.Small(new TextBlock { Text = L.T("Aucun album pour l'instant") }));
            foreach (var name in cfg.Albums.Keys.OrderBy(a => a))
            {
                var files = cfg.Albums[name];
                var box = new CheckBox { Content = name, IsChecked = files.Contains(file, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 0, 0, 8) };
                box.Click += (_, _) =>
                {
                    files.RemoveAll(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase));
                    if (box.IsChecked == true) files.Add(file);
                    Save();
                };
                list.Children.Add(box);
            }
        }
        Fill();

        // Nouvel album : il est créé avec cette image dedans
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var create = MainWindow.Btn("Créer");
        create.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(create, Dock.Right);
        var name = new TextBox { MaxLength = 40, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(name, L.T("Nouvel album"));
        var hint = new TextBlock { Text = L.T("Nouvel album"), IsHitTestVisible = false, Opacity = .55, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        name.TextChanged += (_, _) => hint.Visibility = name.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        void Create()
        {
            var n = name.Text.Trim();
            if (n == "") return;
            if (!cfg.Albums.TryGetValue(n, out var files)) cfg.Albums[n] = files = new();
            if (!files.Contains(file, StringComparer.OrdinalIgnoreCase)) files.Add(file);
            Save(); name.Text = ""; Fill();
        }
        create.Click += (_, _) => Create();
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Create(); e.Handled = true; } };
        row.Children.Add(create); row.Children.Add(new Grid { Children = { name, hint } });
        root.Children.Add(row);

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Loaded += (_, _) => name.Focus();
        Content = root;
    }
}

/// <summary>Gestion des albums : albums à gauche (+ Nouvel album), images à droite. Un clic sur une image la met dans l'album ou l'en retire
/// (coche, comme les favoris : un second clic annule). « Afficher » montre l'album, le dossier de fonds ou les favoris pour en ajouter.</summary>
sealed class AlbumManager : Window
{
    const int PerPage = 40;
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    readonly Config cfg;
    readonly StackPanel tabs = new();
    readonly WrapPanel grid = new() { Margin = new Thickness(18, 0, 18, 0), HorizontalAlignment = HorizontalAlignment.Center };
    readonly ScrollViewer scroll;
    readonly TextBlock heading = new() { FontSize = 34, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock info = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = .75, Margin = new Thickness(12, 0, 12, 0) };
    readonly ComboBox view = new() { Width = 230, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox search = new() { Width = 220, VerticalAlignment = VerticalAlignment.Center };
    readonly Button prev = MainWindow.Btn("Page précédente"), next = MainWindow.Btn("Page suivante"), rename = MainWindow.Btn("Renommer"), delete = MainWindow.Btn("Supprimer"), files = MainWindow.Btn("Ajouter des fichiers…");
    readonly DispatcherTimer typing = new() { Interval = TimeSpan.FromMilliseconds(350) };
    string? album;
    List<Item> all = new();
    int page = 1;
    CancellationTokenSource? cts;

    public AlbumManager(Config c, string? select = null)
    {
        cfg = c;
        MainWindow.Paint(this, Theme.From(Theme.GalleryLook(c)));
        Title = L.T("Jirynum – Albums");
        Width = 1180; Height = 780; MinWidth = 900; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        L.Hook(info);
        album = select != null && cfg.Albums.ContainsKey(select) ? select : cfg.Albums.Keys.OrderBy(a => a).FirstOrDefault();

        var hint = new TextBlock { Text = L.T("Rechercher"), IsHitTestVisible = false, Opacity = .55, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        search.TextChanged += (_, _) => { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed; typing.Stop(); typing.Start(); };
        typing.Tick += (_, _) => { typing.Stop(); _ = Load(true); };
        System.Windows.Automation.AutomationProperties.SetName(search, L.T("Rechercher"));
        view.ItemsSource = new[] { "Images de l'album", "Dossier de fonds d'écran", "Favoris" }.Select(L.T).ToArray();
        view.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(view, L.T("Afficher"));
        view.SelectionChanged += (_, _) => _ = Load(true);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        rename.Margin = delete.Margin = new Thickness(8, 0, 0, 0);
        tools.Children.Add(view); tools.Children.Add(new Grid { Children = { search, hint } }); tools.Children.Add(rename); tools.Children.Add(delete);
        var head = new DockPanel { Margin = new Thickness(32, 24, 32, 20) };
        DockPanel.SetDock(tools, Dock.Right);
        head.Children.Add(tools); head.Children.Add(heading);

        rename.Click += (_, _) =>
        {
            if (album == null || Ask(this, cfg, "Renommer l'album", album) is not { } n || n == album) return;
            if (cfg.Albums.ContainsKey(n)) { info.Text = "Un album porte déjà ce nom."; return; }
            cfg.Albums[n] = cfg.Albums[album]; cfg.Albums.Remove(album);
            if (cfg.RotateAlbum == album) cfg.RotateAlbum = n;
            album = n; Save(); BuildTabs(); _ = Load(false);
        };
        delete.Click += (_, _) =>
        {
            if (album == null || MessageBox.Show(this, string.Format(L.T("Supprimer l'album « {0} » ? Les images restent sur le disque."), album), "Jirynum", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            cfg.Albums.Remove(album);
            if (cfg.RotateSource == 2 && cfg.RotateAlbum == album) { cfg.RotateSource = 0; cfg.RotateAlbum = ""; }
            album = cfg.Albums.Keys.OrderBy(a => a).FirstOrDefault(); Save(); BuildTabs(); _ = Load(true);
        };
        // Images hors du dossier de fonds : choisies dans l'Explorateur, ajoutées d'un coup
        files.Click += (_, _) =>
        {
            if (album == null) return;
            var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = L.T("Ajouter des fichiers…"), Filter = L.T("Images") + "|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
            if (d.ShowDialog(this) != true) return;
            var l = cfg.Albums[album];
            int n = 0;
            foreach (var f in d.FileNames) if (!l.Contains(f, StringComparer.OrdinalIgnoreCase)) { l.Add(f); n++; }
            Save(); BuildTabs(); view.SelectedIndex = 0; _ = Load(true);
            info.Text = string.Format(L.T("{0} image(s) ajoutée(s)"), n);
        };

        var foot = new Grid { Margin = new Thickness(32, 10, 32, 16) };
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) foot.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        info.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(info, 1); Grid.SetColumn(files, 2); Grid.SetColumn(next, 3);
        files.Margin = new Thickness(0, 0, 8, 0);
        foot.Children.Add(prev); foot.Children.Add(info); foot.Children.Add(files); foot.Children.Add(next);
        prev.Click += (_, _) => { page--; ShowPage(); };
        next.Click += (_, _) => { page++; ShowPage(); };

        scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head); root.Children.Add(foot); root.Children.Add(scroll);
        var create = MainWindow.Btn("Nouvel album");
        create.Margin = new Thickness(12, 12, 12, 16);
        create.Click += (_, _) =>
        {
            if (Ask(this, cfg, "Nouvel album", "") is not { } n) return;
            if (!cfg.Albums.ContainsKey(n)) cfg.Albums[n] = new();
            album = n; Save(); BuildTabs(); view.SelectedIndex = 1;      // album neuf : on montre tout de suite les images à y mettre
            _ = Load(true);
        };
        var nav = new DockPanel { Width = 240, Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(create, Dock.Bottom);
        nav.Children.Add(create); nav.Children.Add(new ScrollViewer { Content = tabs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        DockPanel.SetDock(nav, Dock.Left);
        var body = new DockPanel(); body.Children.Add(nav); body.Children.Add(root);
        Content = body;

        BuildTabs();
        Loaded += async (_, _) => await Load(true);
        Closed += (_, _) => cts?.Cancel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    void Save() { try { cfg.Save(); } catch (Exception ex) { Log.Ex("Albums", ex); info.Text = "⚠ " + ex.Message; } }

    /// <summary>Une ligne par album, avec son nombre d'images.</summary>
    void BuildTabs()
    {
        tabs.Children.Clear();
        foreach (var name in cfg.Albums.Keys.OrderBy(a => a))
        {
            var label = new DockPanel();
            var g = MainWindow.Glyph("\uE8F1", 16); g.Width = 20;
            var count = new TextBlock { Text = cfg.Albums[name].Count.ToString(), Opacity = .6, Margin = new Thickness(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(g, Dock.Left); DockPanel.SetDock(count, Dock.Right);
            label.Children.Add(g); label.Children.Add(count);
            label.Children.Add(new TextBlock { Text = name, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var rb = new RadioButton { Template = MainWindow.Tpl(MainWindow.NavXaml), Content = label, GroupName = "albums", IsChecked = name == album, Cursor = Cursors.Hand, FocusVisualStyle = null,
                MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            System.Windows.Automation.AutomationProperties.SetName(rb, name);
            var n = name;
            rb.Checked += (_, _) => { if (album == n) return; album = n; view.SelectedIndex = 0; _ = Load(true); };
            tabs.Children.Add(rb);
        }
    }

    /// <summary>Relit la liste (album, dossier ou favoris), filtrée par la recherche.</summary>
    async Task Load(bool first)
    {
        cts?.Cancel();
        var ct = (cts = new CancellationTokenSource()).Token;
        bool has = album != null;
        heading.Text = has ? album! : L.T("Aucun album");
        foreach (var e in new UIElement[] { view, search, rename, delete, files }) e.IsEnabled = has;
        if (!has) { grid.Children.Clear(); all.Clear(); prev.IsEnabled = next.IsEnabled = false; info.Text = "Crée un album avec « Nouvel album », en bas à gauche."; return; }
        info.Text = "Chargement…";
        var q = search.Text.Trim(); int v = view.SelectedIndex; var folder = cfg.Folder;
        var inside = cfg.Albums[album!].ToList();
        var favs = Library.Favorites.Where(f => f.Exists).Select(f => f.ToItem()).Where(i => i.Local != null).ToList();
        try
        {
            all = await Task.Run(() => (v == 0 ? inside.Where(System.IO.File.Exists).Select(p => new Item { Local = p }).ToList() : v == 1 ? Core.ListImages(folder) : favs)
                .Where(i => q == "" || System.IO.Path.GetFileName(i.Local!).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList(), ct);
        }
        catch (OperationCanceledException) { return; }
        if (first) page = 1;
        ShowPage();
    }

    void ShowPage()
    {
        cts?.Cancel();
        var ct = (cts = new CancellationTokenSource()).Token;
        int pages = Math.Max(1, (all.Count + PerPage - 1) / PerPage);
        page = Math.Clamp(page, 1, pages);
        prev.IsEnabled = page > 1; next.IsEnabled = page < pages;
        grid.Children.Clear(); scroll.ScrollToTop();
        info.Text = all.Count == 0 ? (view.SelectedIndex == 0 ? "Album vide : choisis « Dossier de fonds d'écran » ou « Favoris » dans Afficher, puis clique sur des images." : "Aucune image ici.")
            : L.T("Page " + page + " / " + pages) + " · " + string.Format(L.T("{0} image(s)"), all.Count);
        var gate = new SemaphoreSlim(4);      // miniatures : 4 à la fois
        foreach (var it in all.Skip((page - 1) * PerPage).Take(PerPage)) grid.Children.Add(Tile(it, gate, ct));
    }

    Border Tile(Item it, SemaphoreSlim gate, CancellationToken ct)
    {
        var file = it.Local!;
        var img = new Image { Stretch = Stretch.UniformToFill };
        var mark = new TextBlock { Text = "\uE73E", FontFamily = IconFont, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var badge = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = mark, BorderThickness = new Thickness(1.5), BorderBrush = Brushes.White };
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        var cap = new TextBlock { Text = name, FontSize = 12, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 8, 6), VerticalAlignment = VerticalAlignment.Bottom };
        var shade = new Border { Height = 30, VerticalAlignment = VerticalAlignment.Bottom, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(150, 0, 0, 0), 90) };
        var g = new Grid();
        g.Children.Add(img); g.Children.Add(shade); g.Children.Add(cap); g.Children.Add(badge);
        var tile = new Border { Width = 204, Height = 128, Margin = new Thickness(5), Child = g, Cursor = Cursors.Hand, BorderThickness = new Thickness(2) };
        tile.SetResourceReference(Border.BackgroundProperty, "WsField");
        tile.SetResourceReference(Border.CornerRadiusProperty, "WsButtonRadius");
        double r = TryFindResource("WsButtonRadius") is CornerRadius cr ? Math.Max(0, cr.TopLeft - 2) : 4;
        g.Clip = new RectangleGeometry(new Rect(0, 0, tile.Width - 4, tile.Height - 4), r, r);
        System.Windows.Automation.AutomationProperties.SetName(tile, name);
        var list = cfg.Albums[album!];
        bool In() => list.Contains(file, StringComparer.OrdinalIgnoreCase);
        void Mark()
        {
            bool on = In();
            if (on) { tile.SetResourceReference(Border.BorderBrushProperty, "WsAccent"); badge.SetResourceReference(Border.BackgroundProperty, "WsAccent"); mark.SetResourceReference(TextBlock.ForegroundProperty, "WsOnAccent"); mark.Visibility = Visibility.Visible; }
            else { tile.BorderBrush = Brushes.Transparent; badge.Background = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)); mark.Visibility = Visibility.Hidden; }
            System.Windows.Automation.AutomationProperties.SetHelpText(tile, L.T(on ? "Dans l'album" : "Pas dans l'album"));
        }
        Mark();
        tile.MouseLeftButtonUp += (_, _) =>
        {
            Sfx.Play(Sfx.Kind.Clic);
            if (In()) list.RemoveAll(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase)); else list.Add(file);
            Save(); Mark(); BuildTabs();      // la tuile reste affichée : un second clic annule
        };
        _ = LoadThumb();
        async Task LoadThumb()
        {
            try
            {
                await gate.WaitAsync(ct);
                try { img.Source = await Task.Run(() => Core.Thumb(it, ct), ct); }
                finally { gate.Release(); }
            }
            catch { }      // miniature absente : la tuile reste unie
        }
        return tile;
    }

    /// <summary>Petite fenêtre de saisie (nom d'album) ; null si annulée ou vide.</summary>
    internal static string? Ask(Window owner, Config cfg, string title, string initial)
    {
        var w = new Window { Owner = owner, Title = "Jirynum", Width = 400, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        MainWindow.Paint(w, Theme.From(Theme.GalleryLook(cfg)));
        var sp = new StackPanel { Margin = new Thickness(24) };
        sp.Children.Add(new TextBlock { Text = L.T(title), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });
        var tb = new TextBox { Text = initial, MaxLength = 40 };
        System.Windows.Automation.AutomationProperties.SetName(tb, L.T("Nom de l'album"));
        sp.Children.Add(tb);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = MainWindow.Btn("Valider"); var cancel = MainWindow.Btn("Annuler");
        ok.Margin = new Thickness(0, 0, 8, 0); ok.IsDefault = true; cancel.IsCancel = true;
        row.Children.Add(ok); row.Children.Add(cancel); sp.Children.Add(row);
        w.Content = sp;
        string? res = null;
        ok.Click += (_, _) => { if (tb.Text.Trim() is { Length: > 0 } t) { res = t; w.Close(); } };
        w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        w.ShowDialog();
        return res;
    }
}