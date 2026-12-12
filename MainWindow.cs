using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WallSwitch;

/// <summary>Fenêtre des paramètres. Les réglages (contrôles et pages) sont décrits une seule fois ;
/// chaque style visuel (Theme.Styles) a sa mise en page (RenderCyber, RenderVerre…). L'apparence s'applique en direct (Preview).</summary>
class MainWindow : Window
{
    // Description des pages : un réglage = titre, description (texte ou TextBlock mis à jour), contrôle, large ou non
    record Item(string Title, object? Desc, UIElement? Ctrl, bool Wide = false);
    record Section(string Title, string Glyph, Item[] Items, string? Note = null, bool Editor = false);      // Editor : visible seulement quand l'éditeur de thème est ouvert
    record PageDef(string Name, string Glyph, Section[] Sections);

    static readonly int[] Intervals = { 5, 10, 15, 30, 60, 120, 240, 720, 1440 };
    static readonly int[] CacheSizes = { 100, 250, 500, 1000, 2000, 5000 };
    static readonly string[] Swatches = { "#FFFFFF", "#181822", "#0C0C0E", "#F3F4F8", "#2B2B36", "#0078D4", "#8764B8", "#E3008C", "#10893E", "#FF8C00" };
    const string Icons = "Segoe Fluent Icons, Segoe MDL2 Assets";

    readonly Config cfg;
    readonly HotkeyHost hotkeys;
    readonly Rotation rot;
    readonly TextBox weFolder = new(), folder = new();
    readonly TextBlock weInfo = new(), info = new(), cacheInfo = new();
    readonly ComboBox blur = Combo(), style = Combo(), fit = Combo();
    readonly CheckBox startup = Switch(), accent = Switch();
    readonly TextBlock msg = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly Dictionary<string, TextBox> keys = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    int infoVer;

    // Rotation
    readonly CheckBox rotOn = Switch(), rotShuffle = Switch(), rotPerScreen = Switch(), dayNight = Switch();
    readonly ComboBox rotEvery = Combo(), rotSrc = Combo(), minRes = Combo(), orient = Combo(), cacheMax = Combo();
    readonly TextBox dayFolder = new(), nightFolder = new();
    readonly TextBox dayStart = new() { Width = 70, TextAlignment = TextAlignment.Center }, nightStart = new() { Width = 70, TextAlignment = TextAlignment.Center };

    // Doublons
    readonly TextBlock dupInfo = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    readonly Button dupDelete = new() { Content = "Mettre les doublons à la corbeille", Padding = new Thickness(14, 5, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    List<List<string>>? dups;
    CancellationTokenSource? dupCts;

    // Apparence : « look » est le thème en cours de modification (aperçu en direct, gardé par « Enregistrer »).
    // « other » est l'autre thème quand galerie et paramètres ont chacun le leur ; editGallery : l'éditeur modifie celui de la galerie.
    Look look, other;
    int current;
    bool compact, loading, same, editorOpen, editGallery;
    string rendered = "";                               // style de la mise en page affichée
    Theme cur = null!;                                  // valeurs du thème affiché (Preview)
    readonly List<Action> loaders = new();              // recopient « look » dans les contrôles d'apparence
    readonly HashSet<TextBox> badColors = new();
    readonly CheckBox compactBox = Switch(), sameBox = Switch();
    readonly TextBox themeName = new() { MinWidth = 220 };
    readonly TextBlock contrast = new() { TextWrapping = TextWrapping.Wrap };
    readonly StackPanel pickers = new();                // vignettes des styles et des thèmes
    readonly StackPanel editorRow = new() { Orientation = Orientation.Horizontal };
    readonly Button editorBtn = Btn("Créer un thème");
    readonly ComboBox editTarget = Combo();
    PageDef[] pages = Array.Empty<PageDef>();

    Look SLook => editGallery ? other : look;           // thème des paramètres
    Look GLook => same ? look : editGallery ? look : other;      // thème de la galerie

    // ---------- Petites briques ----------
    static ComboBox Combo() => new() { MinWidth = 220 };
    static Button Btn(string t) => new() { Content = t, Padding = new Thickness(14, 5, 14, 5) };
    static T Res<T>(T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }
    static TextBlock Small(TextBlock tb)
    {
        tb.TextWrapping = TextWrapping.Wrap;
        if (tb.Margin == default) tb.Margin = new Thickness(0, 2, 0, 0);      // une marge donnée par l'appelant est gardée
        tb.SetResourceReference(TextBlock.ForegroundProperty, "WsText2"); tb.SetResourceReference(TextBlock.FontSizeProperty, "WsSmall");
        return tb;
    }
    static TextBlock Glyph(string g, double size) => new() { Text = g, FontFamily = new FontFamily(Icons), FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Retire un contrôle de son parent actuel : les contrôles sont réutilisés d'un design à l'autre.</summary>
    static FrameworkElement Take(UIElement e)
    {
        switch (LogicalTreeHelper.GetParent(e) ?? VisualTreeHelper.GetParent(e))
        {
            case Panel p: p.Children.Remove(e); break;
            case Decorator d: d.Child = null; break;
            case ContentControl cc: cc.Content = null; break;
        }
        return (FrameworkElement)e;
    }

    const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
    static ControlTemplate Tpl(string xaml) => (ControlTemplate)XamlReader.Parse(xaml);

    // Interrupteur : piste arrondie, pastille qui glisse, couleur d'accent quand il est activé
    static readonly ControlTemplate SwitchTpl = Tpl(
        $"<ControlTemplate {Ns} TargetType='CheckBox'><Grid Background='Transparent' Width='40' Height='20'>" +
        "<Border x:Name='track' CornerRadius='10' BorderThickness='1' Background='{DynamicResource WsField}' BorderBrush='{DynamicResource WsText2}'/>" +
        "<Ellipse x:Name='knob' Width='12' Height='12' HorizontalAlignment='Left' Margin='4,0,0,0' Fill='{DynamicResource WsText2}'/></Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='knob' Property='Width' Value='14'/><Setter TargetName='knob' Property='Height' Value='14'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='track' Property='BorderBrush' Value='{DynamicResource WsText}'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='track' Property='Background' Value='{DynamicResource WsAccent}'/>" +
        "<Setter TargetName='track' Property='BorderBrush' Value='{DynamicResource WsAccent}'/><Setter TargetName='knob' Property='Fill' Value='{DynamicResource WsOnAccent}'/>" +
        "<Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/><Setter TargetName='knob' Property='Margin' Value='0,0,4,0'/></Trigger>" +
        "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.4'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>");
    static CheckBox Switch() => new() { Template = SwitchTpl, Cursor = Cursors.Hand, MinWidth = 0, MinHeight = 0, Width = 40, Height = 20, Padding = new Thickness(0) };

    // ---------- Onglets de navigation, un modèle par style ----------
    // Cyberpunk : libellé monospace numéroté, trait d'accent à gauche
    static readonly string CyberNavXaml =
        $"<ControlTemplate {Ns} TargetType='RadioButton'><Grid Background='Transparent' Height='40'>" +
        "<Border x:Name='bg' Background='Transparent'/>" +
        "<Border x:Name='ind' Width='2' HorizontalAlignment='Left' Background='{DynamicResource WsAccent}' Visibility='Hidden'/>" +
        "<ContentPresenter x:Name='cp' Margin='18,0,8,0' VerticalAlignment='Center' TextElement.Foreground='{DynamicResource WsText2}' TextElement.FontFamily='Cascadia Mono, Consolas' TextElement.FontSize='12'/></Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Background' Value='{DynamicResource WsFieldHover}'/><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsText}'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='bg' Property='Background' Value='{DynamicResource WsField}'/><Setter TargetName='ind' Property='Visibility' Value='Visible'/><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsAccent}'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='ind' Property='Visibility' Value='Visible'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";

    // Verre : pilule, remplie d'accent quand la page est active
    static readonly string PillXaml =
        $"<ControlTemplate {Ns} TargetType='RadioButton'><Grid Background='Transparent' Margin='0,0,6,6'>" +
        "<Border x:Name='bg' CornerRadius='18' Padding='18,8' BorderThickness='1' BorderBrush='Transparent'><ContentPresenter x:Name='cp' TextElement.Foreground='{DynamicResource WsText}'/></Border></Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Background' Value='{DynamicResource WsFieldHover}'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='bg' Property='Background' Value='{DynamicResource WsAccent}'/><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsOnAccent}'/><Setter Property='FontWeight' Value='SemiBold'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bg' Property='BorderBrush' Value='{DynamicResource WsText}'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";

    // Nordique : simple texte, trait fin à gauche de la page active
    static readonly string NordNavXaml =
        $"<ControlTemplate {Ns} TargetType='RadioButton'><Grid Background='Transparent'>" +
        "<Border x:Name='ind' Width='2' HorizontalAlignment='Left' Margin='0,8' Background='{DynamicResource WsAccent}' Visibility='Hidden'/>" +
        "<ContentPresenter x:Name='cp' Margin='16,9,8,9' TextElement.Foreground='{DynamicResource WsText2}'/></Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsText}'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='ind' Property='Visibility' Value='Visible'/><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsText}'/><Setter Property='FontWeight' Value='SemiBold'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsAccent}'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";

    // Terminal : « > » devant la page active, soulignée
    static readonly string TermNavXaml =
        $"<ControlTemplate {Ns} TargetType='RadioButton'><Grid Background='Transparent'><StackPanel Orientation='Horizontal' Margin='12,6,8,6'>" +
        "<TextBlock x:Name='pre' Text='&gt; ' Foreground='{DynamicResource WsAccent}' Visibility='Hidden'/>" +
        "<Border x:Name='ul' BorderThickness='0,0,0,1' BorderBrush='Transparent'><ContentPresenter x:Name='cp' TextElement.Foreground='{DynamicResource WsText2}'/></Border></StackPanel></Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsText}'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='pre' Property='Visibility' Value='Visible'/><Setter TargetName='ul' Property='BorderBrush' Value='{DynamicResource WsAccent}'/><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsAccent}'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='ul' Property='BorderBrush' Value='{DynamicResource WsText}'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";

    // Néo-brutaliste : bloc à gros contour, rempli d'accent quand la page est active
    static readonly string BlockXaml =
        $"<ControlTemplate {Ns} TargetType='RadioButton'><Grid Margin='0,0,12,12'>" +
        "<Border x:Name='bg' Background='{DynamicResource WsPanel}' BorderThickness='3' BorderBrush='{DynamicResource WsBorder}' Padding='16,7'><ContentPresenter x:Name='cp' TextElement.Foreground='{DynamicResource WsText}' TextElement.FontWeight='Bold'/></Border></Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Background' Value='{DynamicResource WsField}'/></Trigger>" +
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='bg' Property='Background' Value='{DynamicResource WsAccent}'/><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsOnAccent}'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bg' Property='BorderThickness' Value='4'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";

    // Bouton « Enregistrer » à la couleur d'accent (Terminal : contour d'accent, rempli au survol)
    static string AccentXaml(string radius, int border, string borderBrush) =>
        $"<ControlTemplate {Ns} TargetType='Button'><Border x:Name='b' Background='{{DynamicResource WsAccent}}' BorderThickness='{border}' BorderBrush='{borderBrush}' CornerRadius='{radius}' Padding='{{TemplateBinding Padding}}'>" +
        "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' TextElement.Foreground='{DynamicResource WsOnAccent}' TextElement.FontWeight='SemiBold'/></Border><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='.9'/></Trigger>" +
        "<Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='.75'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource WsText}'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";
    static readonly string OutlineXaml =
        $"<ControlTemplate {Ns} TargetType='Button'><Border x:Name='b' Background='Transparent' BorderThickness='1' BorderBrush='{{DynamicResource WsAccent}}' Padding='{{TemplateBinding Padding}}'>" +
        "<ContentPresenter x:Name='cp' HorizontalAlignment='Center' VerticalAlignment='Center' TextElement.Foreground='{DynamicResource WsAccent}'/></Border><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource WsAccent}'/><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsOnAccent}'/></Trigger>" +
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource WsAccent}'/><Setter TargetName='cp' Property='TextElement.Foreground' Value='{DynamicResource WsOnAccent}'/></Trigger>" +
        "</ControlTemplate.Triggers></ControlTemplate>";

    Button SaveButton()
    {
        var b = new Button { Content = "Enregistrer", Padding = new Thickness(26, 9, 26, 9), Cursor = Cursors.Hand };
        switch (look.Style)
        {
            case "terminal": b.Template = Tpl(OutlineXaml); b.Content = "[ enregistrer ]"; b.Padding = new Thickness(16, 6, 16, 6); break;
            case "brutal": b.Template = Tpl(AccentXaml("0", 3, "{DynamicResource WsBorder}")); b.Effect = Hard(5); break;
            case "verre": b.Template = Tpl(AccentXaml("22", 2, "Transparent")); b.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Direction = 270, Opacity = .3 }; break;
            default: b.Template = Tpl(AccentXaml("{DynamicResource WsButtonRadius}", 2, "Transparent")); break;
        }
        b.Click += (_, _) => Save();
        return b;
    }

