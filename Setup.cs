using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace WallSwitch;

/// <summary>Assistant d'installation : c'est l'exe publié lui-même, lancé hors de son dossier d'installation (ou avec --installer).
/// Copie l'exe, crée les raccourcis, écrit config.json et l'entrée « Applications installées ». --desinstaller fait l'inverse.</summary>
class Setup : Window
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Jirynum";
    static string DesktopLnk => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Jirynum.lnk");
    static string StartLnk => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Jirynum.lnk");

    /// <summary>Exe publié (un seul fichier) qui ne tourne pas depuis le dossier installé. Depuis bin\Debug, Assembly.Location n'est pas vide : comportement normal.</summary>
#pragma warning disable IL3000      // voulu : Location vide = exe publié en un seul fichier
    public static bool Needed(Config c) =>
        string.IsNullOrEmpty(typeof(Setup).Assembly.Location) &&
        !string.Equals(Path.GetDirectoryName(Environment.ProcessPath), c.InstallDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
#pragma warning restore IL3000

    readonly Config cfg;
    readonly Color accent;
    readonly TextBlock heading = new() { FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
    readonly TextBlock sub = MainWindow.Small(new TextBlock { Margin = new Thickness(0, 0, 0, 18) });
    readonly ContentControl body = new();
    readonly Button back = MainWindow.Btn("Précédent"), next = MainWindow.Btn("Suivant"), skip = MainWindow.Btn("Passer"), cancel = MainWindow.Btn("Annuler");
    readonly TextBox dir = new() { Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Jirynum") };
    readonly CheckBox desk = MainWindow.Switch(), start = MainWindow.Switch(), run = MainWindow.Switch(), launch = new() { Content = L.T("Lancer Jirynum"), IsChecked = true };
    readonly TextBox folder = new();
    readonly CheckBox[] packs;
    readonly TextBox whKey = new(), pxKey = new();
    readonly ProgressBar bar = new() { Height = 6, Margin = new Thickness(0, 12, 0, 0), IsIndeterminate = true };
    readonly TextBlock state = new() { TextWrapping = TextWrapping.Wrap };
    readonly CancellationTokenSource cts = new();
    readonly UIElement?[] built = new UIElement?[6];      // pages 0 à 5 construites une fois : leurs champs ne peuvent avoir qu'un parent
    int page;
    bool installing, done;
    string exe = "";

    public Setup(Config c)
    {
        cfg = c;
        var look = Theme.Default(0);
        accent = Theme.From(look).Accent;
        MainWindow.Paint(this, Theme.From(look));
        Title = L.T("Installation de Jirynum");
        Width = 640; Height = 520; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        foreach (var s in new[] { desk, start, run }) s.IsChecked = true;
        AutomationName(desk, "Raccourci sur le Bureau"); AutomationName(start, "Menu Démarrer"); AutomationName(run, "Lancer au démarrage de Windows");
        AutomationName(dir, "Emplacement"); AutomationName(folder, "Dossier de fonds d'écran"); AutomationName(whKey, "Clé Wallhaven"); AutomationName(pxKey, "Clé Pexels");
        folder.Text = c.Folder == Core.DefaultFolder ? "" : c.Folder;
        whKey.Text = c.GetKey("Wallhaven"); pxKey.Text = c.GetKey("Pexels");
        packs = Core.Packs.Select((p, i) => new CheckBox { Content = $"{p}  ·  ≈ {Walls.Mo(Core.PackSizes[i])}", IsChecked = i < Core.DefaultPacks, Margin = new Thickness(0, 4, 0, 0) }).ToArray();

        var foot = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
        DockPanel.SetDock(back, Dock.Left);
        foreach (var b in new[] { next, skip, cancel }) { DockPanel.SetDock(b, Dock.Right); b.Margin = new Thickness(8, 0, 0, 0); }
        foot.Children.Add(back); foot.Children.Add(next); foot.Children.Add(skip); foot.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(32, 24, 32, 24) };
        DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
        var head = new StackPanel(); head.Children.Add(heading); head.Children.Add(sub);
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        root.Children.Add(body);
        Content = root;

        back.Click += (_, _) => Go(page - 1);
        next.Click += async (_, _) => { if (done) Finish(); else if (page == 6) await Install(); else Go(page + 1); };
        skip.Click += (_, _) => { if (page == 4) foreach (var p in packs) p.IsChecked = false; if (page == 5) { whKey.Text = pxKey.Text = ""; } Go(page + 1); };
        cancel.Click += (_, _) => Close();
        Closing += (_, e) =>
        {
            if (done) return;
            if (MessageBox.Show(this, L.T(installing ? "Arrêter l'installation ?" : "Quitter l'installation ?"), "Jirynum", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) e.Cancel = true;
            else cts.Cancel();
        };
        Go(0);
    }

    static void AutomationName(UIElement e, string n) => System.Windows.Automation.AutomationProperties.SetName(e, L.T(n));

    void Go(int p)
    {
        if (p == 2 && !ValidDir()) return;
        page = p;
        var (h, s, content) = p switch
        {
            0 => ("Bienvenue", "Jirynum change ton fond d'écran : images, vidéos, fonds en ligne et Wallpaper Engine, depuis une galerie qui s'ouvre d'un raccourci.", built[0] ??= Welcome()),
            1 => ("Emplacement", "Dossier où Jirynum sera installé. Aucun droit administrateur n'est demandé.", built[1] ??= Browse(dir, "Emplacement de Jirynum")),
            2 => ("Raccourcis", "Où retrouver Jirynum.", built[2] ??= Rows(("Raccourci sur le Bureau", desk), ("Menu Démarrer", start), ("Lancer au démarrage de Windows", run))),
            3 => ("Dossier de fonds d'écran", "Laisse vide pour créer " + Core.DefaultFolder + ".", built[3] ??= Browse(folder, "Dossier de fonds d'écran")),
            4 => ("Installer des collections ?", "Des fonds d'écran gratuits venant de GitHub, téléchargés dans ton dossier de fonds.", built[4] ??= Scroll(packs)),
            5 => ("Clés API", "Facultatives : Wallhaven marche sans clé, Pexels en demande une gratuite.", built[5] ??= Keys()),
            6 => ("Prêt à installer", "Vérifie, puis clique sur Installer.", Summary()),
            _ => ("Installation", "", (UIElement)Progress()),
        };
        heading.Text = L.T(h); sub.Text = L.T(s); body.Content = content;
        back.Visibility = p is > 0 and < 7 ? Visibility.Visible : Visibility.Hidden;
        skip.Visibility = p is 4 or 5 ? Visibility.Visible : Visibility.Collapsed;
        next.Content = L.T(p == 6 ? "Installer" : "Suivant");
    }

    UIElement Welcome()
    {
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new Image { Source = MainWindow.LogoImage(), Width = 96, Height = 96 });
        sp.Children.Add(new TextBlock { Text = "Jirynum", FontSize = 30, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) });
        return sp;
    }

    UIElement Browse(TextBox tb, string title)
    {
        var b = MainWindow.Btn("Parcourir…"); b.Margin = new Thickness(8, 0, 0, 0);
        b.Click += (_, _) => { var d = new OpenFolderDialog { Title = L.T(title) }; if (d.ShowDialog(this) == true) tb.Text = title.StartsWith("Emplacement") ? Path.Combine(d.FolderName, "Jirynum") : d.FolderName; };
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); row.Children.Add(tb);
        return row;
    }

    static UIElement Rows(params (string Label, CheckBox Box)[] rows)
    {
        var sp = new StackPanel();
        foreach (var (label, box) in rows)
        {
            var r = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            DockPanel.SetDock(box, Dock.Right); r.Children.Add(box);
            r.Children.Add(new TextBlock { Text = L.T(label), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(r);
        }
        return sp;
    }

    static UIElement Scroll(IEnumerable<UIElement> items)
    {
        var sp = new StackPanel();
        foreach (var e in items) sp.Children.Add(e);
        return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    UIElement Keys()
    {
        var sp = new StackPanel();
        foreach (var (name, tb) in new[] { ("Wallhaven", whKey), ("Pexels", pxKey) })
        {
            var url = Core.Sources.First(s => s.Name == name).Url;
            var get = MainWindow.Btn("Obtenir une clé"); get.Margin = new Thickness(8, 0, 0, 0);
            AutomationName(get, "Obtenir une clé " + name);
            get.Click += (_, _) => { try { Core.OpenUrl(url); } catch { } };
            sp.Children.Add(new TextBlock { Text = L.T("Clé " + name), Margin = new Thickness(0, 0, 0, 4) });
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            DockPanel.SetDock(get, Dock.Right); row.Children.Add(get); row.Children.Add(tb);
            sp.Children.Add(row);
        }
        return sp;
    }

    UIElement Summary()
    {
        var n = packs.Count(p => p.IsChecked == true);
        var lines = new[]
        {
            L.T("Emplacement : " + dir.Text.Trim()),
            L.T("Fonds d'écran : " + (folder.Text.Trim() == "" ? Core.DefaultFolder : folder.Text.Trim())),
            L.T("Collections : " + n),
            L.T("Clés API : " + new[] { whKey, pxKey }.Count(k => k.Text.Trim() != "")),
        };
        return new TextBlock { Text = string.Join("\n", lines), LineHeight = 26, TextWrapping = TextWrapping.Wrap };
    }

    UIElement Progress()
    {
        (state.Parent as Panel)?.Children.Clear();      // nouvel essai après un échec : la page est reconstruite
        var sp = new StackPanel();
        sp.Children.Add(state); sp.Children.Add(bar);
        launch.Visibility = Visibility.Collapsed; launch.Margin = new Thickness(0, 18, 0, 0);
        sp.Children.Add(launch);
        return sp;
    }

    bool ValidDir()
    {
        try { if (Path.IsPathFullyQualified(dir.Text.Trim())) return true; } catch { }
        MessageBox.Show(this, L.T("Choisis un dossier complet, par exemple C:\\Programmes\\Jirynum."), "Jirynum", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    async Task Install()
    {
        if (!ValidDir()) return;
        installing = true; Go(7);
        foreach (var b in new[] { back, next, skip }) b.Visibility = Visibility.Hidden;
        var target = dir.Text.Trim();
        exe = Path.Combine(target, "Jirynum.exe");
        try
        {
            state.Text = L.T("Copie de Jirynum…");
            await Task.Run(() =>
            {
                Directory.CreateDirectory(target);
                if (!string.Equals(Environment.ProcessPath, exe, StringComparison.OrdinalIgnoreCase))
                {
                    StopOthers(exe);      // mise à jour : l'ancienne version ouverte bloquerait la copie
                    File.Copy(Environment.ProcessPath!, exe, true);
                }
            });

            state.Text = L.T("Réglages…");
            cfg.Folder = folder.Text.Trim() == "" ? Core.DefaultFolder : folder.Text.Trim();
            Directory.CreateDirectory(cfg.Folder);
            cfg.SetKey("Wallhaven", whKey.Text.Trim()); cfg.SetKey("Pexels", pxKey.Text.Trim());
            cfg.FirstRunDone = cfg.PacksAsked = true;
            cfg.Startup = run.IsChecked == true;
            cfg.InstallDir = target;
            cfg.Save();

            var ico = MainWindow.LogoIco();
            if (desk.IsChecked == true) Core.MakeShortcut(DesktopLnk, ico, exe);
            if (start.IsChecked == true) Core.MakeShortcut(StartLnk, ico, exe);
            if (run.IsChecked == true) Core.SetStartup(true, exe);
            if (Environment.GetEnvironmentVariable("WALLSWITCH_SANS_REGISTRE") != "1")      // tests : rien dans « Applications installées »
                using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    k.SetValue("DisplayName", "Jirynum"); k.SetValue("DisplayVersion", Version); k.SetValue("Publisher", "Jirynum");
                    k.SetValue("DisplayIcon", exe); k.SetValue("InstallLocation", target);
                    k.SetValue("UninstallString", "\"" + exe + "\" --desinstaller");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
                }

            var chosen = Core.Packs.Where((p, i) => packs[i].IsChecked == true).ToList();
            var errors = new List<string>();
            for (int i = 0; i < chosen.Count && !cts.IsCancellationRequested; i++)
            {
                string step = $"{i + 1} / {chosen.Count} · {chosen[i]}";
                var prog = new Progress<Core.PackProgress>(pp =>
                {
                    bar.IsIndeterminate = pp.Total <= 0;
                    bar.Value = pp.Total > 0 ? 100.0 * pp.Done / pp.Total : 0;
                    state.Text = L.T("Collection " + step + (pp.Extracting ? " : extraction des images…" : " : téléchargement…"));
                });
                try { await Core.DownloadPack(chosen[i], cfg.Folder, ((IProgress<Core.PackProgress>)prog).Report, cts.Token); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Log.Ex("Collection " + chosen[i], ex); errors.Add(chosen[i]); }
            }
            done = true;
            heading.Text = L.T("Jirynum est installé");
            state.Text = errors.Count > 0 ? L.T("Collections non téléchargées : " + string.Join(", ", errors) + ". Réessaie depuis Paramètres › Fonds d'écran.") : "";
            bar.Visibility = Visibility.Collapsed; launch.Visibility = Visibility.Visible;
            next.Content = L.T("Terminer"); next.Visibility = Visibility.Visible; cancel.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log.Ex("Installation", ex);
            state.Text = L.T("Installation impossible : " + ex.Message);
            bar.Visibility = Visibility.Collapsed; back.Visibility = next.Visibility = Visibility.Visible; next.Content = L.T("Installer");
            page = 6;
        }
        finally { installing = false; }
    }

    void Finish()
    {
        if (launch.IsChecked == true) try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Log.Ex("Lancement", ex); }
        Close();
    }

    /// <summary>Ferme les autres WallSwitch qui tournent depuis ce fichier.</summary>
    static void StopOthers(string path)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            using (p)
                try { if (p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } } catch { }
    }

    /// <summary>WallSwitch.exe --desinstaller : raccourcis, démarrage et entrée Windows retirés, l'exe effacé après la fermeture ; réglages effacés seulement si on le demande.</summary>
    public static void Uninstall(Config c)
    {
        var self = Environment.ProcessPath!; var installed = c.InstallDir.TrimEnd('\\');
        if (MessageBox.Show(L.T("Désinstaller Jirynum ?"), "Jirynum", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        StopOthers(self);
        Widgets.RestoreIcons(Config.Load());      // l'appli vient d'être arrêtée net : les icônes du bureau qu'elle cachait reviennent
        foreach (var lnk in new[] { DesktopLnk, StartLnk })      // seulement nos raccourcis : ceux qui visent cet exe
            if (File.Exists(lnk) && string.Equals(Core.ShortcutTarget(lnk), self, StringComparison.OrdinalIgnoreCase)) File.Delete(lnk);
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            if (k?.GetValue("WallSwitch") is string v && v.Contains(self, StringComparison.OrdinalIgnoreCase)) k.DeleteValue("WallSwitch", false);
        if (Environment.GetEnvironmentVariable("WALLSWITCH_SANS_REGISTRE") != "1") { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); Core.RemoveDesktopMenu(self); }
        if (MessageBox.Show(L.T("Effacer aussi les réglages, les favoris et l'historique ?\nTes images ne sont pas touchées."), "Jirynum", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            try { Directory.Delete(Core.AppDir, true); } catch (Exception ex) { Log.Ex("Désinstallation", ex); }
        else { c.InstallDir = ""; try { c.Save(); } catch { } }
        MessageBox.Show(L.T("Jirynum a été désinstallé."), "Jirynum", MessageBoxButton.OK, MessageBoxImage.Information);
        // L'exe ne peut pas s'effacer lui-même : cmd attend 2 s qu'il soit fermé (lancé après le dernier message, juste avant la sortie)
        var d = Path.GetDirectoryName(self)!;
        if (string.Equals(d, installed, StringComparison.OrdinalIgnoreCase))      // jamais l'exe de développement
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 > nul & del /f /q \"{self}\" & rmdir \"{d}\"") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
    }

    // ── Mises à jour : dernière release GitHub, seulement pour la copie installée ──
    public static string Version { get { var v = typeof(Setup).Assembly.GetName().Version!; return $"{v.Major}.{v.Minor}.{v.Build}"; } }
    public static string? Available { get; private set; }      // « 1.2.0 » quand une version plus récente est publiée
    static string assetUrl = "";
    public static event Action? Found;
    public static Action Quit = () => { };

    /// <summary>Lancé depuis le dossier d'installation enregistré (jamais depuis bin\Debug).</summary>
    public static bool Installed(Config c) =>
        c.InstallDir != "" && string.Equals(Path.GetDirectoryName(Environment.ProcessPath), c.InstallDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public static async Task Check(Config c)
    {
        if (!Installed(c)) return;
        try
        {
            string tag; string url = "";
            if (Environment.GetEnvironmentVariable("WALLSWITCH_VERSION_DISTANTE") is { Length: > 0 } fake) tag = fake;      // tests
            else
            {
                using var doc = System.Text.Json.JsonDocument.Parse(await Core.Http.GetStringAsync("https://api.github.com/repos/ilshark3/jirynum-app/releases/latest"));
                tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
                foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
                    if (a.GetProperty("name").GetString() is { } n && (n.Equals("Jirynum.exe", StringComparison.OrdinalIgnoreCase) || n.Equals("jirynum-" + tag.TrimStart('v', 'V') + ".exe", StringComparison.OrdinalIgnoreCase))) url = a.GetProperty("browser_download_url").GetString() ?? "";
                if (url == "") return;
            }
            if (!System.Version.TryParse(tag.TrimStart('v', 'V'), out var remote) || remote <= System.Version.Parse(Version)) return;
            Available = tag.TrimStart('v', 'V'); assetUrl = url;
            Log.Write("Mise à jour disponible : " + Available);
            Found?.Invoke();
        }
        catch (Exception ex) { Log.Write("Vérification des mises à jour impossible : " + ex.Message); }
    }

    /// <summary>Télécharge le nouvel exe dans %TEMP%, le lance en --mettre-a-jour, puis quitte.</summary>
    public static async Task Apply()
    {
        try
        {
            var tmp = Path.Combine(Path.GetTempPath(), "Jirynum-" + Available + ".exe");
            using (var s = await Core.Big.GetStreamAsync(assetUrl))
            using (var o = File.Create(tmp)) await s.CopyToAsync(o);
            Process.Start(new ProcessStartInfo(tmp, "--mettre-a-jour") { UseShellExecute = false })?.Dispose();
            Quit();
        }
        catch (Exception ex) { Log.Ex("Mise à jour", ex); MessageBox.Show(L.T("Mise à jour impossible : " + ex.Message), "Jirynum", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // Résumé montré après la mise à jour : à réécrire à chaque version (numéro différent de celui de l'exe : liste cachée, jamais de vieilles nouveautés)
    static readonly (string Version, string[] Lines) News = ("1.3.0", new[]
    {
        "Lecteur de musique sur le bureau : pochette, progression cliquable, volume à la molette",
        "Météo de ta ville avec les prévisions, pluie et neige animées",
        "Widgets personnalisables un par un : styles, couleurs, police, arrondi",
        "Quatre interfaces au choix dans Apparence, avec ou sans fond flouté",
    });

    /// <summary>Après une mise à jour : petite fenêtre « Jirynum est à jour » au-dessus des paramètres, avec les nouveautés en bref.</summary>
    public static void ShowUpdated(Window owner, Config cfg)
    {
        var w = new Window { Owner = owner, Title = "Jirynum", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        MainWindow.Paint(w, Theme.From(Theme.SettingsLook(cfg)));
        var sp = new StackPanel { Margin = new Thickness(28, 20, 28, 24) };
        var check = MainWindow.Glyph("\uE73E", 22); check.SetResourceReference(TextBlock.ForegroundProperty, "WsOnAccent");
        var badge = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(24), Child = check, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) };
        badge.SetResourceReference(Border.BackgroundProperty, "WsAccent");
        sp.Children.Add(badge);
        sp.Children.Add(new TextBlock { Text = L.T("Jirynum est à jour"), FontSize = 24, FontWeight = FontWeights.SemiBold });
        sp.Children.Add(MainWindow.Small(new TextBlock { Text = "Version " + Version }));
        if (News.Version == Version)
        {
            sp.Children.Add(new TextBlock { Text = L.T("Nouveautés"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 4) });
            foreach (var n in News.Lines)
            {
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 7, 12, 0), VerticalAlignment = VerticalAlignment.Top };
                dot.SetResourceReference(Border.BackgroundProperty, "WsAccent");
                row.Children.Add(dot); row.Children.Add(new TextBlock { Text = L.T(n), TextWrapping = TextWrapping.Wrap });
                sp.Children.Add(row);
            }
        }
        var ok = MainWindow.Btn("Fermer");
        ok.IsDefault = ok.IsCancel = true; ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0, 24, 0, 0);
        ok.SetResourceReference(Control.BackgroundProperty, "WsAccent"); ok.SetResourceReference(Control.ForegroundProperty, "WsOnAccent");
        ok.Click += (_, _) => w.Close();
        sp.Children.Add(ok);
        w.Content = sp;
        w.ShowDialog();
    }

    /// <summary>WallSwitch.exe --mettre-a-jour : remplace la copie installée par cet exe, puis la relance.</summary>
    public static void SelfUpdate(Config c)
    {
        if (c.InstallDir == "") return;
        var target = Path.Combine(c.InstallDir, "Jirynum.exe");
        for (int i = 0; ; i++)
            try { StopOthers(target); File.Copy(Environment.ProcessPath!, target, true); break; }
            catch (Exception ex) when (i < 2) { Log.Write("Mise à jour, nouvel essai : " + ex.Message); Thread.Sleep(1000); }
            catch (Exception ex) { Log.Ex("Mise à jour", ex); return; }
        if (Environment.GetEnvironmentVariable("WALLSWITCH_SANS_REGISTRE") != "1")
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey, true)) k?.SetValue("DisplayVersion", Version);
        Log.Write("Mis à jour en " + Version);
        Process.Start(new ProcessStartInfo(target, "--mis-a-jour") { UseShellExecute = true })?.Dispose();      // rouvre les paramètres avec le résumé (ShowUpdated)
    }
}