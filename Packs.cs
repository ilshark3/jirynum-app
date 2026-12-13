using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace WallSwitch;

/// <summary>Propose de télécharger des collections de fonds d'écran (dépôts GitHub) dans le dossier local. Affichée au premier lancement, puis depuis les paramètres.</summary>
class PackWindow : Window
{
    readonly Config cfg;
    readonly CheckBox[] boxes;
    readonly TextBlock info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0), MinHeight = 20 };
    readonly ProgressBar bar = new() { Minimum = 0, Maximum = 100, Height = 6, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBlock detail = new() { Opacity = .75, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    readonly Button go = new() { Content = L.T("Télécharger"), Padding = new Thickness(20, 6, 20, 6), Margin = new Thickness(0, 0, 8, 0) };
    readonly Button later = new() { Content = L.T("Plus tard"), Padding = new Thickness(20, 6, 20, 6) };
    readonly List<Action> refresh = new();
    readonly TextBlock need = new() { Opacity = .6, Margin = new Thickness(0, 6, 0, 0) };
    CancellationTokenSource? cts;
    bool working;

    public PackWindow(Config c)
    {
        cfg = c;
        MainWindow.Paint(this, Theme.From(Theme.SettingsLook(c)));      // mêmes couleurs que les paramètres
        Title = L.T("WallSwitch – Fonds d'écran locaux");
        L.Hook(info); L.Hook(detail);
        Width = 680; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;      // 680 : nom du dépôt, état et deux boutons sur une ligne
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = true;

        var sp = new StackPanel { Margin = new Thickness(24) };
        sp.Children.Add(new TextBlock { Text = L.T("Ajouter des fonds d'écran locaux ?"), FontSize = 20, FontWeight = FontWeights.SemiBold });
        sp.Children.Add(new TextBlock
        {
            Text = L.T("Télécharge des collections dans ton dossier de fonds. Seules les images sont gardées."),
            TextWrapping = TextWrapping.Wrap, Opacity = .8, Margin = new Thickness(0, 8, 0, 8)
        });
        boxes = Core.Packs.Select((p, i) =>
        {
            var cb = new CheckBox { Content = p, VerticalAlignment = VerticalAlignment.Center };
            var state = new TextBlock { Opacity = .6, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var del = new Button { Content = L.T("Désinstaller"), Padding = new Thickness(12, 3, 12, 3) };
            var upd = new Button { Content = L.T("Mettre à jour"), Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0) };
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(upd, Dock.Right); DockPanel.SetDock(state, Dock.Right);
            row.Children.Add(del); row.Children.Add(upd); row.Children.Add(state); row.Children.Add(cb);
            upd.Click += async (_, _) => await Run(new() { p });      // retélécharge l'archive, n'ajoute que les nouvelles images
            void Refresh()
            {
                int n = Installed(p);
                state.Text = n > 0 ? L.T("Installé · " + n + " images") : cb.IsChecked == true ? "≈ " + Size(Core.PackSizes[i]) : "";
                del.Visibility = upd.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
                cb.IsChecked = n == 0 && i < Core.DefaultPacks && !cfg.PacksAsked;
                cb.IsEnabled = n == 0;      // déjà installée : on ne peut que la désinstaller
            }
            cb.Checked += (_, _) => { Refresh2(); Total(); }; cb.Unchecked += (_, _) => { Refresh2(); Total(); };
            void Refresh2() { if (Installed(p) == 0) state.Text = cb.IsChecked == true ? "≈ " + Size(Core.PackSizes[i]) : ""; }
            del.Click += async (_, _) =>
            {
                if (working) return;
                var dir = Dir(p);
                if (MessageBox.Show(this, L.T("Mettre le dossier « " + dir + " » à la corbeille ?"), "WallSwitch", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                del.IsEnabled = false;
                bool ok = await Task.Run(() => Walls.Recycle(new[] { dir }));
                info.Text = ok ? L.T("✓ " + p + " désinstallé.") : L.T("Suppression impossible (fichier utilisé ?)");
                del.IsEnabled = true; Refresh();
            };
            Refresh(); refresh.Add(Refresh);
            sp.Children.Add(row);
            return cb;
        }).ToArray();
        sp.Children.Add(new TextBlock { Text = L.T("Destination : " + cfg.Folder), Opacity = .6, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(need);
        Total();
        sp.Children.Add(info); sp.Children.Add(bar); sp.Children.Add(detail);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(go); row.Children.Add(later);
        sp.Children.Add(row);
        Content = sp;

        go.Click += async (_, _) => await Run();
        later.Click += (_, _) => Close();
        Closing += (_, _) => cts?.Cancel();
        Closed += (_, _) => { cfg.PacksAsked = true; try { cfg.Save(); } catch { } };      // la question n'est posée qu'une fois
    }

    async Task Run(List<string>? update = null)
    {
        if (working) return;
        var chosen = update ?? Core.Packs.Where((p, i) => boxes[i].IsChecked == true && Installed(p) == 0).ToList();
        if (chosen.Count == 0) { Close(); return; }
        working = true; go.IsEnabled = false; foreach (var b in boxes) b.IsEnabled = false;
        bar.Visibility = Visibility.Visible; detail.Visibility = Visibility.Visible;
        later.Content = L.T("Annuler");
        cts = new CancellationTokenSource();
        int total = 0; var errors = new List<string>();
        for (int i = 0; i < chosen.Count; i++)
        {
            var repo = chosen[i];
            string step = chosen.Count > 1 ? $"Collection {i + 1} / {chosen.Count} · " : "";
            var progress = new Progress<Core.PackProgress>(pp => Show(step, pp));      // reçu sur le thread de l'interface
            try { total += await Core.DownloadPack(repo, cfg.Folder, ((IProgress<Core.PackProgress>)progress).Report, cts.Token); }
            catch (OperationCanceledException) { info.Text = "Annulé."; break; }
            catch (Exception ex) { Log.Ex("Collection " + repo, ex); errors.Add(repo + " : " + ex.Message); }
        }
        bar.Visibility = Visibility.Collapsed; detail.Visibility = Visibility.Collapsed;
        info.Text = errors.Count > 0 ? "Terminé avec des erreurs :\n" + string.Join("\n", errors) : cts.IsCancellationRequested ? "Annulé." : total == 0 ? "Déjà à jour : aucune nouvelle image." : total + " image(s) ajoutée(s). Ouvre la galerie pour les voir.";
        working = false; later.Content = L.T("Fermer"); go.IsEnabled = true; foreach (var b in boxes) b.IsEnabled = true;
        foreach (var r in refresh) r();
    }

    string Dir(string repo) => System.IO.Path.Combine(cfg.Folder, Core.PackFolder(repo));
    int Installed(string repo) { try { return Directory.Exists(Dir(repo)) ? Core.ImageFiles(Dir(repo)).Count() : 0; } catch { return 0; } }

    /// <summary>Place que prendront les collections cochées et pas encore installées (les images déjà là sont gardées).</summary>
    void Total()
    {
        if (boxes == null) return;      // pendant la construction des lignes
        long sum = Core.Packs.Select((p, i) => boxes[i].IsChecked == true && Installed(p) == 0 ? Core.PackSizes[i] : 0).Sum();
        need.Text = L.T("Espace nécessaire : ≈ " + Size(sum));
        need.Visibility = sum > 0 ? Visibility.Visible : Visibility.Collapsed;      // rien de coché : pas de ligne
    }

    static string Size(double b) => b >= 1 << 30 ? (b / (1 << 30)).ToString("0.00") + (L.En ? " GB" : " Go") : (b / 1048576).ToString("0.0") + (L.En ? " MB" : " Mo");

    /// <summary>Barre de progression + vitesse + temps restant. Si la taille est inconnue, la barre défile en continu.</summary>
    void Show(string step, Core.PackProgress p)
    {
        if (!working) return;
        if (p.Extracting)
        {
            info.Text = step + p.Name + " : extraction des images…";
            bar.IsIndeterminate = p.Total <= 0;
            bar.Value = p.Total > 0 ? 100.0 * p.Done / p.Total : 0;
            detail.Text = p.Total > 0 ? $"{p.Done} / {p.Total} images" : "";
            return;
        }
        info.Text = step + p.Name + " : téléchargement…";
        if (p.Total > 0)
        {
            bar.IsIndeterminate = false;
            bar.Value = Math.Min(99.5, 100.0 * p.Done / p.Total);
        }
        else bar.IsIndeterminate = true;
        var parts = new List<string> { Size(p.Done) + (p.Total > 0 ? " / " + (p.Estimated ? "≈ " : "") + Size(p.Total) : "") };
        if (p.Total > 0) parts.Add((100.0 * p.Done / p.Total).ToString("0") + " %");
        if (p.BytesPerSec > 0)
        {
            parts.Add(Size(p.BytesPerSec) + "/s");
            if (p.Total > p.Done)
            {
                var left = TimeSpan.FromSeconds((p.Total - p.Done) / p.BytesPerSec);
                parts.Add("reste " + (left.TotalHours >= 1 ? $"{(int)left.TotalHours} h {left.Minutes:00}" : left.TotalMinutes >= 1 ? $"{(int)left.TotalMinutes} min {left.Seconds:00} s" : $"{left.Seconds} s"));
            }
        }
        else if (p.Done == 0) parts[0] = "Connexion à GitHub…";
        detail.Text = string.Join("  ·  ", parts);
    }
}
