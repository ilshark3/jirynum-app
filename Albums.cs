using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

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