    // Vignette cliquable (style ou thème)
    static readonly ControlTemplate TileTpl = Tpl($"<ControlTemplate {Ns} TargetType='Button'><ContentPresenter x:Name='cp'/><ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='cp' Property='Opacity' Value='.88'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");

    RadioButton Tab(string xaml, object content, int i, string name)
    {
        var rb = new RadioButton { Template = Tpl(xaml), Content = content, GroupName = "pages", IsChecked = i == current, Cursor = Cursors.Hand, FocusVisualStyle = null,
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };      // le style Fluent impose une largeur minimale
        AutomationProperties.SetName(rb, name);
        rb.Checked += (_, _) => { current = i; Dispatcher.BeginInvoke(Render); };      // différé : l'onglet est remplacé pendant le rendu
        return rb;
    }

    public MainWindow(Config c, HotkeyHost h, Rotation r, string page)
    {
        cfg = c; hotkeys = h; rot = r;
        look = Theme.SettingsLook(c).Clone(); other = Theme.GalleryLook(c).Clone();
        same = c.SameStyle; compact = c.Compact;
        Title = "WallSwitch"; Width = 1040; Height = 740; MinWidth = 760; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        folder.Text = c.Folder; weFolder.Text = c.WeFolder;
        startup.IsChecked = c.Startup; accent.IsChecked = c.Accent;
        style.ItemsSource = Overlay.StyleNames;
        style.SelectedIndex = Math.Clamp(c.Style, 0, Overlay.Styles.Length - 1);
        blur.ItemsSource = new[] { "Désactivé", "Léger", "Moyen", "Fort" };
        blur.SelectedIndex = Math.Clamp(c.Blur, 0, 3);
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
        SizeChanged += (_, _) => Zoom();
        // Le cadre du message n'apparaît que s'il y a un message
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(msg, (_, _) => ShowMsgBox());

        pages = BuildPages();
        foreach (var it in pages.SelectMany(p => p.Sections).SelectMany(s => s.Items))      // nom lu par les lecteurs d'écran = titre du réglage
            if (it.Ctrl != null && it.Title != "" && AutomationProperties.GetName(it.Ctrl) == "") AutomationProperties.SetName(it.Ctrl, it.Title);
        current = Math.Max(0, Array.FindIndex(pages, p => p.Name == page));
        LoadLook();
        RefreshInfo(); RefreshWe(); RefreshCache();
    }

    void ShowMsgBox() { if (msg.Parent is Border b) b.Visibility = msg.Text == "" ? Visibility.Collapsed : Visibility.Visible; }

    static string Every(int m) => m < 60 ? $"Toutes les {m} minutes" : m == 60 ? "Toutes les heures" : m < 1440 ? $"Toutes les {m / 60} heures" : "Une fois par jour";

