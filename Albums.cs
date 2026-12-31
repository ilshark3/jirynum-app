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
    readonly TextBlock heading = new() { FontSize = 28, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock sub = MainWindow.Small(new TextBlock { Margin = new Thickness(0, 2, 0, 0) });
    readonly TextBlock info = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = .75, Margin = new Thickness(12, 0, 12, 0) };
    // Filtres : ce qu'on parcourt, appartenance à l'album, couleur dominante, ordre, nom
    readonly ComboBox view = Pick(170), member = Pick(170), color = Pick(175), sort = Pick(160);
    readonly TextBox search = new() { MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid emptyBox = new() { Visibility = Visibility.Collapsed };
    int folderCount = -1;      // nombre de fonds du dossier (album « Tous »), connu après la première lecture
    internal static ComboBox Pick(double w) => new() { Width = w, Margin = new Thickness(0, 0, 8, 8), VerticalAlignment = VerticalAlignment.Center };
    readonly Button prev = MainWindow.Btn("Page précédente"), next = MainWindow.Btn("Page suivante"), rename = MainWindow.Btn("Renommer"), delete = MainWindow.Btn("Supprimer"), files = MainWindow.Btn("Ajouter des fichiers…");
    readonly DispatcherTimer typing = new() { Interval = TimeSpan.FromMilliseconds(350) };
    string? album;      // null = « Tous » : tous les fonds du dossier, toujours là, ni renommable ni supprimable
    List<Item> all = new();
    int page = 1;
    CancellationTokenSource? cts;

    public AlbumManager(Config c, string? select = null)
    {
        cfg = c;
        MainWindow.Paint(this, Theme.From(Theme.GalleryLook(c)), c.Ambiance);
        Title = L.T("Jirynum – Albums");
        Width = 1180; Height = 780; MinWidth = 1100; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        L.Hook(info);
        album = select != null && cfg.Albums.ContainsKey(select) ? select : null;

        var hint = new TextBlock { Text = L.T("Rechercher"), IsHitTestVisible = false, Opacity = .55, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        search.TextChanged += (_, _) => { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed; typing.Stop(); typing.Start(); };
        typing.Tick += (_, _) => { typing.Stop(); _ = Load(true); };
        System.Windows.Automation.AutomationProperties.SetName(search, L.T("Rechercher"));
        view.ItemsSource = new[] { "Images de l'album", "Mon dossier", "Mes favoris" }.Select(L.T).ToArray();
        view.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(view, L.T("Afficher"));
        member.ItemsSource = new[] { "Toutes les images", "Hors de l'album", "Déjà dans l'album" }.Select(L.T).ToArray();
        color.ItemsSource = Core.Colors.Select((x, i) => L.T(i == 0 ? "Toutes les couleurs" : x.Name)).ToArray();
        sort.ItemsSource = new[] { "Trier par nom", "Plus récentes", "Plus anciennes", "Au hasard" }.Select(L.T).ToArray();
        member.SelectedIndex = color.SelectedIndex = sort.SelectedIndex = 0;
        foreach (var (cb, n) in new[] { (view, "Afficher"), (member, "Images dans l'album"), (color, "Couleur"), (sort, "Ordre") })
        {
            System.Windows.Automation.AutomationProperties.SetName(cb, L.T(n));
            cb.ToolTip = L.T(n);
            if (cb != view) cb.SelectionChanged += (_, _) => { if (IsLoaded) _ = Load(true); };
        }
        view.SelectionChanged += (_, _) => { member.IsEnabled = view.SelectedIndex != 0; _ = Load(true); };      // l'album n'a que des images « dedans »
        member.IsEnabled = false;
        // En-tête : nom de l'album et nombre d'images, actions à droite ; dessous, la rangée de filtres
        var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        rename.Margin = new Thickness(0, 0, 8, 0);
        acts.Children.Add(rename); acts.Children.Add(delete);
        var titles = new StackPanel(); titles.Children.Add(heading); titles.Children.Add(sub);
        var head = new DockPanel { Margin = new Thickness(32, 24, 32, 16) };
        DockPanel.SetDock(acts, Dock.Right);
        head.Children.Add(acts); head.Children.Add(titles);
        var filters = new DockPanel { Margin = new Thickness(32, 0, 32, 8) };      // une seule rangée : la recherche prend la place qui reste
        foreach (var cb in new[] { view, member, color, sort }) { DockPanel.SetDock(cb, Dock.Left); filters.Children.Add(cb); }
        filters.Children.Add(new Grid { Children = { search, hint }, Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center });
        var top = new StackPanel(); top.Children.Add(head); top.Children.Add(filters);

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
            if (album == null || !Confirm(this, cfg, string.Format(L.T("Supprimer l'album « {0} » ? Les images restent sur le disque."), album))) return;
            cfg.Albums.Remove(album);
            if (cfg.RotateSource == 2 && cfg.RotateAlbum == album) { cfg.RotateSource = 0; cfg.RotateAlbum = ""; }
            album = null; Save(); BuildTabs(); _ = Load(true);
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
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(foot); root.Children.Add(new Grid { Children = { scroll, emptyBox } });
        void Create()
        {
            if (Ask(this, cfg, "Nouvel album", "") is not { } n) return;
            if (!cfg.Albums.ContainsKey(n)) cfg.Albums[n] = new();
            album = n; Save(); BuildTabs(); view.SelectedIndex = 1;      // album neuf : on montre tout de suite les images à y mettre
            _ = Load(true);
        }
        create = Create;

        // Album vide : un message au centre de la zone des images, et de quoi le remplir tout de suite
        var hello = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 };
        var icon = MainWindow.Glyph("\uE8F1", 44); icon.Opacity = .5; icon.Margin = new Thickness(0, 0, 0, 16);
        hello.Children.Add(icon);
        hello.Children.Add(new TextBlock { Text = L.T("Cet album est vide"), FontSize = 22, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        var btns = new StackPanel { Margin = new Thickness(0, 20, 0, 0), Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var addImgs = MainWindow.Btn("Ajouter des images");
        addImgs.SetResourceReference(BackgroundProperty, "WsAccent"); addImgs.SetResourceReference(ForegroundProperty, "WsOnAccent");
        addImgs.Click += (_, _) => view.SelectedIndex = 1;
        var addFiles = MainWindow.Btn("Ajouter des fichiers…");
        addFiles.Margin = new Thickness(8, 0, 0, 0);
        addFiles.Click += (_, _) => files.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        btns.Children.Add(addImgs); btns.Children.Add(addFiles);
        hello.Children.Add(btns);
        emptyBox.Children.Add(hello);

        if (cfg.Interface == 3) DockPanel.SetDock(foot, Dock.Top);      // le bas est au dock : les pages se tournent au-dessus des images
        Content = Body(SidePanel(navHost, cfg.Interface), root, cfg.Interface, grid);

        BuildNav();
        Loaded += async (_, _) => await Load(true);
        Closed += (_, _) => cts?.Cancel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    static string Count(int n) => n == 0 ? L.T("Vide pour l'instant") : string.Format(L.T("{0} image(s)"), n);

    void Save() { try { cfg.Save(); } catch (Exception ex) { Log.Ex("Albums", ex); info.Text = "⚠ " + ex.Message; } }

    readonly Border navHost = new() { ClipToBounds = true };
    Action create = () => { };

    void BuildNav(bool animate = false)
    {
        var add = MainWindow.NavButton("\uE710", "Créer un nouvel album", cfg.SideCollapsed || cfg.Interface is 1 or 3);
        add.Click += (_, _) => create();
        // Galerie : depuis les paramètres, ils se ferment comme leur propre bouton ; depuis la galerie, on y revient simplement
        SideBar(navHost, cfg, tabs, add, animate, () => { cfg.SideCollapsed = !cfg.SideCollapsed; Save(); BuildNav(true); },
            () => { var o = Owner; Close(); if (o is MainWindow mw) { mw.Close(); MainWindow.OpenGallery?.Invoke(); } });
        BuildTabs();
    }

    /// <summary>Barre latérale des albums et des favoris : bouton de pliage, lignes, action éventuelle juste dessous, puis Galerie et le fond actuel en bas.</summary>
    internal static void SideBar(Border host, Config cfg, StackPanel rows, UIElement? action, bool animate, Action toggle, Action gallery)
    {
        bool mini = cfg.Mini;
        double from = host.ActualWidth, w = mini ? MainWindow.MiniW : 240;
        (rows.Parent as Panel)?.Children.Remove(rows); if (rows.Parent is ContentControl was) was.Content = null;
        if (cfg.Interface is 1 or 3)
        {
            rows.Orientation = Orientation.Horizontal;
            MainWindow.FillBar(host, cfg.Interface, rows, action, MainWindow.SideBottom(true, true, gallery));
            return;
        }
        var col = new DockPanel();
        var fold = MainWindow.SideToggle(mini, toggle);
        DockPanel.SetDock(fold, Dock.Top); col.Children.Add(fold);
        var bottom = MainWindow.SideBottom(cfg.Compact, mini, gallery);
        bottom.Margin = new Thickness(12, 12, 12, 12);
        bottom.Width = w - 24; bottom.HorizontalAlignment = HorizontalAlignment.Left;      // largeur finale tout de suite : la barre la dévoile en glissant, rien ne s'écrase
        if (animate && Motion.On) Motion.Run(bottom, OpacityProperty, 0, 1, Motion.Standard);
        DockPanel.SetDock(bottom, Dock.Bottom); col.Children.Add(bottom);
        var list = new StackPanel(); list.Children.Add(rows);
        if (action != null) list.Children.Add(action);
        col.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        host.Child = col; host.Width = w;
        if (animate && Motion.On) Motion.Side(host, from, w);
    }

    /// <summary>La barre et la page côte à côte ; dock : posé par-dessus la page, dont la liste gagne en bas de quoi montrer ses dernières lignes.</summary>
    internal static Panel Body(FrameworkElement bar, FrameworkElement page, int ui, FrameworkElement list)
    {
        if (ui != 3) return new DockPanel { Children = { bar, page } };      // la barre connaît son bord (SidePanel)
        var m = list.Margin; list.Margin = new Thickness(m.Left, m.Top, m.Right, m.Bottom + 100);
        return new Grid { Children = { page, bar } };
    }

    /// <summary>La barre et son bord : à gauche avec un trait fin, en haut (onglets), en panneau flottant (îlots) ou posée en bas (dock).</summary>
    internal static FrameworkElement SidePanel(Border host, int ui)
    {
        if (ui == 1)
        {
            var top = new Border { Child = host, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(18, 0, 18, 0) };
            top.SetResourceReference(Border.BorderBrushProperty, "WsBorder"); DockPanel.SetDock(top, Dock.Top);
            return top;
        }
        if (ui == 2)
        {
            var isle = new Border { Child = host, Margin = new Thickness(14, 4, 0, 14), HorizontalAlignment = HorizontalAlignment.Left };
            isle.SetResourceReference(Border.BackgroundProperty, "WsPanel"); isle.SetResourceReference(Border.CornerRadiusProperty, "WsPanelRadius");
            DockPanel.SetDock(isle, Dock.Left);
            return isle;
        }
        if (ui == 3)
        {
            var back = new Border { BorderThickness = new Thickness(1), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = .4 } };      // l'ombre à part : le texte du dock reste net
            back.SetResourceReference(Border.BackgroundProperty, "WsDock"); back.SetResourceReference(Border.BorderBrushProperty, "WsBorder"); back.SetResourceReference(Border.CornerRadiusProperty, "WsPanelRadius");
            host.Margin = new Thickness(9);
            return new Grid { Children = { back, host }, Margin = new Thickness(16, 6, 16, 14), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
        }
        var line = new Border { Width = 1, Margin = new Thickness(0, 16, 0, 16), Opacity = .6 };
        line.SetResourceReference(Border.BackgroundProperty, "WsBorder");
        DockPanel.SetDock(host, Dock.Left); DockPanel.SetDock(line, Dock.Left);
        var p = new DockPanel(); p.Children.Add(host); p.Children.Add(line);
        DockPanel.SetDock(p, Dock.Left);
        return p;
    }

    /// <summary>Une ligne par album, avec son nombre d'images ; barre pliée : l'initiale de l'album, son nom en info-bulle.</summary>
    void BuildTabs()
    {
        tabs.Children.Clear();
        bool mini = cfg.Mini;
        void Row(string? key, string name, TextBlock g, int n) => tabs.Children.Add(SideRow("albums", name, g, n, cfg, key == album, () => { if (album == key) return; album = key; view.SelectedIndex = 0; _ = Load(true); }));
        Row(null, L.T("Tous"), MainWindow.Glyph("\uE8B9", 16), folderCount);
        foreach (var name in cfg.Albums.Keys.OrderBy(a => a))
            Row(name, name, mini ? new TextBlock { Text = name.Length > 0 ? char.ToUpper(name[0]).ToString() : "?", FontSize = 15, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : MainWindow.Glyph("\uE8F1", 16), cfg.Albums[name].Count);
    }

    /// <summary>Une ligne de la barre : icône, nom, nombre (n &lt; 0 : pas de nombre).</summary>
    internal static RadioButton SideRow(string group, string name, TextBlock g, int n, Config cfg, bool on, Action check)
    {
        bool mini = cfg.Mini;
        if (cfg.Interface is 1 or 3)
        {
            var tab = new RadioButton { Template = MainWindow.Tpl(MainWindow.BarTabXaml(cfg.Interface)), Content = MainWindow.BarLabel(cfg.Interface, g, name), GroupName = group, IsChecked = on, Cursor = Cursors.Hand, FocusVisualStyle = null, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), ToolTip = n < 0 ? name : name + " · " + Count(n) };
            System.Windows.Automation.AutomationProperties.SetName(tab, name);
            tab.Checked += (_, _) => check();
            return tab;
        }
        var label = new DockPanel();
        g.Width = 20; g.HorizontalAlignment = HorizontalAlignment.Left;      // barre pliée : seule dans la ligne, l'icône se centrait et glissait pendant le mouvement
        var count = new TextBlock { Text = n >= 0 ? n.ToString() : "", Opacity = .6, Margin = new Thickness(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(g, Dock.Left); DockPanel.SetDock(count, Dock.Right);
        label.Children.Add(g);
        if (!mini)
        {
            label.Children.Add(count);
            label.Children.Add(new TextBlock { Text = name, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        }
        var rb = new RadioButton { Template = MainWindow.Tpl(MainWindow.NavXaml), Content = label, GroupName = group, IsChecked = on, Cursor = Cursors.Hand, FocusVisualStyle = null,
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        System.Windows.Automation.AutomationProperties.SetName(rb, name);
        if (mini) rb.ToolTip = n < 0 ? name : name + " · " + Count(n);
        rb.Checked += (_, _) => check();
        return rb;
    }

    /// <summary>Relit la liste (album, dossier ou favoris), filtrée par la recherche.</summary>
    async Task Load(bool first)
    {
        cts?.Cancel();
        var ct = (cts = new CancellationTokenSource()).Token;
        bool every = album == null;      // « Tous » : le dossier entier ; pas de choix de source, ni d'appartenance, ni de renommage
        foreach (var e in new UIElement[] { view, member, rename, delete, files }) e.Visibility = every ? Visibility.Collapsed : Visibility.Visible;
        heading.Text = every ? L.T("Tous") : album!;
        var inside = every ? new List<string>() : cfg.Albums[album!].ToList();
        sub.Text = every ? (folderCount >= 0 ? string.Format(L.T("{0} fond(s) d'écran"), folderCount) : "") : Count(inside.Count);
        bool emptyAlbum = !every && view.SelectedIndex == 0 && inside.Count == 0;
        emptyBox.Visibility = emptyAlbum ? Visibility.Visible : Visibility.Collapsed;
        scroll.Visibility = emptyAlbum ? Visibility.Collapsed : Visibility.Visible;
        ((UIElement)prev.Parent).Visibility = emptyAlbum ? Visibility.Hidden : Visibility.Visible;      // album vide : les boutons du message suffisent
        info.Text = emptyAlbum ? "" : "Chargement…";
        var q = search.Text.Trim(); int v = every ? 1 : view.SelectedIndex, m = every || v == 0 ? 0 : member.SelectedIndex, col = color.SelectedIndex, so = sort.SelectedIndex; var folder = cfg.Folder;
        var favs = Library.Favorites.Where(f => f.Exists).Select(f => f.ToItem()).Where(i => i.Local != null).ToList();
        var set = new HashSet<string>(inside, StringComparer.OrdinalIgnoreCase);
        try
        {
            var list = await Task.Run(() => (v == 0 ? inside.Where(System.IO.File.Exists).Select(p => new Item { Local = p }).ToList() : v == 1 ? Core.ListImages(folder) : favs)
                .Where(i => q == "" || System.IO.Path.GetFileName(i.Local!).Contains(q, StringComparison.OrdinalIgnoreCase))
                .Where(i => m == 0 || set.Contains(i.Local!) == (m == 2)).ToList(), ct);
            if (every && q == "" && folderCount != list.Count) { folderCount = list.Count; sub.Text = string.Format(L.T("{0} fond(s) d'écran"), folderCount); BuildTabs(); }
            if (col > 0 && list.Count > 0)      // couleur dominante : calculée une fois puis gardée en cache (même analyse que la galerie)
            {
                int n = list.Count; var src = list;
                var prog = new Progress<int>(d => { if (!ct.IsCancellationRequested) info.Text = L.T("Analyse des couleurs… " + d + " / " + n); });
                list = await Task.Run(() => Core.FilterByColor(src, col, ((IProgress<int>)prog).Report, ct), ct);
            }
            all = so > 0 ? await Task.Run(() => Overlay.SortLocal(list, so), ct) : list;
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
        info.Text = all.Count == 0 ? (emptyBox.IsVisible ? "" : "Aucune image ici.")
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
        if (album == null)      // « Tous » : pas de coche ; un clic range l'image dans un ou plusieurs albums
        {
            badge.Visibility = Visibility.Collapsed; tile.BorderBrush = Brushes.Transparent;
            tile.ToolTip = L.T("Ranger dans un album");
            tile.MouseLeftButtonUp += (_, _) => { Sfx.Play(Sfx.Kind.Clic); new AlbumWindow(cfg, file) { Owner = this }.ShowDialog(); BuildTabs(); };
            _ = LoadThumb();
            return tile;
        }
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
            Save(); Mark(); BuildTabs(); sub.Text = Count(list.Count);      // la tuile reste affichée : un second clic annule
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

    static Window Popup(Window owner, Config cfg)
    {
        var w = new Window { Owner = owner, Title = "Jirynum", Width = 400, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        MainWindow.Paint(w, Theme.From(owner is AlbumManager or FavWindow ? Theme.GalleryLook(cfg) : Theme.SettingsLook(cfg)));
        return w;
    }

    /// <summary>« Tu es sûr ? » avant une suppression ; fermer la fenêtre ou Échap = non.</summary>
    internal static bool Confirm(Window owner, Config cfg, string question, string action = "Supprimer")
    {
        var w = Popup(owner, cfg);
        var sp = new StackPanel { Margin = new Thickness(24) };
        sp.Children.Add(new TextBlock { Text = question, FontSize = 16, TextWrapping = TextWrapping.Wrap });
        var yes = MainWindow.Btn(action); var no = MainWindow.Btn("Annuler");
        yes.Background = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)); yes.Foreground = Brushes.White; yes.Margin = new Thickness(0, 0, 8, 0);
        bool res = false;
        yes.Click += (_, _) => { res = true; w.Close(); }; no.IsCancel = true;
        sp.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { yes, no } });
        w.Content = sp; w.Loaded += (_, _) => no.Focus();
        w.ShowDialog();
        return res;
    }

    /// <summary>Petite fenêtre de saisie (nom d'album) ; null si annulée ou vide.</summary>
    internal static string? Ask(Window owner, Config cfg, string title, string initial)
    {
        var w = Popup(owner, cfg);
        var sp = new StackPanel { Margin = new Thickness(24) };
        sp.Children.Add(new TextBlock { Text = L.T(title), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });
        var tb = new TextBox { Text = initial, MaxLength = 40 };
        System.Windows.Automation.AutomationProperties.SetName(tb, L.T(title));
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