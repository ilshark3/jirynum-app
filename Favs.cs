using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WallSwitch;

/// <summary>Choix des favoris : une grille (lignes et colonnes) par source, une case par fond. Les favoris forment la source « Favoris » de la galerie.</summary>
class FavWindow : Window
{
    const int PerPage = 40;
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    readonly Config cfg;
    readonly WrapPanel grid = new() { Margin = new Thickness(18, 0, 18, 0), HorizontalAlignment = HorizontalAlignment.Center };
    readonly StackPanel tabs = new();
    readonly TextBox search = new() { Width = 260, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock heading = new() { FontSize = 34, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox sort = new() { Width = 170, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("Trier par") };
    readonly TextBlock pageInfo = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0), Opacity = .75 };
    readonly TextBlock info = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = .75, Margin = new Thickness(18, 0, 0, 0) };
    readonly Button prev = new() { Content = L.T("Page précédente") }, next = new() { Content = L.T("Page suivante") };
    readonly ScrollViewer scroll;
    readonly DispatcherTimer typing = new() { Interval = TimeSpan.FromMilliseconds(350) };
    string source = "Local";
    List<Item> all = new();
    int page = 1;
    bool hasNext;
    CancellationTokenSource? cts;
    public bool Changed { get; private set; }
    readonly Border preview = new() { Background = new SolidColorBrush(Color.FromArgb(230, 0, 0, 0)), Visibility = Visibility.Collapsed, Cursor = Cursors.Hand };
    readonly Image previewImg = new() { Stretch = Stretch.Uniform };
    readonly TextBlock previewName = new() { Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0), Opacity = .85 };
    CancellationTokenSource? previewCts;

    /// <summary>Montre le fond en grand : d'abord sa miniature, puis l'image nette si elle est sur le disque.</summary>
    void ShowPreview(Item it, ImageSource? thumb, string name)
    {
        previewCts?.Cancel();
        var ct = (previewCts = new CancellationTokenSource()).Token;
        previewImg.Source = thumb; previewName.Text = name;
        preview.Visibility = Visibility.Visible;
        if (it.Local == null) return;
        var path = it.Local;
        _ = Task.Run(() => Core.Load(path, 2560), ct).ContinueWith(t => { if (t.IsCompletedSuccessfully && !ct.IsCancellationRequested) previewImg.Source = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    void HidePreview() { previewCts?.Cancel(); preview.Visibility = Visibility.Collapsed; previewImg.Source = null; }      // la galerie se met à jour à la fermeture

    public FavWindow(Config c)
    {
        cfg = c;
        MainWindow.Paint(this, Theme.From(Theme.GalleryLook(c)));
        Title = L.T("WallSwitch – Favoris");
        Width = 1180; Height = 780; MinWidth = 900; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        L.Hook(info);

        // Même mise en page que les paramètres : sources à gauche, grand titre, tri et recherche en haut à droite
        var head = new DockPanel { Margin = new Thickness(32, 24, 32, 20) };
        var hint = new TextBlock { Text = L.T("Rechercher"), IsHitTestVisible = false, Opacity = .55, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tools.Children.Add(sort); tools.Children.Add(new Grid { Children = { search, hint } });
        DockPanel.SetDock(tools, Dock.Right);
        head.Children.Add(tools); head.Children.Add(heading);
        System.Windows.Automation.AutomationProperties.SetName(search, L.T("Rechercher"));
        System.Windows.Automation.AutomationProperties.SetName(sort, L.T("Trier par"));
        sort.SelectionChanged += (_, _) =>
        {
            if (sort.SelectedIndex < 0 || sort.SelectedIndex == Overlay.SortOf(cfg, source)) return;
            cfg.Sort[source] = sort.SelectedIndex;
            try { cfg.Save(); } catch (Exception ex) { Log.Ex("Tri", ex); }
            page = 1; _ = Load();
        };
        search.TextChanged += (_, _) => { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed; typing.Stop(); typing.Start(); };
        typing.Tick += (_, _) => { typing.Stop(); page = 1; _ = Load(); };

        var foot = new DockPanel { Margin = new Thickness(32, 10, 32, 16) };
        var pager = new StackPanel { Orientation = Orientation.Horizontal };
        pager.Children.Add(prev); pager.Children.Add(pageInfo); pager.Children.Add(next);
        DockPanel.SetDock(pager, Dock.Right);
        foot.Children.Add(pager); foot.Children.Add(info);
        prev.Click += (_, _) => { if (page > 1) { page--; _ = Load(); } };
        next.Click += (_, _) => { page++; _ = Load(); };

        scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head); root.Children.Add(foot); root.Children.Add(scroll);
        var nav = new StackPanel();
        nav.Children.Add(new TextBlock { Text = L.T("Favoris"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(28, 20, 20, 20) });
        nav.Children.Add(tabs);
        var navBox = new Border { Width = 240, Child = nav };
        DockPanel.SetDock(navBox, Dock.Left);
        var body = new DockPanel(); body.Children.Add(navBox); body.Children.Add(root);
        // Aperçu en grand, par-dessus la grille : un clic ou Échap le ferme
        var pv = new Grid { Margin = new Thickness(40, 30, 40, 30) };
        pv.RowDefinitions.Add(new RowDefinition()); pv.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(previewName, 1);
        pv.Children.Add(previewImg); pv.Children.Add(previewName);
        preview.Child = pv;
        preview.MouseLeftButtonUp += (_, _) => HidePreview();
        var layers = new Grid();
        layers.Children.Add(body); layers.Children.Add(preview);
        Content = layers;

        BuildTabs();
        Loaded += async (_, _) => await Load();
        Closed += (_, _) => cts?.Cancel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { if (preview.Visibility == Visibility.Visible) HidePreview(); else Close(); } };
    }

    /// <summary>Une ligne par source (sauf Favoris), comme les pages des paramètres ; une source en ligne sans clé n'est pas proposée.</summary>
    void BuildTabs()
    {
        foreach (var s in Core.ActiveSources(cfg).Where(s => s != Core.Fav && (Core.IsOffline(s) || s == "Wallhaven" || cfg.GetKey(s) != "")))
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            var g = MainWindow.Glyph(s switch { "Local" => "", Core.WE => "", "Wallhaven" or "Pexels" => "", _ => "" }, 16); g.Width = 20;
            label.Children.Add(g);
            label.Children.Add(new TextBlock { Text = L.T(s), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton { Template = MainWindow.Tpl(MainWindow.NavXaml), Content = label, GroupName = "favsrc", IsChecked = s == source, Cursor = Cursors.Hand, FocusVisualStyle = null,
                MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };
            System.Windows.Automation.AutomationProperties.SetName(rb, L.T(s));
            var src = s;
            rb.Checked += (_, _) => { if (source == src) return; source = src; page = 1; _ = Load(); };
            tabs.Children.Add(rb);
        }
    }

    /// <summary>Titre = source affichée ; le tri n'apparaît que pour les sources qui en ont un.</summary>
    void UpdateHead()
    {
        heading.Text = L.T(source);
        bool has = Overlay.Sorts.TryGetValue(source, out var o);
        sort.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (!has) return;
        sort.ItemsSource = o!.Select(L.T).ToList();
        sort.SelectedIndex = Overlay.SortOf(cfg, source);
    }

    async Task Load()
    {
        cts?.Cancel();
        var ct = (cts = new CancellationTokenSource()).Token;
        grid.Children.Clear(); scroll.ScrollToTop(); UpdateHead();
        info.Text = "Chargement…";
        var q = search.Text.Trim();
        bool offline = Core.IsOffline(source);
        try
        {
            List<Item> items;
            if (offline)
            {
                if (page == 1 || all.Count == 0)      // nouvelle source ou recherche : relue ; sinon on pagine la liste déjà lue
                {
                    var src = source; int so = Overlay.SortOf(cfg, "Local"); var hist = Library.History.AsEnumerable().Reverse().DistinctBy(h => h.Key).Where(e => e.Exists).ToList();
                    all = await Task.Run(() => (src == "Local" ? Overlay.SortLocal(Core.ListImages(cfg.Folder), so) : src == Core.WE ? Core.ListWE(cfg, q) : hist.Select(e => e.ToItem()).ToList())
                        .Where(i => q == "" || src == Core.WE || (i.Title ?? System.IO.Path.GetFileName(i.Local ?? "")).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList(), ct);
                }
                int pages = Math.Max(1, (all.Count + PerPage - 1) / PerPage);
                page = Math.Clamp(page, 1, pages);
                items = all.Skip((page - 1) * PerPage).Take(PerPage).ToList();
                hasNext = page < pages;
                pageInfo.Text = L.T("Page " + page + " / " + pages);
            }
            else
            {
                (items, hasNext) = await Core.Online(source, q, page, 0, cfg, ct);
                items = items.Where(i => i.Nav == 0).ToList();
                pageInfo.Text = L.T("Page " + page);
            }
            if (ct.IsCancellationRequested) return;
            prev.IsEnabled = page > 1; next.IsEnabled = hasNext;
            info.Text = items.Count == 0 ? "Aucun fond ici." : "Clique sur un fond pour l'ajouter aux favoris ou l'en retirer.";
            var gate = new SemaphoreSlim(4);      // miniatures : 4 à la fois
            foreach (var it in items) grid.Children.Add(Tile(it, gate, ct));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Ex("Favoris : " + source, ex); info.Text = "⚠ " + ex.Message; }
    }

    Border Tile(Item it, SemaphoreSlim gate, CancellationToken ct)
    {
        var img = new Image { Stretch = Stretch.UniformToFill };
        var mark = new TextBlock { Text = "", FontFamily = IconFont, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var badge = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = mark, BorderThickness = new Thickness(1.5), BorderBrush = Brushes.White };
        var name = it.Title ?? (it.Local != null ? System.IO.Path.GetFileNameWithoutExtension(it.Local) : it.Id);
        var cap = new TextBlock { Text = name, FontSize = 12, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 8, 6), VerticalAlignment = VerticalAlignment.Bottom };
        var shade = new Border { Height = 30, VerticalAlignment = VerticalAlignment.Bottom, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(150, 0, 0, 0), 90) };
        var g = new Grid();
        var zoom = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), ToolTip = L.T("Aperçu en grand"),
            Child = new TextBlock { Text = "\uE740", FontFamily = IconFont, FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        zoom.MouseLeftButtonUp += (_, e) => { e.Handled = true; ShowPreview(it, img.Source, name); };      // Handled : ne coche pas le favori
        System.Windows.Automation.AutomationProperties.SetName(zoom, L.T("Aperçu en grand"));
        g.Children.Add(img); g.Children.Add(shade); g.Children.Add(cap); g.Children.Add(badge); g.Children.Add(zoom);
        var tile = new Border { Width = 204, Height = 128, Margin = new Thickness(5), Child = g, Cursor = Cursors.Hand, BorderThickness = new Thickness(2) };      // pas d'info-bulle : le nom est déjà écrit sur la tuile
        tile.SetResourceReference(Border.BackgroundProperty, "WsField");
        tile.SetResourceReference(Border.CornerRadiusProperty, "WsButtonRadius");
        double r = TryFindResource("WsButtonRadius") is CornerRadius cr ? Math.Max(0, cr.TopLeft - 2) : 4;      // rayon intérieur = extérieur - bordure
        g.Clip = new RectangleGeometry(new Rect(0, 0, tile.Width - 4, tile.Height - 4), r, r);      // l'image ne dépasse plus des coins arrondis
        System.Windows.Automation.AutomationProperties.SetName(tile, name);
        void Show(bool on)
        {
            if (on) { tile.SetResourceReference(Border.BorderBrushProperty, "WsAccent"); badge.SetResourceReference(Border.BackgroundProperty, "WsAccent"); mark.SetResourceReference(TextBlock.ForegroundProperty, "WsOnAccent"); mark.Visibility = Visibility.Visible; }
            else { tile.BorderBrush = Brushes.Transparent; badge.Background = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)); mark.Visibility = Visibility.Hidden; }
        }
        Show(Library.IsFavorite(it.Key));
        bool busy = false;
        tile.MouseLeftButtonUp += async (_, _) =>
        {
            if (busy) return;
            busy = true; tile.Opacity = .6;
            try { Show(await Library.ToggleFavorite(it, cfg)); Changed = true; }
            catch (Exception ex) { Log.Ex("Favori", ex); info.Text = "⚠ " + ex.Message; }
            finally { busy = false; tile.Opacity = 1; }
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
}