    // =====================================================================================
    // Pages (décrites une seule fois ; les contrôles sont créés ici et réutilisés par les deux designs)
    // =====================================================================================
    PageDef[] BuildPages()
    {
        // Général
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
        var general = new PageDef("Général", "", new[]
        {
            new Section("Raccourcis clavier", "", new[]
            {
                new Item("Ouvrir la galerie", null, HotkeyField(HotkeyHost.Gallery, () => cfg.Hotkey, v => cfg.Hotkey = v, false)),
                new Item("Fond suivant", "Sans ouvrir la galerie", HotkeyField(HotkeyHost.Next, () => cfg.HotkeyNext, v => cfg.HotkeyNext = v, true)),
                new Item("Fond précédent", "Remonte l'historique", HotkeyField(HotkeyHost.Prev, () => cfg.HotkeyPrev, v => cfg.HotkeyPrev = v, true)),
            }, "Clique dans un champ, puis appuie sur la combinaison (avec Ctrl, Alt, Maj ou Win). Elle est appliquée tout de suite ; Échap annule, Suppr désactive (suivant / précédent)."),
            new Section("Système", "", new[]
            {
                new Item("Lancer WallSwitch au démarrage de Windows", null, startup),
                new Item("Adapter la couleur d'accent de Windows", "Elle suit le fond d'écran choisi", accent),
            }),
            new Section("Stockage", "", new[]
            {
                new Item("Taille maximale du cache", "Miniatures, images téléchargées, conversions", cacheMax),
                new Item("Vider le cache", cacheInfo, clear),
                new Item("Journal de diagnostic", "Erreurs et événements notés par WallSwitch", log),
            }),
        });

        // Fonds d'écran
        var openF = Btn("Ouvrir");
        openF.Click += (_, _) => Core.OpenFolder(folder.Text.Trim());
        var packs = Btn("Parcourir les collections…");
        packs.Click += (_, _) => { Core.EnsureFolder(cfg); new PackWindow(cfg).Show(); };      // utilise le dossier enregistré
        var scan = Btn("Rechercher");
        scan.Click += async (_, _) => await ScanDuplicates(scan);
        dupDelete.Click += async (_, _) => await DeleteDuplicates();
        var dupRes = new StackPanel();
        dupRes.Children.Add(dupInfo); dupRes.Children.Add(dupDelete);
        var walls = new PageDef("Fonds d'écran", "", new[]
        {
            new Section("Dossier local", "", new[]
            {
                new Item("Dossier de fonds d'écran", info, FolderRow(folder, "Dossier de fonds d'écran", openF), true),
                new Item("Collections GitHub", "Télécharge des packs de fonds d'écran dans ce dossier", packs),
            }, "Dossier par défaut : " + Core.DefaultFolder + " (créé automatiquement). Dépose-y tes images (jpg, png, bmp, webp). Clique sur « Enregistrer » après un changement."),
            new Section("Affichage", "", new[]
            {
                new Item("Ajustement de l'image à l'écran", "« Remplir » couvre tout l'écran (bords recadrés) ; « Ajuster » montre l'image entière ; « Étendre » répartit une seule image sur tous les écrans.", fit),
            }),
            new Section("Nettoyage", "", new[]
            {
                new Item("Doublons", "Cherche les images identiques (même contenu, même si le nom diffère). Un exemplaire de chaque image est toujours gardé.", scan),
                new Item("", null, dupRes, true),
            }),
        });

        // Rotation
        int screens = Walls.Monitors().Count;
        if (screens < 2) rotPerScreen.IsEnabled = false;
        var now = Btn("Fond suivant");
        now.Click += async (_, _) => { Save(); await rot.Next(); };
        var times = new StackPanel { Orientation = Orientation.Horizontal };
        times.Children.Add(new TextBlock { Text = "Jour", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        times.Children.Add(dayStart);
        times.Children.Add(new TextBlock { Text = "Nuit", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) });
        times.Children.Add(nightStart);
        var rotation = new PageDef("Rotation", "", new[]
        {
            new Section("Rotation automatique", "", new[]
            {
                new Item("Changer de fond d'écran automatiquement", null, rotOn),
                new Item("Fréquence", null, rotEvery),
                new Item("Images utilisées", "Favoris : dans la galerie, Ctrl+D ajoute ou retire le fond sélectionné", rotSrc),
                new Item("Ordre aléatoire", "Chaque image passe une fois avant de revenir", rotShuffle),
                new Item("Une image différente sur chaque écran", screens < 2 ? "Un seul écran détecté" : null, rotPerScreen),
                new Item("Changer de fond maintenant", "Le menu de l'icône WallSwitch (zone de notification) permet aussi de passer au fond suivant / précédent et de suspendre la rotation", now),
            }),
            new Section("Jour et nuit", "", new[]
            {
                new Item("Fonds différents le jour et la nuit", "Un dossier pour la journée, un autre pour la nuit ; le fond change tout seul au passage de l'un à l'autre. Avec la rotation, les images sont tirées de ces dossiers.", dayNight),
                new Item("Dossier du jour", "Vide = dossier de fonds principal", FolderRow(dayFolder, "Fonds d'écran du jour"), true),
                new Item("Dossier de la nuit", "Vide = dossier de fonds principal", FolderRow(nightFolder, "Fonds d'écran de la nuit"), true),
                new Item("Horaires", "Format HH:MM, par exemple 07:00 et 20:30", times),
            }),
        });

        // Sources en ligne
        var weStore = Btn("Ouvrir la boutique");
        weStore.Click += (_, _) => { try { Core.OpenStore(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
        var apiItems = new List<Item>();
        foreach (var s in Core.Sources)
        {
            var tb = new TextBox { Text = cfg.GetKey(s.Name) };
            AutomationProperties.SetName(tb, "Clé " + s.Name);
            keys[s.Name] = tb;
            var get = Btn("Obtenir une clé");
            get.Margin = new Thickness(8, 0, 0, 0);
            get.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(s.Url) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { msg.Text = "⚠ " + ex.Message; } };
            var row = new DockPanel();
            DockPanel.SetDock(get, Dock.Right);
            row.Children.Add(get); row.Children.Add(tb);
            apiItems.Add(new Item(s.Name, s.Desc, row, true));
        }
        var sources = new PageDef("Sources en ligne", "", new[]
        {
            new Section("Filtres", "", new[] { new Item("Résolution minimale", null, minRes), new Item("Orientation", null, orient) },
                "S'appliquent à Wallhaven, Pexels et Unsplash. Dans la galerie, le bouton « Couleur » filtre aussi par teinte dominante."),
            new Section("Wallpaper Engine", "", new[]
            {
                new Item("Fonds installés", "Ils apparaissent tous dans la galerie. Les vidéos sont lues par WallSwitch lui-même ; les scènes, pages web et applications sont affichées par Wallpaper Engine (lancé automatiquement). Choisir une image d'une autre source ferme Wallpaper Engine.", weStore),
                new Item("Dossier de Wallpaper Engine", weInfo, FolderRow(weFolder, "Dossier de Wallpaper Engine (contient wallpaper64.exe)"), true),
            }, "Détection automatique : le dossier n'est utile que si elle échoue."),
            new Section("Clés API", "", apiItems.ToArray(),
                "Colle une clé API pour activer une source : elle apparaîtra ensuite dans le bouton « Source » de la galerie. Les clés sont chiffrées pour ton compte Windows."),
        });

        return new[] { general, walls, rotation, sources, AppearancePage() };
    }

    // =====================================================================================
    // Page « Apparence »
    // =====================================================================================
    PageDef AppearancePage()
    {
        loaders.Add(() => themeName.Text = look.Name);
        AutomationProperties.SetName(themeName, "Nom du thème");

        var saveAs = Btn("Enregistrer comme thème perso");
        saveAs.Click += (_, _) =>
        {
            var name = themeName.Text.Trim();
            if (name == "") { msg.Text = "⚠ Donne un nom au thème."; return; }
            if (Theme.StyleOf(look.Style).Themes.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { msg.Text = "⚠ « " + name + " » est un thème prédéfini de ce style : choisis un autre nom."; return; }
            look.Name = name;
            int i = Mine(look);
            if (i >= 0) cfg.MyThemes[i] = look.Clone(); else cfg.MyThemes.Add(look.Clone());
            if (SaveConfig()) { Dispatcher.BeginInvoke(BuildPickers); msg.Text = "✓ Thème « " + name + " » enregistré dans le style " + Theme.StyleOf(look.Style).Name; }
        };
        var dup = Btn("Dupliquer");
        dup.Click += (_, _) =>
        {
            var src = look.Clone();
            string name = src.Name + " (copie)";
            for (int n = 2; Exists(src.Style, name); n++) name = $"{src.Name} (copie {n})";
            src.Name = name;
            cfg.MyThemes.Add(src);
            if (SaveConfig()) { look = src.Clone(); LoadLook(); msg.Text = "✓ Thème dupliqué : « " + name + " »"; }
        };
        var del = Btn("Supprimer");
        del.Click += (_, _) =>
        {
            int i = Mine(look);
            if (i < 0) { msg.Text = Theme.IsBuiltin(look) ? "⚠ Les thèmes prédéfinis ne peuvent pas être supprimés." : "⚠ Ce thème n'est pas enregistré : rien à supprimer."; return; }
            var name = cfg.MyThemes[i].Name;
            if (MessageBox.Show(this, "Supprimer le thème « " + name + " » ?", "WallSwitch", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            cfg.MyThemes.RemoveAt(i);
            if (SaveConfig()) { look = Theme.StyleOf(look.Style).Themes[0].Clone(); LoadLook(); msg.Text = "✓ Thème « " + name + " » supprimé"; }
        };
        var reset = Btn("Réinitialiser");
        reset.Click += (_, _) =>
        {
            var src = Source(look);
            if (src == null) { msg.Text = "⚠ Ce thème n'est pas enregistré : rien à rétablir."; return; }
            look = src.Clone(); LoadLook();
            msg.Text = "Réglages du thème « " + src.Name + " » rétablis";
        };
        var actions = new WrapPanel();
        foreach (var b in new[] { saveAs, dup, del, reset }) { b.Margin = new Thickness(0, 0, 8, 6); actions.Children.Add(b); }

        // Même style partout, ou un style et un thème pour chacun
        sameBox.IsChecked = same;
        AutomationProperties.SetName(sameBox, "Même style pour la galerie et les paramètres");
        void SameChanged()      // Checked / Unchecked : marche aussi au clavier et avec les outils d'accessibilité
        {
            if (loading || same == (sameBox.IsChecked == true)) return;
            if (editGallery) SwapTarget();
            same = sameBox.IsChecked == true;
            other = look.Clone();      // décoché : la galerie part du thème actuel
            LoadLook();
        }
        sameBox.Checked += (_, _) => SameChanged(); sameBox.Unchecked += (_, _) => SameChanged();

        // L'éditeur de thème n'apparaît qu'à la demande
        AutomationProperties.SetName(editTarget, "Thème modifié");
        editTarget.ItemsSource = new[] { "Thème des paramètres", "Thème de la galerie" };
        editTarget.Margin = new Thickness(12, 0, 0, 0);
        editTarget.SelectionChanged += (_, _) => { if (!loading && (editTarget.SelectedIndex == 1) != editGallery) { SwapTarget(); LoadLook(); } };
        editorBtn.Click += (_, _) =>
        {
            editorOpen = !editorOpen;
            if (!editorOpen && editGallery) SwapTarget();
            LoadLook();
            if (editorOpen && Theme.IsBuiltin(look)) themeName.Text = look.Name + " perso";      // nom proposé pour le nouveau thème
            Dispatcher.BeginInvoke(Render);
        };
        editorRow.Children.Add(editorBtn); editorRow.Children.Add(editTarget);

        AutomationProperties.SetName(compactBox, "Affichage compact");
        compactBox.IsChecked = compact;
        compactBox.Click += (_, _) => { compact = compactBox.IsChecked == true; Dispatcher.BeginInvoke(Render); };

        var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(f => f).ToList();
        string Px(double v) => v + " px";
        string Pct(double v) => v + " %";

        return new PageDef("Apparence", "\uE790", new[]
        {
            new Section("Style et thème", "\uE771", new[]
            {
                new Item("Même style pour la galerie et les paramètres", "Décoché : un style et un thème pour chacun", sameBox),
                new Item("", null, pickers, true),
                new Item("", null, editorRow, true),
            }, "Clique sur une vignette : l'aperçu est immédiat ici. « Enregistrer » garde le choix ; la galerie l'utilise à sa prochaine ouverture."),
            new Section("Galerie", "\uE8A9", new[]
            {
                new Item("Disposition des cartes", "Arc, Bandes ou Cartes. Dans la galerie, la touche Tab change aussi de disposition", style),
                new Item("Flou de l'arrière-plan", "Derrière la galerie, à son ouverture", blur),
            }),
            new Section("Fenêtre des paramètres", "\uE737", new[] { new Item("Affichage compact", "Réduit les espaces entre les réglages", compactBox) }),
            new Section("Thème perso", "\uE70F", new[]
            {
                new Item("Nom", "Pour enregistrer les réglages actuels comme thème perso", themeName),
                new Item("", null, actions, true),
            }, "Un thème perso est rattaché au style dans lequel il est créé.", true),
            new Section("Couleurs", "\uE790", new[]
            {
                new Item("Fond", "Fond de cette fenêtre", ColorField("Fond", l => l.Background, (l, v) => l.Background = v, false)),
                new Item("Panneaux", "Barre et pied de page de la galerie, panneaux des paramètres", ColorField("Panneaux", l => l.Panel, (l, v) => l.Panel = v, false)),
                new Item("Boutons et champs", "Accepte la transparence : #AARRGGBB", ColorField("Boutons et champs", l => l.Field, (l, v) => l.Field = v, false)),
                new Item("Texte", null, ColorField("Texte", l => l.Text, (l, v) => l.Text = v, false)),
                new Item("Texte secondaire", "Descriptions et aides", ColorField("Texte secondaire", l => l.Text2, (l, v) => l.Text2 = v, false)),
                new Item("Bordures", null, ColorField("Bordures", l => l.Border, (l, v) => l.Border = v, false)),
                new Item("Accent", "Vide = couleur d'accent de Windows", ColorField("Accent", l => l.Accent, (l, v) => l.Accent = v, true)),
                new Item("Contour de la carte sélectionnée", "Galerie. Vide = couleur d'accent", ColorField("Contour de la carte sélectionnée", l => l.Edge, (l, v) => l.Edge = v, true)),
                new Item("", null, contrast, true),
            }, null, true),
            new Section("Formes et texte", "\uE8D2", new[]
            {
                new Item("Arrondi des panneaux", null, Slide("Arrondi des panneaux", 0, 32, 1, l => l.PanelRadius, (l, v) => l.PanelRadius = v, Px)),
                new Item("Arrondi des boutons", null, Slide("Arrondi des boutons", 0, 24, 1, l => l.ButtonRadius, (l, v) => l.ButtonRadius = v, Px)),
                new Item("Police", null, Pick("Police", fonts, l => l.Font, (l, v) => l.Font = v)),
                new Item("Taille du texte", null, Slide("Taille du texte", 11, 18, 1, l => l.FontSize, (l, v) => l.FontSize = v, Px)),
            }, null, true),
            new Section("Galerie : panneaux et cartes", "\uE8A9", new[]
            {
                new Item("Opacité des panneaux", null, Slide("Opacité des panneaux", 40, 100, 5, l => l.PanelOpacity, (l, v) => l.PanelOpacity = (int)v, Pct)),
                new Item("Arrondi des cartes", null, Slide("Arrondi des cartes", -1, 40, 1, l => l.CardRadius, (l, v) => l.CardRadius = v, v => v < 0 ? "selon la disposition" : Px(v))),
                new Item("Épaisseur du contour", "Autour de la carte sélectionnée", Slide("Épaisseur du contour", 0, 6, 1, l => l.EdgeWidth, (l, v) => l.EdgeWidth = v, Px)),
                new Item("Taille de la barre", null, Slide("Taille de la barre", 80, 150, 5, l => l.BarScale, (l, v) => l.BarScale = (int)v, Pct)),
                new Item("Reflets sous les cartes", "Avec la disposition Cartes", Toggle("Reflets sous les cartes", l => l.Reflections, (l, v) => l.Reflections = v)),
                new Item("Raccourcis en bas de la galerie", null, Toggle("Raccourcis en bas de la galerie", l => l.ShowFooter, (l, v) => l.ShowFooter = v)),
            }, null, true),
        });
    }

    int Mine(Look l) => cfg.MyThemes.FindIndex(t => t.Style == l.Style && t.Name.Equals(l.Name, StringComparison.OrdinalIgnoreCase));
    bool Exists(string style, string name) => Theme.StyleOf(style).Themes.Any(t => t.Name == name) || cfg.MyThemes.Any(t => t.Style == style && t.Name == name);
    Look? Source(Look l) { int i = Mine(l); return i >= 0 ? cfg.MyThemes[i] : Theme.StyleOf(l.Style).Themes.FirstOrDefault(t => t.Name == l.Name); }

    // L'éditeur passe du thème des paramètres à celui de la galerie (et inversement)
    void SwapTarget() { (look, other) = (other, look); editGallery = !editGallery; }

    // Un réglage d'apparence a changé : on met à jour « look » puis l'aperçu
    void Changed(Action<Look> apply) { if (loading) return; apply(look); Preview(); }

    void LoadLook()
    {
        loading = true;
        foreach (var l in loaders) l();
        editorBtn.Content = editorOpen ? "Fermer l'éditeur" : "Créer un thème";
        editTarget.Visibility = editorOpen && !same ? Visibility.Visible : Visibility.Collapsed;
        editTarget.SelectedIndex = editGallery ? 1 : 0;
        loading = false;
        Preview();
        Dispatcher.BeginInvoke(BuildPickers);       // différé : la vignette cliquée est remplacée
        if (look.Style != rendered) { if (IsLoaded) Dispatcher.BeginInvoke(Render); else Render(); }
    }

    // ---------- Vignettes : les 5 styles, puis les thèmes du style choisi ----------
    void BuildPickers()
    {
        pickers.Children.Clear();
        AddPicker(same ? "Galerie et paramètres" : "Paramètres", false);
        if (!same) AddPicker("Galerie", true);
    }

    void AddPicker(string title, bool gallery)
    {
        var l = gallery ? GLook : SLook;
        var st = Theme.StyleOf(l.Style);
        pickers.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, pickers.Children.Count == 0 ? 0 : 20, 0, 10) });
        var styles = new WrapPanel();
        foreach (var s in Theme.Styles) styles.Children.Add(Tile(s.Themes[0], s.Name, s.Desc, s.Id == l.Style, () => { if (s.Id != l.Style) Choose(gallery, s.Themes[0]); }));
        pickers.Children.Add(styles);
        pickers.Children.Add(Small(new TextBlock { Text = "Thèmes du style « " + st.Name + " »", Margin = new Thickness(0, 6, 0, 8) }));
        var themes = new WrapPanel();
        foreach (var t in st.Themes.Concat(cfg.MyThemes.Where(m => m.Style == l.Style)))
            themes.Children.Add(Tile(t, t.Name + (st.Themes.Contains(t) ? "" : " (perso)"), null, t.Name == l.Name, () => Choose(gallery, t)));
        pickers.Children.Add(themes);
    }

    // Vignette dessinée avec les couleurs et les formes du thème
    Button Tile(Look t, string label, string? desc, bool sel, Action pick)
    {
        var th = Theme.From(t);
        var bg = Color.FromRgb(th.Background.R, th.Background.G, th.Background.B);
        var pan = Theme.Over(th.Panel, bg);
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var c in new[] { pan, Theme.Over(th.Field, pan), th.Text, th.Accent })
            dots.Children.Add(new Border { Width = 14, Height = 14, Margin = new Thickness(0, 0, 4, 0), CornerRadius = new CornerRadius(t.Style is "terminal" or "brutal" ? 0 : t.Style == "cyber" ? 2 : 7),
                Background = new SolidColorBrush(c), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(90, th.Text.R, th.Text.G, th.Text.B)) });
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(th.Text), FontFamily = th.Font, FontSize = 13, FontWeight = t.Style == "brutal" ? FontWeights.Black : FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (desc != null) sp.Children.Add(new TextBlock { Text = desc, Foreground = new SolidColorBrush(th.Text2), FontFamily = th.Font, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        sp.Children.Add(dots);
        var box = new Border
        {
            Width = desc != null ? 200 : 150, MinHeight = desc != null ? 108 : 0, Margin = new Thickness(0, 0, 10, 10), Child = sp,
            Padding = sel ? new Thickness(10, 8, 10, 8) : new Thickness(12, 10, 12, 10), BorderThickness = new Thickness(sel ? 3 : 1),
            Background = new SolidColorBrush(bg), CornerRadius = new CornerRadius(Math.Min(t.PanelRadius, 14)), BorderBrush = new SolidColorBrush(th.Border)
        };
        if (sel) box.SetResourceReference(Border.BorderBrushProperty, "WsAccent");
        if (t.Style == "brutal") { box.Margin = new Thickness(0, 0, 14, 14); box.Effect = new DropShadowEffect { BlurRadius = 0, ShadowDepth = 4, Direction = 315, Opacity = 1, Color = Solid(th.Border) }; }
        if (t.Style == "cyber") box.SizeChanged += (_, e) => box.Clip = Overlay.Bevel(e.NewSize, 10);
        var b = new Button { Content = box, Template = TileTpl, Cursor = Cursors.Hand, ToolTip = desc };
        AutomationProperties.SetName(b, label + (sel ? " (choisi)" : ""));
        b.Click += (_, _) => pick();
        return b;
    }

    // Choix d'une vignette : thème des paramètres, de la galerie, ou des deux
    void Choose(bool gallery, Look t)
    {
        if (same || gallery == editGallery) { look = t.Clone(); LoadLook(); }
        else { other = t.Clone(); Dispatcher.BeginInvoke(BuildPickers); }
    }

    static Color Solid(Color c) => Color.FromRgb(c.R, c.G, c.B);

    bool SaveConfig()
    {
        try { cfg.Save(); return true; }
        catch (Exception ex) { Log.Ex("Enregistrement", ex); msg.Text = "⚠ Enregistrement impossible : " + ex.Message; return false; }
    }

    /// <summary>Couleur : pastille d'aperçu + champ hexadécimal + couleurs proposées.</summary>
    UIElement ColorField(string name, Func<Look, string> get, Action<Look, string> set, bool allowEmpty)
    {
        var tb = new TextBox { Width = 120 };
        AutomationProperties.SetName(tb, name + " (hexadécimal)");
        var sw = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        sw.SetResourceReference(Border.BorderBrushProperty, "WsText2");
        tb.TextChanged += (_, _) =>
        {
            var s = tb.Text.Trim();
            var c = Theme.TryParse(s);
            bool ok = c != null || (s == "" && allowEmpty);
            if (c is { } v) sw.Background = new SolidColorBrush(v); else if (ok) sw.SetResourceReference(Border.BackgroundProperty, "WsAccent"); else sw.Background = null;
            if (ok) { badColors.Remove(tb); Changed(l => set(l, s)); } else { badColors.Add(tb); if (!loading) Preview(); }
        };
        loaders.Add(() => tb.Text = get(look));
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(sw); row.Children.Add(tb);
        var picks = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var hex in Swatches)
        {
            var b = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(2), BorderThickness = new Thickness(1), Background = new SolidColorBrush(Theme.TryParse(hex)!.Value), Cursor = Cursors.Hand, ToolTip = hex };
            b.SetResourceReference(Border.BorderBrushProperty, "WsText2");
            b.MouseLeftButtonUp += (_, _) => tb.Text = hex;      // le champ hexadécimal reste l'accès au clavier
            picks.Children.Add(b);
        }
        row.Children.Add(picks);
        return row;
    }

    UIElement Slide(string name, double min, double max, double step, Func<Look, double> get, Action<Look, double> set, Func<double, string> fmt)
    {
        var s = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 4, TickFrequency = step, IsSnapToTickEnabled = true, Width = 200, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(s, name);
        var lbl = new TextBlock { Width = 100, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        s.ValueChanged += (_, _) => { lbl.Text = fmt(s.Value); Changed(l => set(l, s.Value)); };
        loaders.Add(() => { s.Value = Math.Clamp(get(look), min, max); lbl.Text = fmt(s.Value); });
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        p.Children.Add(s); p.Children.Add(lbl);
        return p;
    }

    UIElement Toggle(string name, Func<Look, bool> get, Action<Look, bool> set)
    {
        var t = Switch();
        AutomationProperties.SetName(t, name);
        t.Click += (_, _) => Changed(l => set(l, t.IsChecked == true));
        loaders.Add(() => t.IsChecked = get(look));
        return t;
    }

    UIElement Pick(string name, List<string> items, Func<Look, string> get, Action<Look, string> set)
    {
        var cb = Combo();
        AutomationProperties.SetName(cb, name);
        cb.ItemsSource = items;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string v) Changed(l => set(l, v)); };
        loaders.Add(() => cb.SelectedItem = items.FirstOrDefault(f => f.Equals(get(look), StringComparison.OrdinalIgnoreCase)));
        return cb;
    }

