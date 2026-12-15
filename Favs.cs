using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WallSwitch;

/// <summary>Gestion des favoris, même page que les albums : « Mes favoris » puis les sources à gauche, images à droite (une coche par fond).
/// Les favoris forment la source « Favoris » de la galerie.</summary>
class FavWindow : Window
{
    const int PerPage = 40;
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    readonly Config cfg;
    readonly StackPanel tabs = new();
    readonly Border navHost = new() { ClipToBounds = true };
    readonly WrapPanel grid = new() { Margin = new Thickness(18, 0, 18, 0), HorizontalAlignment = HorizontalAlignment.Center };
    readonly ScrollViewer scroll;
    readonly TextBlock heading = new() { FontSize = 28, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock sub = MainWindow.Small(new TextBlock { Margin = new Thickness(0, 2, 0, 0) });
    readonly TextBlock info = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Opacity = .75, Margin = new Thickness(12, 0, 12, 0) };
    readonly ComboBox sort = AlbumManager.Pick(160), color = AlbumManager.Pick(175);
    readonly TextBox search = new() { MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid emptyBox = new() { Visibility = Visibility.Collapsed };
    readonly Button prev = MainWindow.Btn("Page précédente"), next = MainWindow.Btn("Page suivante"), save = MainWindow.Btn("Enregistrer");
    readonly Dictionary<string, Item> removed = new();      // favoris décochés, retirés seulement à l'enregistrement
    readonly DispatcherTimer typing = new() { Interval = TimeSpan.FromMilliseconds(350) };
    string source = Core.Fav;
    List<Item> all = new();
    int page = 1;
    double navW;
    bool toGallery;      // fermée par le bouton « Galerie » de la barre
    CancellationTokenSource? cts;
    public bool Changed { get; private set; }
    readonly Border preview = new() { Background = new SolidColorBrush(Color.FromArgb(230, 0, 0, 0)), Visibility = Visibility.Collapsed, Cursor = Cursors.Hand };
    readonly Image previewImg = new() { Stretch = Stretch.Uniform };
    readonly TextBlock previewName = new() { Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0), Opacity = .85 };
    CancellationTokenSource? previewCts;

    async Task SaveRemovals()
    {
        foreach (var it in removed.Values.ToList())
            try { if (Library.IsFavorite(it.Key)) await Library.ToggleFavorite(it, cfg); Changed = true; }
            catch (Exception ex) { Log.Ex("Favori", ex); info.Text = "⚠ " + ex.Message; }
        removed.Clear(); save.Visibility = Visibility.Collapsed;
        BuildTabs(); page = 1; await Load();
    }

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
        Title = L.T("Jirynum – Favoris");
        Width = 1180; Height = 780; MinWidth = 900; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        L.Hook(info);

        var hint = new TextBlock { Text = L.T("Rechercher"), IsHitTestVisible = false, Opacity = .55, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        search.TextChanged += (_, _) => { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed; typing.Stop(); typing.Start(); };
        typing.Tick += (_, _) => { typing.Stop(); page = 1; _ = Load(); };
        color.ItemsSource = Core.Colors.Select((x, i) => L.T(i == 0 ? "Toutes les couleurs" : x.Name)).ToArray();
        color.SelectedIndex = 0;
        color.ToolTip = L.T("Couleur"); sort.ToolTip = L.T("Trier par");
        System.Windows.Automation.AutomationProperties.SetName(search, L.T("Rechercher"));
        System.Windows.Automation.AutomationProperties.SetName(color, L.T("Couleur"));
        System.Windows.Automation.AutomationProperties.SetName(sort, L.T("Trier par"));
        color.SelectionChanged += (_, _) => { if (IsLoaded) { page = 1; _ = Load(); } };
        sort.SelectionChanged += (_, _) =>
        {
            if (sort.SelectedIndex < 0 || sort.SelectedIndex == Overlay.SortOf(cfg, source)) return;
            cfg.Sort[source] = sort.SelectedIndex; SaveCfg();
            page = 1; _ = Load();
        };

        // En-tête : source et nombre de fonds, « Enregistrer » à droite quand des favoris sont décochés ; dessous, la rangée de filtres
        save.Visibility = Visibility.Collapsed; save.VerticalAlignment = VerticalAlignment.Top;
        save.SetResourceReference(BackgroundProperty, "WsAccent"); save.SetResourceReference(ForegroundProperty, "WsOnAccent");
        save.Click += async (_, _) => await SaveRemovals();
        var titles = new StackPanel(); titles.Children.Add(heading); titles.Children.Add(sub);
        var head = new DockPanel { Margin = new Thickness(32, 24, 32, 16) };
        DockPanel.SetDock(save, Dock.Right);
        head.Children.Add(save); head.Children.Add(titles);
        var filters = new DockPanel { Margin = new Thickness(32, 0, 32, 8) };
        foreach (var cb in new[] { color, sort }) { DockPanel.SetDock(cb, Dock.Left); filters.Children.Add(cb); }
        filters.Children.Add(new Grid { Children = { search, hint }, Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center });
        var top = new StackPanel(); top.Children.Add(head); top.Children.Add(filters);

        var foot = new Grid { Margin = new Thickness(32, 10, 32, 16) };
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) foot.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        Grid.SetColumn(info, 1); Grid.SetColumn(next, 2);
        foot.Children.Add(prev); foot.Children.Add(info); foot.Children.Add(next);
        prev.Click += (_, _) => { page--; _ = Load(); };
        next.Click += (_, _) => { page++; _ = Load(); };

