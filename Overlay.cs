using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace WallSwitch;

// Un style = quelques paramètres. Pour en ajouter un, ajoute une ligne dans Styles.
//          nom, largeur/hauteur centre, largeur/hauteur côtés, écart, inclinaison, relevé, arrondi, reflet
record St(string Name, double W0, double H0, double SW, double SH, double Gap,
          double Skew, double Rise, double Radius, bool Refl);

class Card
{
    public Item It = null!;
    public Border Box = null!;
    public Rectangle Refl = null!;
    public ImageBrush B = new() { Stretch = Stretch.UniformToFill };
    public ImageBrush R = new() { Stretch = Stretch.UniformToFill };
    public int State;      // 0 vide, 1 chargement, 2 chargé, 3 erreur
    public bool Near;
}

class Overlay : Window
{
    internal static readonly St[] Styles =
    {
        new("Arc",     640, 360, 200, 340,  16, -9,  0, 14, false),
        new("Bandes",  560, 320,  60, 320,  10,  0,  0,  6, false),
        new("Cartes",  600, 338, 420, 236, -90,  0, 50, 22, true),
    };
    internal static string[] StyleNames => Styles.Select(s => s.Name).ToArray();

    static readonly Brush Placeholder = new SolidColorBrush(Color.FromRgb(38, 38, 52));
    static readonly Brush Edge = new SolidColorBrush(Color.FromArgb(210, 255, 255, 255));
    const string Tpl = "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
                       "<Border Background='#33FFFFFF' CornerRadius='10' Padding='14,6'><ContentPresenter HorizontalAlignment='Center'/></Border></ControlTemplate>";