    // =====================================================================================
    // Aperçu : les valeurs de Theme.cs deviennent des ressources de la fenêtre (Ws…), plus les ressources Fluent des contrôles standard
    // =====================================================================================
    static readonly string[] FluentAccent = { "AccentFillColorDefaultBrush", "AccentButtonBackground", "AccentButtonBorderBrush", "AccentTextFillColorPrimaryBrush",
        "AccentFillColorSecondaryBrush", "AccentButtonBackgroundPointerOver", "AccentButtonBorderBrushPointerOver", "AccentFillColorTertiaryBrush", "AccentButtonBackgroundPressed", "AccentButtonBorderBrushPressed" };

    void Preview()
    {
        var t = Theme.From(look);
        var mode = t.Dark ? ThemeMode.Dark : ThemeMode.Light;
        if (ThemeMode != mode) ThemeMode = mode;
        static SolidColorBrush B(Color c) => new(c);
        var bg = Color.FromRgb(t.Background.R, t.Background.G, t.Background.B);        // la fenêtre n'est pas transparente
        var panel = Theme.Over(t.Panel, bg);
        if (Theme.Contrast(t.Accent, bg) < 1.6) t.Accent = t.Text;     // accent ≈ fond : titres, boutons et interrupteurs deviendraient invisibles
        var on = Theme.Contrast(Colors.White, t.Accent) >= Theme.Contrast(Colors.Black, t.Accent) ? Colors.White : Colors.Black;

        Background = B(bg); Foreground = B(t.Text);
        FontFamily = t.Font; FontSize = t.FontSize;
        Resources["WsBg"] = B(bg); Resources["WsPanel"] = B(panel);
        Resources["WsField"] = B(t.Field); Resources["WsFieldHover"] = B(t.FieldHover);
        Resources["WsText"] = B(t.Text); Resources["WsText2"] = B(t.Text2); Resources["WsBorder"] = B(t.Border);
        Resources["WsAccent"] = B(t.Accent); Resources["WsOnAccent"] = B(on);
        Resources["WsPanelRadius"] = new CornerRadius(t.Radius); Resources["WsButtonRadius"] = new CornerRadius(t.ButtonRadius);
        Resources["WsSmall"] = Math.Round(t.FontSize * .86);
        Resources["WsGlass"] = B(t.Panel);       // panneau translucide (Verre)
        // Verre : dégradé doux tiré de l'accent derrière les panneaux ; autres styles : fond uni
        Resources["WsBackdrop"] = t.Style == "verre" ? new LinearGradientBrush(bg, Theme.Over(Color.FromArgb(60, t.Accent.R, t.Accent.G, t.Accent.B), bg), new Point(0, 0), new Point(1, 1)) : B(bg);
        Resources["ControlCornerRadius"] = new CornerRadius(Math.Min(t.ButtonRadius, 8));       // champs et listes Fluent : coins droits en Terminal / Néo-brutaliste
        cur = t;
        foreach (var (e, c) in fx) e.Color = c(t);

        // Contrôles standard (listes, champs, curseurs, barres de défilement) : mêmes couleurs
        Resources["CardBackgroundFillColorDefaultBrush"] = B(panel);
        Resources["ControlFillColorDefaultBrush"] = B(t.Field);
        Resources["ControlFillColorSecondaryBrush"] = B(t.FieldHover);
        Resources["ControlFillColorTertiaryBrush"] = B(t.FieldPress);
        Resources["CardStrokeColorDefaultBrush"] = Resources["DividerStrokeColorDefaultBrush"] = Resources["ControlStrokeColorDefaultBrush"] = B(t.Border);
        Resources["TextFillColorPrimaryBrush"] = B(t.Text);
        Resources["TextFillColorSecondaryBrush"] = B(t.Text2);
        foreach (var k in FluentAccent) Resources[k] = B(t.Accent);
        foreach (var k in new[] { "TextOnAccentFillColorPrimaryBrush", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" }) Resources[k] = B(on);
        Resources["AccentControlElevationBorderBrush"] = Brushes.Transparent;

        // Lisibilité : texte sur le fond, sur les panneaux et sur les champs
        double min = new[] { Theme.Contrast(t.Text, bg), Theme.Contrast(t.Text, panel), Theme.Contrast(t.Text, Theme.Over(t.Field, panel)) }.Min();
        contrast.Text = badColors.Count > 0 ? "⚠ Couleur invalide : utilise le format #RRGGBB ou #AARRGGBB (elle n'est pas appliquée)."
            : min < 4.5 ? $"⚠ Texte peu lisible : contraste de {min:0.0}:1, il faut au moins 4,5:1. Change la couleur du texte ou des fonds."
            : $"✓ Texte lisible (contraste minimal {min:0.0}:1)";
        contrast.Foreground = B(badColors.Count > 0 || min < 4.5 ? Color.FromRgb(232, 72, 85) : t.Text2);
    }

    // =====================================================================================
    // Mises en page : une par style. Les contrôles sont décrits une seule fois (pages) et déplacés d'une mise en page à l'autre.
    // =====================================================================================
    // Grande fenêtre (ex. agrandie sur un écran 1440p) : tout grandit avec elle au lieu de rester petit au milieu
    readonly ScaleTransform zoom = new();
    void Zoom() { zoom.ScaleX = zoom.ScaleY = Math.Clamp(Math.Min(ActualWidth / 1300, ActualHeight / 820), 1, 1.75); }

    // Ombres dont la couleur suit le thème (mises à jour par Preview)
    readonly List<(DropShadowEffect E, Func<Theme, Color> C)> fx = new();
    DropShadowEffect Fx(DropShadowEffect e, Func<Theme, Color> c) { fx.Add((e, c)); if (cur != null) e.Color = c(cur); return e; }
    DropShadowEffect Hard(double depth) => Fx(new DropShadowEffect { BlurRadius = 0, ShadowDepth = depth, Direction = 315, Opacity = 1 }, t => Solid(t.Border));      // ombre pleine décalée
    DropShadowEffect Glow() => Fx(new DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = .9 }, t => t.Accent);                                         // lueur d'accent

    void Render()
    {
        rendered = look.Style;
        fx.Clear();
        var body = look.Style switch { "cyber" => RenderCyber(), "nordique" => RenderNordique(), "terminal" => RenderTerminal(), "brutal" => RenderBrutal(), _ => RenderVerre() };
        Content = Res(new Border { Child = body, LayoutTransform = zoom }, Border.BackgroundProperty, "WsBackdrop");
        ShowMsgBox();
    }

    IEnumerable<Section> Visible(PageDef p) => p.Sections.Where(s => editorOpen || !s.Editor);

    UIElement? ItemText(Item it)
    {
        if (it.Title == "" && it.Desc == null) return null;
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (it.Title != "") sp.Children.Add(new TextBlock { Text = it.Title, TextWrapping = TextWrapping.Wrap });
        if (it.Desc is string s) sp.Children.Add(Small(new TextBlock { Text = s }));
        else if (it.Desc is TextBlock tb) sp.Children.Add(Small((TextBlock)Take(tb)));
        return sp;
    }

    /// <summary>Une ligne : texte à gauche et contrôle à droite, ou contrôle sous le texte.</summary>
    const double FlexMax = 560;
    static Grid Line(UIElement? text, FrameworkElement? c, bool right, Thickness margin)
    {
        var g = new Grid { Margin = margin };
        if (text != null) g.Children.Add(text);
        if (c == null) return g;
        if (right)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (c.MaxWidth == FlexMax) c.Width = double.NaN;      // largeur donnée par une autre mise en page
            c.Margin = new Thickness(24, 0, 0, 0); c.VerticalAlignment = VerticalAlignment.Center; c.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(c, 1);
        }
        else
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            c.Margin = new Thickness(0, text == null ? 0 : 10, 0, 0); c.VerticalAlignment = VerticalAlignment.Top;
            // Liste ou champ sous son titre : largeur du panneau, mais 560 px au plus (fenêtre agrandie : une liste de 2000 px ne se lit pas)
            if (c is ComboBox || c is TextBox && (double.IsNaN(c.Width) || c.MaxWidth == FlexMax))
            {
                c.MaxWidth = FlexMax;
                g.SizeChanged += (_, e) => c.Width = Math.Min(FlexMax, e.NewSize.Width);
            }
            c.HorizontalAlignment = c is Button || c is CheckBox || !double.IsNaN(c.Width) || c.MaxWidth == FlexMax ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            Grid.SetRow(c, 1);
        }
        g.Children.Add(c);
        return g;
    }

    /// <summary>Réglages d'une section, l'un sous l'autre. rightAll : contrôles à droite (sinon seuls les interrupteurs) ;
    /// sep : filet entre les réglages ; leader : pointillés entre le texte et le contrôle (Terminal).</summary>
    StackPanel Items(Section s, bool rightAll, double pad, bool sep, bool leader = false)
    {
        var sp = new StackPanel();
        for (int i = 0; i < s.Items.Length; i++)
        {
            var it = s.Items[i];
            if (sep && i > 0 && it.Title != "") sp.Children.Add(Res(new Border { Height = 1, Opacity = .6 }, Border.BackgroundProperty, "WsBorder"));
            var c = it.Ctrl == null ? null : Take(it.Ctrl);
            bool right = !it.Wide && (rightAll || c is CheckBox);
            var line = Line(ItemText(it), c, right, new Thickness(0, pad, 0, pad));
            if (leader && right && c != null && line.Children.Count == 2)
            {
                // colonnes : texte (largeur limitée) | pointillés | contrôle
                line.ColumnDefinitions[0].Width = GridLength.Auto;
                line.ColumnDefinitions.Insert(1, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                ((FrameworkElement)line.Children[0]).MaxWidth = 420;
                Grid.SetColumn(c, 2); c.Margin = new Thickness(10, 0, 0, 0);
                var dots = new System.Windows.Shapes.Line { X2 = 1, Stretch = Stretch.Fill, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 1, 3 }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MinWidth = 16 };
                dots.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "WsText2");
                Grid.SetColumn(dots, 1);
                line.Children.Add(dots);
            }
            sp.Children.Add(line);
        }
        if (s.Note != null) sp.Children.Add(Small(new TextBlock { Text = s.Note, Margin = new Thickness(0, 6, 0, 0) }));
        return sp;
    }

    Border MsgBox(Thickness margin)
    {
        var b = Res(new Border { Padding = new Thickness(14, 8, 14, 8), Margin = margin, VerticalAlignment = VerticalAlignment.Center, Child = Take(msg) }, Border.BackgroundProperty, "WsPanel");
        b.SetResourceReference(Border.CornerRadiusProperty, "WsButtonRadius");
        b.SetResourceReference(Border.BorderBrushProperty, "WsBorder");
        b.BorderThickness = new Thickness(look.Style == "brutal" ? 2 : 1);
        return b;
    }

    // Bas de fenêtre : message à gauche du bouton « Enregistrer »
    DockPanel Footer(Thickness margin)
    {
        var save = SaveButton();
        var f = new DockPanel { Margin = margin, LastChildFill = false };
        DockPanel.SetDock(save, Dock.Right);
        var m = MsgBox(new Thickness(0, 0, 12, 0));
        DockPanel.SetDock(m, Dock.Right);
        f.Children.Add(save); f.Children.Add(m);
        return f;
    }

    Border Logo(double size) => Res(new Border { Width = size, Height = size, CornerRadius = new CornerRadius(look.Style == "brutal" ? 0 : size * .28), Child = Res(Glyph("\uE91B", size * .5), TextBlock.ForegroundProperty, "WsOnAccent") },
        Border.BackgroundProperty, "WsAccent");

    static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    static DockPanel Dock3(UIElement? top, UIElement? left, UIElement? bottom, UIElement fill)
    {
        var d = new DockPanel();
        if (top != null) { DockPanel.SetDock(top, Dock.Top); d.Children.Add(top); }
        if (bottom != null) { DockPanel.SetDock(bottom, Dock.Bottom); d.Children.Add(bottom); }
        if (left != null) { DockPanel.SetDock(left, Dock.Left); d.Children.Add(left); }
        d.Children.Add(fill);
        return d;
    }

    /// <summary>Panneaux sur 2 colonnes si la place le permet. Les panneaux avec un champ large, ou seuls entre deux larges, prennent toute la largeur ;
    /// les autres vont dans la colonne la plus courte (pas de trou sous un petit panneau).</summary>
    static StackPanel TileGrid(List<Border> tiles, Thickness margin)
    {
        var wrap = new StackPanel { Margin = margin };
        bool? twoCols = null;
        wrap.SizeChanged += (_, _) =>
        {
            double w = wrap.ActualWidth;
            bool two = w >= 820;
            if (twoCols == two) return;
            twoCols = two;
            foreach (Panel p in wrap.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Panel>())) p.Children.Clear();
            wrap.Children.Clear();
            var run = new List<Border>();
            void Flush()
            {
                if (run.Count < 2 || !two) foreach (var t in run) wrap.Children.Add(t);
                else
                {
                    var g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
                    var cols = new[] { new StackPanel(), new StackPanel() };
                    var h = new double[2];
                    foreach (var t in run)
                    {
                        t.Measure(new Size(w / 2, double.PositiveInfinity));
                        int c = h[0] <= h[1] ? 0 : 1;
                        cols[c].Children.Add(t); h[c] += t.DesiredSize.Height;
                    }
                    Grid.SetColumn(cols[1], 1);
                    g.Children.Add(cols[0]); g.Children.Add(cols[1]);
                    wrap.Children.Add(g);
                }
                run.Clear();
            }
            foreach (var t in tiles) { if ((bool)t.Tag) { Flush(); wrap.Children.Add(t); } else run.Add(t); }
            Flush();
        };
        foreach (var t in tiles) wrap.Children.Add(t);      // premier affichage, réarrangé dès que la largeur est connue
        return wrap;
    }

    // ---------- Cyberpunk sobre : colonne de navigation numérotée, panneaux à coins coupés, libellés monospace ----------
    UIElement RenderCyber()
    {
        var side = new StackPanel();
        side.Children.Add(Res(new TextBlock { Text = "WALLSWITCH", FontFamily = Theme.Mono, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(18, 24, 12, 2) }, TextBlock.ForegroundProperty, "WsAccent"));
        side.Children.Add(Small(new TextBlock { Text = "// paramètres", FontFamily = Theme.Mono, Margin = new Thickness(18, 0, 12, 22) }));
        for (int i = 0; i < pages.Length; i++) side.Children.Add(Tab(CyberNavXaml, $"{i + 1:00}  {pages[i].Name.ToUpperInvariant()}", i, pages[i].Name));
        var sideBox = Res(new Border { Width = 220, Child = side, BorderThickness = new Thickness(0, 0, 1, 0) }, Border.BackgroundProperty, "WsPanel");
        sideBox.SetResourceReference(Border.BorderBrushProperty, "WsBorder");

        var p = pages[current];
        var col = new StackPanel { MaxWidth = 880, Margin = new Thickness(32, compact ? 18 : 26, 32, 20) };
        col.Children.Add(Res(new TextBlock { Text = $"// {current + 1:00}", FontFamily = Theme.Mono, FontSize = 12 }, TextBlock.ForegroundProperty, "WsAccent"));
        col.Children.Add(new TextBlock { Text = p.Name, FontSize = 30, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, compact ? 4 : 10) });
        foreach (var s in Visible(p))
        {
            var head = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); head.ColumnDefinitions.Add(new ColumnDefinition());
            head.Children.Add(Res(new TextBlock { Text = s.Title.ToUpperInvariant(), FontFamily = Theme.Mono, FontSize = 12 }, TextBlock.ForegroundProperty, "WsAccent"));
            var rule = Res(new Border { Height = 1, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Effect = Glow() }, Border.BackgroundProperty, "WsAccent");      // ligne fine lumineuse
            Grid.SetColumn(rule, 1); head.Children.Add(rule);
            var sp = new StackPanel();
            sp.Children.Add(head); sp.Children.Add(Items(s, true, compact ? 6 : 10, true));
            var panel = Res(new Border { Padding = new Thickness(20, 14, 20, 14), Margin = new Thickness(0, compact ? 10 : 16, 0, 0), BorderThickness = new Thickness(1), Child = sp }, Border.BackgroundProperty, "WsPanel");
            panel.SetResourceReference(Border.BorderBrushProperty, "WsBorder");
            panel.SizeChanged += (_, e) => panel.Clip = Overlay.Bevel(e.NewSize, 14);
            col.Children.Add(panel);
        }
        return Dock3(null, sideBox, Footer(new Thickness(32, 8, 32, 16)), Scroll(col));
    }

    // ---------- Verre : dégradé derrière, onglets en pilules, panneaux translucides sur 2 colonnes ----------
    UIElement RenderVerre()
    {
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(Logo(30));
        brand.Children.Add(new TextBlock { Text = "WallSwitch", FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        var tabs = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        for (int i = 0; i < pages.Length; i++) tabs.Children.Add(Tab(PillXaml, pages[i].Name, i, pages[i].Name));
        var head = new StackPanel { Margin = new Thickness(32, 22, 32, 4) };
        head.Children.Add(brand); head.Children.Add(tabs);

        double gap = compact ? 6 : 10, inner = compact ? 16 : 22;
        var tiles = new List<Border>();
        foreach (var s in Visible(pages[current]))
        {
            var sp = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, compact ? 6 : 10) };
            top.Children.Add(Res(new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Child = Res(Glyph(s.Glyph, 15), TextBlock.ForegroundProperty, "WsAccent") }, Border.BackgroundProperty, "WsField"));
            top.Children.Add(new TextBlock { Text = s.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
            sp.Children.Add(top); sp.Children.Add(Items(s, false, gap, false));
            var tile = Res(new Border { Padding = new Thickness(inner), Margin = new Thickness(10), BorderThickness = new Thickness(1), Child = sp, Tag = s.Items.Any(i => i.Wide),
                Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = .16 } }, Border.BackgroundProperty, "WsGlass");
            tile.SetResourceReference(Border.BorderBrushProperty, "WsBorder");
            tile.SetResourceReference(Border.CornerRadiusProperty, "WsPanelRadius");
            tiles.Add(tile);
        }
        return Dock3(head, null, Footer(new Thickness(32, 6, 32, 18)), Scroll(TileGrid(tiles, new Thickness(22, 8, 22, 8))));
    }

    // ---------- Minimal nordique : navigation en texte, une colonne centrée, beaucoup d'espace, pas de cadres ----------
    UIElement RenderNordique()
    {
        var nav = new StackPanel { Margin = new Thickness(28, 40, 12, 24) };
        nav.Children.Add(new TextBlock { Text = "WallSwitch", FontSize = 20, FontWeight = FontWeights.Light, Margin = new Thickness(16, 0, 0, 28) });
        for (int i = 0; i < pages.Length; i++) nav.Children.Add(Tab(NordNavXaml, pages[i].Name, i, pages[i].Name));
        var navBox = new Border { Width = 230, Child = nav };

        var p = pages[current];
        var col = new StackPanel { MaxWidth = 720, Margin = new Thickness(24, compact ? 28 : 48, 40, 24) };
        col.Children.Add(new TextBlock { Text = p.Name, FontSize = 34, FontWeight = FontWeights.Light, Margin = new Thickness(0, 0, 0, compact ? 8 : 20) });
        foreach (var s in Visible(p))
        {
            col.Children.Add(new TextBlock { Text = s.Title, FontSize = 18, Margin = new Thickness(0, compact ? 20 : 40, 0, 4) });
            col.Children.Add(Items(s, true, compact ? 8 : 14, false));
        }
        return Dock3(null, navBox, Footer(new Thickness(24, 8, 40, 22)), Scroll(col));
    }

    // ---------- Rétro terminal : cadre unique, invite en haut, menu en liste, lignes « réglage …… valeur » ----------
    UIElement RenderTerminal()
    {
        var prompt = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 9, 14, 9) };
        prompt.Children.Add(Res(new TextBlock { Text = "wallswitch:~$ " }, TextBlock.ForegroundProperty, "WsAccent"));
        prompt.Children.Add(new TextBlock { Text = "paramètres --page " + pages[current].Name.ToLowerInvariant().Replace(' ', '-') });
        var caret = Res(new Border { Width = 9, Height = 16, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }, Border.BackgroundProperty, "WsText");
        var blink = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1060), RepeatBehavior = RepeatBehavior.Forever };
        blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(530))));
        caret.BeginAnimation(OpacityProperty, blink);
        prompt.Children.Add(caret);
        var top = Res(new Border { Child = prompt, BorderThickness = new Thickness(0, 0, 0, 1) }, Border.BorderBrushProperty, "WsBorder");

        var menu = new StackPanel { Margin = new Thickness(4, 12, 4, 12) };
        for (int i = 0; i < pages.Length; i++) menu.Children.Add(Tab(TermNavXaml, pages[i].Name.ToLowerInvariant(), i, pages[i].Name));
        var menuBox = Res(new Border { Width = 210, Child = menu, BorderThickness = new Thickness(0, 0, 1, 0) }, Border.BorderBrushProperty, "WsBorder");

        var col = new StackPanel { MaxWidth = 920, Margin = new Thickness(26, 10, 26, 18), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var s in Visible(pages[current]))
        {
            col.Children.Add(Res(new TextBlock { Text = "[ " + s.Title.ToUpperInvariant() + " ]", Margin = new Thickness(0, compact ? 14 : 22, 0, 4) }, TextBlock.ForegroundProperty, "WsAccent"));
            col.Children.Add(Items(s, true, compact ? 4 : 8, false, true));
        }
        var bottom = Res(new Border { Child = Footer(new Thickness(14, 8, 14, 8)), BorderThickness = new Thickness(0, 1, 0, 0) }, Border.BorderBrushProperty, "WsBorder");
        var frame = Res(new Border { Margin = new Thickness(12), BorderThickness = new Thickness(1), Child = Dock3(top, menuBox, bottom, Scroll(col)) }, Border.BorderBrushProperty, "WsBorder");
        return frame;
    }

    // ---------- Néo-brutaliste : gros onglets-blocs, sections en blocs à contour épais et ombre pleine, grille de 2 colonnes ----------
    UIElement RenderBrutal()
    {
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var logo = Logo(32); logo.BorderThickness = new Thickness(3); logo.SetResourceReference(Border.BorderBrushProperty, "WsBorder");
        brand.Children.Add(logo);
        brand.Children.Add(new TextBlock { Text = "WALLSWITCH", FontSize = 22, FontWeight = FontWeights.Black, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        var tabs = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        for (int i = 0; i < pages.Length; i++)
        {
            var t = Tab(BlockXaml, pages[i].Name, i, pages[i].Name);
            t.Effect = Hard(4);
            tabs.Children.Add(t);
        }
        var headStack = new StackPanel();
        headStack.Children.Add(brand); headStack.Children.Add(tabs);
        var head = Res(new Border { Padding = new Thickness(28, 20, 28, 8), BorderThickness = new Thickness(0, 0, 0, 3), Child = headStack }, Border.BackgroundProperty, "WsPanel");
        head.SetResourceReference(Border.BorderBrushProperty, "WsBorder");

        double gap = compact ? 6 : 10, inner = compact ? 16 : 20;
        var tiles = new List<Border>();
        foreach (var s in Visible(pages[current]))
        {
            var sp = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, compact ? 6 : 10) };
            var icon = Res(new Border { Width = 34, Height = 34, BorderThickness = new Thickness(2), Child = Res(Glyph(s.Glyph, 15), TextBlock.ForegroundProperty, "WsOnAccent") }, Border.BackgroundProperty, "WsAccent");
            icon.SetResourceReference(Border.BorderBrushProperty, "WsBorder");
            top.Children.Add(icon);
            top.Children.Add(new TextBlock { Text = s.Title, FontSize = 18, FontWeight = FontWeights.Black, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
            sp.Children.Add(top); sp.Children.Add(Items(s, false, gap, false));
            var tile = Res(new Border { Padding = new Thickness(inner), Margin = new Thickness(10, 10, 18, 18), BorderThickness = new Thickness(3), Child = sp, Tag = s.Items.Any(i => i.Wide), Effect = Hard(7) },
                Border.BackgroundProperty, "WsPanel");
            tile.SetResourceReference(Border.BorderBrushProperty, "WsBorder");
            tiles.Add(tile);
        }
        return Dock3(head, null, Footer(new Thickness(28, 6, 28, 18)), Scroll(TileGrid(tiles, new Thickness(18, 14, 18, 8))));
    }

    // =====================================================================================
    // Raccourcis, dossiers, doublons, enregistrement (inchangés)
    // =====================================================================================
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

    /// <summary>Ligne « champ + Parcourir… » pour choisir un dossier.</summary>
    DockPanel FolderRow(TextBox tb, string title, params Button[] extra)
    {
        AutomationProperties.SetName(tb, title);
        var browse = Btn("Parcourir…");
        browse.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = title };
            if (Directory.Exists(tb.Text)) d.InitialDirectory = tb.Text;
            if (d.ShowDialog(this) == true) tb.Text = d.FolderName;
        };
        var row = new DockPanel();
        foreach (var b in extra.Append(browse)) { b.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
        row.Children.Add(tb);
        return row;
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

        cfg.Folder = folder.Text.Trim(); cfg.Blur = Math.Max(0, blur.SelectedIndex); cfg.WeFolder = weFolder.Text.Trim();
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
        // Apparence
        cfg.Look = SLook.Clone(); cfg.SameStyle = same; cfg.GalleryLook = same ? null : GLook.Clone(); cfg.Compact = compact;
        Core.EnsureFolder(cfg); folder.Text = cfg.Folder;      // champ vide = retour au dossier par défaut
        cfg.FirstRunDone = true;
        if (!SaveConfig()) return;
        try { Core.SetStartup(cfg.Startup); } catch (Exception ex) { Log.Ex("Démarrage automatique", ex); }
        rot.Restart();
        msg.Text = "✓ Enregistré";
        RefreshInfo();
    }
}