        // Aucun favori : un message au centre, et de quoi en ajouter tout de suite
        var hello = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 };
        var icon = MainWindow.Glyph("\uE734", 44); icon.Opacity = .5; icon.Margin = new Thickness(0, 0, 0, 16);
        hello.Children.Add(icon);
        hello.Children.Add(new TextBlock { Text = L.T("Aucun favori pour l'instant"), FontSize = 22, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        hello.Children.Add(MainWindow.Small(new TextBlock { Text = L.T("Choisis des fonds dans ton dossier : un clic sur une image l'ajoute aux favoris."), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 20) }));
        var add = MainWindow.Btn("Ajouter des images");
        add.HorizontalAlignment = HorizontalAlignment.Center;
        add.SetResourceReference(BackgroundProperty, "WsAccent"); add.SetResourceReference(ForegroundProperty, "WsOnAccent");
        add.Click += (_, _) => { Open("Local"); BuildTabs(); };
        hello.Children.Add(add);
        emptyBox.Children.Add(hello);

        scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(foot); root.Children.Add(new Grid { Children = { scroll, emptyBox } });
        var body = new DockPanel(); body.Children.Add(AlbumManager.SidePanel(navHost)); body.Children.Add(root);
        // Aperçu en grand, par-dessus la grille : un clic ou Échap le ferme
        var pv = new Grid { Margin = new Thickness(40, 30, 40, 30) };
        pv.RowDefinitions.Add(new RowDefinition()); pv.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(previewName, 1);
        pv.Children.Add(previewImg); pv.Children.Add(previewName);
        preview.Child = pv;
        preview.MouseLeftButtonUp += (_, _) => { Sfx.Play(Sfx.Kind.Clic); HidePreview(); };
        var layers = new Grid();
        layers.Children.Add(body); layers.Children.Add(preview);
        Content = layers;

        BuildNav();
        Loaded += async (_, _) => await Load();
        Closing += async (_, e) =>
        {
            if (removed.Count == 0) return;
            var r = MessageBox.Show(this, L.T("Enregistrer les favoris retirés ?"), "Jirynum", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.No) { removed.Clear(); return; }
            e.Cancel = true;
            if (r == MessageBoxResult.Yes) { await SaveRemovals(); Close(); } else toGallery = false;
        };
        Closed += (_, _) =>
        {
            cts?.Cancel();
            // Galerie : depuis les paramètres, ils se ferment comme leur propre bouton ; depuis la galerie, on y revient simplement
            if (toGallery && Application.Current.Windows.OfType<MainWindow>().FirstOrDefault() is { } mw) Dispatcher.BeginInvoke(() => { mw.Close(); MainWindow.OpenGallery?.Invoke(); });
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { if (preview.Visibility == Visibility.Visible) HidePreview(); else Close(); } };
    }

    void SaveCfg() { try { cfg.Save(); } catch (Exception ex) { Log.Ex("Favoris", ex); } }

    void BuildNav(bool animate = false)
    {
        navW = AlbumManager.SideBar(navHost, cfg, navW, tabs, null, animate, () => { cfg.SideCollapsed = !cfg.SideCollapsed; SaveCfg(); BuildNav(true); }, () => { toGallery = true; Close(); });
        BuildTabs();
    }

    void Open(string s) { if (source == s) return; source = s; page = 1; _ = Load(); }

    /// <summary>« Mes favoris » (pour en retirer), puis une ligne par source ; une source en ligne sans clé n'est pas proposée.</summary>
    void BuildTabs()
    {
        tabs.Children.Clear();
        foreach (var s in Core.ActiveSources(cfg).Where(s => s != Core.Fav && (Core.IsOffline(s) || s == "Wallhaven" || cfg.GetKey(s) != "")).Prepend(Core.Fav))
        {
            bool alb = s.StartsWith(Core.AlbumPrefix);
            var g = MainWindow.Glyph(alb ? "\uE8F1" : s switch { "Local" => "\uE8B7", Core.WE => "\uE7F4", "Wallhaven" or "Pexels" => "\uE774", Core.Fav => "\uE734", _ => "\uE81C" }, 16);
            int n = s == Core.Fav ? Library.Favorites.Count(f => f.Exists) : alb ? cfg.Albums[s[Core.AlbumPrefix.Length..]].Count : -1;
            tabs.Children.Add(AlbumManager.SideRow("favsrc", Label(s), g, n, cfg.SideCollapsed, s == source, () => Open(s)));
        }
    }

    static string Label(string s) => s == Core.Fav ? L.T("Mes favoris") : s.StartsWith(Core.AlbumPrefix) ? s[Core.AlbumPrefix.Length..] : L.T(s);

    /// <summary>Titre = source affichée ; tri et couleur n'apparaissent que pour les sources qui les permettent.</summary>
    void UpdateHead()
    {
        heading.Text = Label(source); sub.Text = " ";
        color.Visibility = Core.IsOffline(source) && source != Core.WE ? Visibility.Visible : Visibility.Collapsed;
        bool none = source == Core.Fav && !Library.Favorites.Any(f => f.Exists);
        emptyBox.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        scroll.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        ((UIElement)prev.Parent).Visibility = none ? Visibility.Hidden : Visibility.Visible;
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
        var q = search.Text.Trim(); var src = source;
        try
        {
            List<Item> items; bool hasNext; string pages;
            if (Core.IsOffline(src))
            {
                if (page == 1 || all.Count == 0)      // nouvelle source, recherche ou couleur : relue ; sinon on pagine la liste déjà lue
                {
                    int so = Overlay.SortOf(cfg, "Local"), fs = Overlay.SortOf(cfg, Core.Fav), col = src == Core.WE ? 0 : color.SelectedIndex;
                    var hist = (src == Core.Fav ? (fs == 1 ? Library.Favorites.OrderByDescending(f => f.When) : fs == 2 ? Library.Favorites.OrderBy(f => f.When) : Library.Favorites.OrderBy(_ => Random.Shared.Next()))
                        : Library.History.AsEnumerable().Reverse().DistinctBy(h => h.Key)).Where(e => e.Exists).ToList();
                    var inAlbum = src.StartsWith(Core.AlbumPrefix) ? cfg.Albums[src[Core.AlbumPrefix.Length..]].ToList() : null;
                    var list = await Task.Run(() => (inAlbum != null ? inAlbum.Where(System.IO.File.Exists).Select(p => new Item { Local = p }).ToList()
                        : src == "Local" ? Overlay.SortLocal(Core.ListImages(cfg.Folder), so) : src == Core.WE ? Core.ListWE(cfg, q) : hist.Select(e => e.ToItem()).ToList())
                        .Where(i => q == "" || src == Core.WE || (i.Title ?? System.IO.Path.GetFileName(i.Local ?? "")).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList(), ct);
                    if (col > 0 && list.Count > 0)
                    {
                        int n = list.Count;
                        var prog = new Progress<int>(d => { if (!ct.IsCancellationRequested) info.Text = L.T("Analyse des couleurs… " + d + " / " + n); });
                        list = await Task.Run(() => Core.FilterByColor(list, col, ((IProgress<int>)prog).Report, ct), ct);
                    }
                    if (ct.IsCancellationRequested) return;
                    all = list;
                }
                int total = Math.Max(1, (all.Count + PerPage - 1) / PerPage);
                page = Math.Clamp(page, 1, total);
                items = all.Skip((page - 1) * PerPage).Take(PerPage).ToList();
                hasNext = page < total;
                pages = L.T("Page " + page + " / " + total);
                if (!emptyBox.IsVisible) sub.Text = string.Format(L.T(src == Core.Fav ? "{0} favori(s)" : "{0} fond(s) d'écran"), all.Count);
            }
            else
            {
                (items, hasNext) = await Core.Online(src, q, page, 0, cfg, ct);
                items = items.Where(i => i.Nav == 0).ToList();
                pages = L.T("Page " + page);
            }
            if (ct.IsCancellationRequested) return;
            prev.IsEnabled = page > 1; next.IsEnabled = hasNext;
            info.Text = items.Count == 0 ? "Aucun fond ici." : pages;
            var gate = new SemaphoreSlim(4);      // miniatures : 4 à la fois
            foreach (var it in items) grid.Children.Add(Tile(it, gate, ct));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Ex("Favoris : " + src, ex); if (!ct.IsCancellationRequested) info.Text = "⚠ " + ex.Message; }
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
        zoom.MouseLeftButtonUp += (_, e) => { e.Handled = true; Sfx.Play(Sfx.Kind.Clic); ShowPreview(it, img.Source, name); };      // Handled : ne coche pas le favori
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
        Show(Library.IsFavorite(it.Key) && !removed.ContainsKey(it.Key));
        bool busy = false;
        tile.MouseLeftButtonUp += async (_, _) =>
        {
            if (busy) return;
            Sfx.Play(Sfx.Kind.Clic);
            if (Library.IsFavorite(it.Key))      // retrait : en attente jusqu'à « Enregistrer » ; un second clic l'annule
            {
                if (!removed.Remove(it.Key)) removed[it.Key] = it;
                Show(!removed.ContainsKey(it.Key));
                save.Visibility = removed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            busy = true; tile.Opacity = .6;
            try { Show(await Library.ToggleFavorite(it, cfg)); Changed = true; BuildTabs(); }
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