    readonly Config cfg;
    readonly Action openSettings;
    readonly Canvas cv = new();
    readonly List<Card> cards = new();
    readonly TextBlock status = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
    readonly TextBox search = new() { Width = 200, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(3, 0, 3, 0) };
    readonly TextBlock emptyTitle = new() { Foreground = Brushes.White, FontSize = 24, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock emptySub = new() { Foreground = Brushes.White, Opacity = .8, FontSize = 14, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    Button emptyBtn = null!, styleBtn = null!, sourceBtn = null!;
    Border empty = null!;
    string source = "Local";
    double pos, target;
    bool ticking, closed, busy;
    int bgVer;
    int Sel => (int)Math.Round(target);

    public Overlay(Config c, Action openSettings)
    {
        cfg = c; this.openSettings = openSettings;
        if (cfg.Style < 0 || cfg.Style >= Styles.Length) cfg.Style = 0;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        // Arrière-plan : capture du bureau légèrement floutée (jamais assombrie). Sans flou : fenêtre quasi invisible.
        var blurred = Capture(cfg.Blur);
        Background = blurred != null ? new ImageBrush(blurred) { Stretch = Stretch.Fill } : new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Topmost = true; ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize;
        Left = 0; Top = 0;
        Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight;

        var root = new Grid();
        root.Children.Add(cv);
        root.Children.Add(MakeEmpty());
        root.Children.Add(MakeBar());
        Content = root;

        MouseLeftButtonDown += (_, e) => { if (!InBand(e.GetPosition(this).Y)) Close(); };
        MouseWheel += (_, e) => Go(Sel - Math.Sign(e.Delta));
        PreviewKeyDown += OnKey;
        Loaded += async (_, _) => { Focus(); await Reload(); };
        Closed += (_, _) => { closed = true; CompositionTarget.Rendering -= Tick; cards.Clear(); cv.Children.Clear(); };
    }

    Button Btn(string t, Action a)
    {
        var b = new Button { Content = t, Template = (ControlTemplate)XamlReader.Parse(Tpl), Foreground = Brushes.White, Margin = new Thickness(3, 0, 3, 0), Cursor = Cursors.Hand };
        b.Click += (_, _) => a();
        return b;
    }

    UIElement MakeBar()
    {
        sourceBtn = Btn("Source : " + source, CycleSource);
        styleBtn = Btn("Style : " + Styles[cfg.Style].Name, CycleStyle);
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Reload(); };

        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(sourceBtn);
        sp.Children.Add(search);
        sp.Children.Add(styleBtn);
        sp.Children.Add(Btn("⚙", openSettings));
        sp.Children.Add(status);

        var bar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(150, 16, 16, 24)),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(8), Child = sp,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 40, 0, 0)
        };
        bar.MouseLeftButtonDown += (_, e) => e.Handled = true;
        return bar;
    }

    // Panneau affiché quand il n'y a rien à montrer (dossier absent, vide, erreur…)
    UIElement MakeEmpty()
    {
        emptyBtn = Btn("Ouvrir les paramètres", openSettings);
        emptyBtn.Margin = new Thickness(0, 18, 0, 0);
        emptyBtn.HorizontalAlignment = HorizontalAlignment.Center;
        var sp = new StackPanel { MaxWidth = 520 };
        sp.Children.Add(emptyTitle); sp.Children.Add(emptySub); sp.Children.Add(emptyBtn);
        empty = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(190, 16, 16, 24)), CornerRadius = new CornerRadius(18),
            Padding = new Thickness(32), Child = sp, Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        empty.MouseLeftButtonDown += (_, e) => e.Handled = true;
        return empty;
    }

    void ShowEmpty(string? title, string? sub, bool settingsBtn)
    {
        if (title == null) { empty.Visibility = Visibility.Collapsed; return; }
        emptyTitle.Text = title; emptySub.Text = sub ?? "";
        emptyBtn.Visibility = settingsBtn ? Visibility.Visible : Visibility.Collapsed;
        empty.Visibility = Visibility.Visible;
    }

    void OnKey(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        if (e.Key == Key.Tab) { CycleStyle(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox) return;
        switch (e.Key)
        {
            case Key.Left: Go(Sel - 1); break;
            case Key.Right: Go(Sel + 1); break;
            case Key.Enter: if (cards.Count > 0) Apply(cards[Sel].It); break;
            default: return;
        }
        e.Handled = true;
    }

    void CycleStyle()
    {
        cfg.Style = (cfg.Style + 1) % Styles.Length;
        styleBtn.Content = "Style : " + Styles[cfg.Style].Name;
        try { cfg.Save(); } catch { }
        Layout();
    }

    void CycleSource()
    {
        var l = Core.ActiveSources(cfg);
        source = l[(l.IndexOf(source) + 1) % l.Count];
        sourceBtn.Content = "Source : " + source;
        _ = Reload();
    }

    async Task Reload()
    {
        status.Text = "…";
        ShowEmpty(null, null, false);
        var q = search.Text.Trim();
        List<Item> items = new();
        string? title = null, sub = null;
        bool btn = false;
        try
        {
            if (source == "Local")
            {
                var (code, _) = Core.FolderState(cfg.Folder);
                if (code == 0) items = Core.ListImages(cfg.Folder);
                if (q != "")
                    items = items.Where(i => System.IO.Path.GetFileName(i.Local!).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
                if (items.Count == 0)
                {
                    btn = true;
                    switch (code)
                    {
                        case 1: title = "Aucun dossier de fonds d'écran"; sub = "Ajoute un dossier dans les paramètres pour commencer."; break;
                        case 2: title = "Dossier introuvable"; sub = cfg.Folder; break;
                        case 3: title = "Aucun fond d'écran dans ce dossier"; sub = cfg.Folder + "\nFormats acceptés : jpg, png, bmp, webp"; break;
                        default: title = "Aucun résultat"; sub = "Aucun fichier ne correspond à « " + q + " »."; btn = false; break;
                    }
                }
            }
            else
            {
                items = await Core.Online(source, q, cfg);
                if (items.Count == 0) { title = "Aucun résultat"; sub = "Essaie une autre recherche."; }
            }
        }
        catch (Exception ex) { title = "Impossible de charger " + source; sub = ex.Message; btn = source != "Wallhaven"; }
        if (closed) return;

        cv.Children.Clear(); cards.Clear();
        foreach (var it in items) cards.Add(MakeCard(it));
        pos = target = 0;
        Layout();
        status.Text = "";
        ShowEmpty(title, sub, btn);
    }

    Card MakeCard(Item it)
    {
        var c = new Card { It = it };
        c.Refl = new Rectangle { IsHitTestVisible = false, Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(.5, .5) };
        c.Box = new Border { Background = Placeholder, Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(.5, .5), BorderBrush = Edge };
        c.Box.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            int i = cards.IndexOf(c);
            if (i == Sel) Apply(it); else Go(i);
        };
        cv.Children.Add(c.Refl);
        cv.Children.Add(c.Box);
        return c;
    }

    void Go(double t)
    {
        if (cards.Count == 0) return;
        target = Math.Clamp(t, 0, cards.Count - 1);
        if (!ticking) { ticking = true; CompositionTarget.Rendering += Tick; }
    }

    void Tick(object? s, EventArgs e)
    {
        pos += (target - pos) * .2;
        if (Math.Abs(target - pos) < .003) { pos = target; CompositionTarget.Rendering -= Tick; ticking = false; }
        Layout();
    }

    static void Place(FrameworkElement e, double x, double y, double w, double h, double op)
    {
        Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
        e.Width = w; e.Height = h; e.Opacity = op; e.Visibility = Visibility.Visible;
    }

    // La galerie occupe toute la largeur de l'écran : on affiche toutes les cartes qui touchent l'écran,
    // d'un bord à l'autre. Les tailles sont proportionnelles à la largeur de l'écran.
    void Layout()
    {
        var s = Styles[cfg.Style];
        double k = Width / 1920.0, cx = Width / 2, cy = Height / 2 + 30;
        double W0 = s.W0 * k, H0 = s.H0 * k, SW = s.SW * k, SH = s.SH * k, Gap = s.Gap * k;
        for (int i = 0; i < cards.Count; i++)
        {
            var c = cards[i];
            double d = i - pos, ad = Math.Abs(d);
            double t = Math.Min(ad, 1);
            double w = W0 + (SW - W0) * t, h = H0 + (SH - H0) * t;
            double half = (W0 + SW) / 2 + Gap;
            double off = Math.Sign(d) * (ad <= 1 ? half * ad : half + (ad - 1) * (SW + Gap));
            double x = cx + off - w / 2, y = cy - h / 2 - s.Rise * k * t;
            c.Near = ad <= 40 && x + w > -60 && x < Width + 60;
            if (!c.Near)
            {
                c.Box.Visibility = Visibility.Collapsed; c.Refl.Visibility = Visibility.Collapsed;
                Unload(c);
                continue;
            }
            double op = Math.Max(.4, 1 - .09 * ad);
            Transform tr = s.Skew == 0 ? Transform.Identity : new SkewTransform(s.Skew, 0);

            Place(c.Box, x, y, w, h, op);
            c.Box.CornerRadius = new CornerRadius(s.Radius * k);
            c.Box.BorderThickness = new Thickness(2 * (1 - t));
            c.Box.RenderTransform = tr;
            Panel.SetZIndex(c.Box, 100 - (int)(ad * 10));

            if (s.Refl) Place(c.Refl, x, y + h + 8, w, h * .5, op);
            else c.Refl.Visibility = Visibility.Collapsed;
            EnsureLoaded(c);
        }
    }

    // Zone de la galerie : un clic entre deux fonds d'écran ne fait rien ; un clic au-dessus/en dessous ferme.
    bool InBand(double y)
    {
        var s = Styles[cfg.Style];
        double k = Width / 1920.0, mh = Math.Max(s.H0, s.SH) * k, cy = Height / 2 + 30;
        double top = cy - mh / 2 - s.Rise * k - 30;
        double bot = cy + mh / 2 + (s.Refl ? mh * .5 + 8 : 0) + 30;
        return y >= top && y <= bot;
    }

    // ---------- Flou de l'arrière-plan : capture du bureau, réduite puis floutée (léger, sans assombrir) ----------
    static BitmapSource? Capture(int level)
    {
        if (level <= 0) return null;
        try
        {
            var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            int div = level == 1 ? 3 : level == 2 ? 4 : 6, rad = level == 1 ? 1 : level == 2 ? 2 : 3;
            int sw = Math.Max(1, b.Width / div), sh = Math.Max(1, b.Height / div);
            var fmt = System.Drawing.Imaging.PixelFormat.Format32bppArgb;
            using var full = new System.Drawing.Bitmap(b.Width, b.Height, fmt);
            using (var g = System.Drawing.Graphics.FromImage(full)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
            using var small = new System.Drawing.Bitmap(sw, sh, fmt);
            using (var g = System.Drawing.Graphics.FromImage(small))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(full, 0, 0, sw, sh);
            }
            var data = small.LockBits(new System.Drawing.Rectangle(0, 0, sw, sh), System.Drawing.Imaging.ImageLockMode.ReadOnly, fmt);
            int stride = data.Stride;
            var px = new byte[stride * sh];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, px.Length);
            small.UnlockBits(data);
            BoxBlur(px, sw, sh, stride, rad); BoxBlur(px, sw, sh, stride, rad);
            var bs = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgr32, null, px, stride);
            bs.Freeze();
            return bs;
        }
        catch { return null; }
    }

    static void BoxBlur(byte[] p, int w, int h, int stride, int r)
    {
        var tmp = new byte[p.Length];
        int n = 2 * r + 1;
        for (int y = 0; y < h; y++)
            for (int c = 0; c < 3; c++)
            {
                int row = y * stride, sum = 0;
                for (int x = -r; x <= r; x++) sum += p[row + Math.Clamp(x, 0, w - 1) * 4 + c];
                for (int x = 0; x < w; x++)
                {
                    tmp[row + x * 4 + c] = (byte)(sum / n);
                    sum += p[row + Math.Min(w - 1, x + r + 1) * 4 + c] - p[row + Math.Max(0, x - r) * 4 + c];
                }
            }
        for (int x = 0; x < w; x++)
            for (int c = 0; c < 3; c++)
            {
                int sum = 0;
                for (int y = -r; y <= r; y++) sum += tmp[Math.Clamp(y, 0, h - 1) * stride + x * 4 + c];
                for (int y = 0; y < h; y++)
                {
                    p[y * stride + x * 4 + c] = (byte)(sum / n);
                    sum += tmp[Math.Min(h - 1, y + r + 1) * stride + x * 4 + c] - tmp[Math.Max(0, y - r) * stride + x * 4 + c];
                }
            }
    }

    // Après un changement de fond d'écran : on refait la capture (galerie masquée un instant)
    // pour que le flou montre le nouveau fond.
    async Task RefreshBackdrop()
    {
        int v = ++bgVer;
        await Task.Delay(450);
        if (closed || v != bgVer) return;
        Opacity = 0;
        await Task.Delay(90);
        BitmapSource? bs = null;
        try { bs = await Task.Run(() => Capture(cfg.Blur)); } catch { }
        if (closed) return;
        if (bs != null && v == bgVer) Background = new ImageBrush(bs) { Stretch = Stretch.Fill };
        if (v == bgVer) Opacity = 1;
    }

    // Seules ~13 miniatures sont en mémoire à la fois.
    async void EnsureLoaded(Card c)
    {
        if (c.State != 0) return;
        c.State = 1;
        try
        {
            var (img, refl) = await Task.Run(() => Core.Thumb(c.It));
            if (closed || !c.Near) { c.State = 0; return; }
            c.B.ImageSource = img; c.R.ImageSource = refl;
            c.Box.Background = c.B; c.Refl.Fill = c.R;
            c.State = 2;
        }
        catch { c.State = 3; }
    }

    void Unload(Card c)
    {
        if (c.State != 2) return;
        c.B.ImageSource = null; c.R.ImageSource = null;
        c.Box.Background = Placeholder; c.Refl.Fill = null;
        c.State = 0;
    }

    // Tout le travail lourd (téléchargement, fond d'écran, couleur d'accent) est hors du thread UI.
    async void Apply(Item it)
    {
        if (busy) return;
        busy = true;
        status.Text = "…";
        try
        {
            bool accent = cfg.Accent;
            var p = it.Local ?? await Core.Download(it);
            await Task.Run(() =>
            {
                Core.SetWallpaper(p);
                if (accent) { var (r, g, b) = Core.Dominant(p); Core.SetAccent(r, g, b); }
            });
            status.Text = "✓";
            if (cfg.Blur > 0) _ = RefreshBackdrop();
        }
        catch (Exception ex) { status.Text = "Erreur : " + ex.Message; }
        finally { busy = false; }
    }
}
