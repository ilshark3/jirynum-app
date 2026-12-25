using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace WallSwitch;

/// <summary>Apparence complète, enregistrée dans config.json (thème courant et thèmes perso). Couleurs en #RRGGBB ou #AARRGGBB.</summary>
public class Look
{
    public string Name { get; set; } = "Verre sombre";
    public string Background { get; set; } = "#14141C";     // fond de la fenêtre des paramètres
    public string Panel { get; set; } = "#16161E";          // panneaux : barre et pied de la galerie, tuiles des paramètres
    public string Field { get; set; } = "#30FFFFFF";        // boutons et champs
    public string Text { get; set; } = "#FFFFFF";
    public string Text2 { get; set; } = "#A8A8B8";          // texte secondaire
    public string Border { get; set; } = "#32FFFFFF";
    public string Accent { get; set; } = "";                // vide = couleur d'accent de Windows
    public string Edge { get; set; } = "";                  // contour de la carte sélectionnée ; vide = accent
    public int PanelOpacity { get; set; } = 87;             // % (panneaux de la galerie)
    public double PanelRadius { get; set; } = 18;
    public double ButtonRadius { get; set; } = 12;
    public double CardRadius { get; set; } = -1;            // -1 = selon le style de galerie
    public double EdgeWidth { get; set; } = 2;
    public string Font { get; set; } = "Segoe UI Variable Text";
    public double FontSize { get; set; } = 14;
    public bool Reflections { get; set; } = true;
    public bool ShowFooter { get; set; } = true;            // raccourcis en bas de la galerie
    public int BarScale { get; set; } = 100;                // % (barre du haut de la galerie)
    public string Style { get; set; } = "";                 // style visuel (Theme.Styles) ; vide = ancienne config, rattachée par Theme.Fix

    public Look Clone() => (Look)MemberwiseClone();
}

/// <summary>Un style visuel : formes, typographie, effets et mise en page des paramètres, avec ses thèmes de couleurs.</summary>
record StyleDef(string Id, string Name, string Desc, Look[] Themes);

/// <summary>Valeurs prêtes à l'emploi, calculées depuis un Look. Source unique pour la galerie et les paramètres.</summary>
sealed class Theme
{
    public bool Dark;
    public string Style = "fixe";
    public Color Background, Panel, Field, FieldHover, FieldPress, Border, Text, Text2, Accent, OnAccent, Edge;
    public double Radius, ButtonRadius, CardRadius, EdgeWidth, FontSize, BarScale;
    public FontFamily Font = new("Segoe UI");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");      // chiffres, tailles d'image, raccourcis
    public bool Reflections, ShowFooter;

    // ---------- Thèmes : couleurs tirées du fond d'écran (« dynamique ») ou fixes ----------
    static Look L(string style, string name, string bg, string panel, string field, string text, string text2, string accent) => new()
    {
        Style = style, Name = name, Background = bg, Panel = panel, Field = field, Text = text, Text2 = text2, Accent = accent,
        Border = text.Length == 7 ? "#1A" + text[1..] : text,      // filet : couleur du texte à 10 %
        Font = "Segoe UI Variable Text", FontSize = 14, PanelRadius = 10, ButtonRadius = 6, CardRadius = -1, EdgeWidth = 2, PanelOpacity = 94, Reflections = true
    };

    public static readonly StyleDef[] Styles =
    {
        new("dynamique", "Thèmes", "Teinte et accent tirés du fond d'écran actuel", new[]
        {
            L("dynamique", "Sombre", "", "", "", "", "", ""),
            L("dynamique", "Noir", "", "", "", "", "", ""),
            L("dynamique", "Intense", "", "", "", "", "", ""),
            L("dynamique", "Duo sombre", "", "", "", "", "", ""),
            L("dynamique", "Clair",  "", "", "", "", "", ""),
            L("dynamique", "Pastel", "", "", "", "", "", ""),
            L("dynamique", "Duo clair", "", "", "", "", "", ""),
        }),
        new("fixe", "Thèmes fixes", "Toujours les mêmes couleurs", new[]
        {
            L("fixe", "Graphite", "#161618", "#1C1C1F", "#27272B", "#EDEDEF", "#A1A1A8", "#D9B86C"),
            L("fixe", "Encre",    "#11141A", "#171B22", "#212630", "#E6EAF0", "#98A2B3", "#8DB4F0"),
            L("fixe", "Papier",   "#F4F2EE", "#FBFAF7", "#E9E6E0", "#1F1D1A", "#5E5A54", "#8A5A1E"),
            L("fixe", "Lin",      "#F3F4F6", "#FFFFFF", "#E7E9ED", "#17191C", "#555B65", "#2F5D9E"),
            L("fixe", "Forêt",    "#111613", "#171D19", "#212922", "#E4EDE6", "#9AAE9F", "#7FC79A"),
            L("fixe", "Océan",    "#0E1519", "#141C21", "#1D282E", "#E2ECF0", "#93A8B2", "#5CC2D6"),
            L("fixe", "Prune",    "#17121A", "#1E1722", "#2A202F", "#EEE6F1", "#AE9DB6", "#C79BE0"),
            L("fixe", "Braise",   "#18120F", "#1F1713", "#2B201A", "#F1E7E1", "#B5A196", "#F08A5D"),
            L("fixe", "Minuit",   "#0C0E16", "#12151F", "#1B1F2C", "#E3E6F2", "#959CB5", "#8C9AFF"),
            L("fixe", "Café",     "#15110E", "#1C1713", "#27201A", "#EDE4DA", "#AE9F8F", "#D4A373"),
            L("fixe", "Ardoise",  "#121417", "#181B1F", "#22262B", "#E5E8EC", "#9CA3AB", "#7FB2C9"),
            L("fixe", "Cerise",   "#170F12", "#1F1418", "#2C1C22", "#F2E4E8", "#B99AA4", "#F27B97"),
            L("fixe", "Sable",    "#F3EEE4", "#FAF7F0", "#E7E0D2", "#24201A", "#5F574B", "#9A5B13"),
            L("fixe", "Menthe",   "#EEF5F1", "#F8FCFA", "#DDEAE3", "#15201A", "#4D5E54", "#1F7A4D"),
            L("fixe", "Ciel",     "#EEF3F8", "#F9FBFD", "#DEE7F0", "#121A24", "#4C5A6B", "#1E62B8"),
            L("fixe", "Rose poudré", "#F7EEF0", "#FDF8F9", "#EDDDE1", "#231719", "#65505A", "#A33A5C"),
            L("fixe", "Lavande",  "#F1EFF7", "#FAF9FD", "#E3E0EE", "#1B1826", "#575270", "#5B45B0"),
        }),
    };
    public static IEnumerable<Look> Builtins => Styles.SelectMany(s => s.Themes);
    public static StyleDef StyleOf(string id) => Styles.FirstOrDefault(s => s.Id == id) ?? Styles[1];
    public static bool IsBuiltin(Look l) => Builtins.Any(b => b.Style == l.Style && b.Name == l.Name);

    /// <summary>Thème d'une ancienne config (sans style, ou style supprimé) : rattaché aux thèmes fixes, couleurs et réglages gardés tels quels.</summary>
    public static void Fix(Look? l)
    {
        if (l != null && Styles.All(s => s.Id != l.Style)) l.Style = "fixe";
    }

    /// <summary>Thème par défaut quand config.json n'a pas encore d'apparence : couleurs du fond d'écran, en sombre ou en clair selon Windows.</summary>
    public static Look Default(int oldTheme)
    {
        var l = Styles[0].Themes.First(t => t.Name == (oldTheme == 2 || oldTheme == 0 && SystemLight() ? "Clair" : "Sombre")).Clone();
        l.PanelRadius = 15; l.ButtonRadius = 11; l.CardRadius = 6;      // arrondis par défaut
        return l;
    }

    public static Look SettingsLook(Config c) => c.Look ?? Default(c.Theme);
    public static Look GalleryLook(Config c) => !c.SameStyle && c.GalleryLook != null ? c.GalleryLook : SettingsLook(c);

    // ---------- Couleurs du fond d'écran ----------
    static string? seedPath;
    static Color seed = Color.FromRgb(0x8D, 0xB4, 0xF0);
    static Color[] palette = Array.Empty<Color>();

    /// <summary>Image du fond d'écran actuel : dernier fond posé par WallSwitch, sinon celui de Windows.</summary>
    public static string? WallpaperPath()
    {
        var cur = Library.Current;
        foreach (var p in new[] { cur?.Image, cur?.Preview, Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string })
            if (!string.IsNullOrEmpty(p) && System.IO.File.Exists(p)) return p;
        return null;
    }

    /// <summary>Teinte de départ et palette (5 couleurs) du fond actuel ; recalculées seulement quand le fond change.</summary>
    public static (Color Seed, Color[] Palette) Wallpaper()
    {
        var p = WallpaperPath();
        if (p != seedPath)
        {
            seedPath = p;
            try { if (p != null) { palette = Core.Palette(p, 5); seed = palette.Length > 0 ? palette[0] : seed; } }
            catch { palette = Array.Empty<Color>(); }
        }
        return (seed, palette);
    }

    /// <summary>Palette tonale tirée d'une teinte : surfaces presque neutres teintées, accent pâle (sombre) ou profond (clair).</summary>
    public static Look Tonal(Look l, Color s, bool dark, double tint = .3, double depth = 0, Color? duo = null)
    {
        var (h, sat, _) = Hsl(s);
        double ns = Math.Min(sat, .5) * tint;      // surfaces : une nuance de la teinte (tint : plus ou moins marquée)
        var (ah, asat, _) = duo is Color d2 ? Hsl(d2) : (h, sat, 0);      // « Duo » : accent pris dans une autre couleur du fond
        double a = asat < .12 ? asat : Math.Clamp(asat, .35, .7);      // fond gris : accent gris aussi (sinon la teinte 0 donnerait du rose)
        var r = l.Clone();
        if (dark) { r.Background = Hex6(FromHsl(h, ns, .085 + depth)); r.Panel = Hex6(FromHsl(h, ns, .115 + depth)); r.Field = Hex6(FromHsl(h, ns, .17 + depth)); r.Text = Hex6(FromHsl(h, .1, .93)); r.Text2 = Hex6(FromHsl(h, .08, .68)); r.Accent = Hex6(FromHsl(ah, a, .76)); }
        else { r.Background = Hex6(FromHsl(h, ns, .955)); r.Panel = Hex6(FromHsl(h, ns, .985)); r.Field = Hex6(FromHsl(h, ns, .9)); r.Text = Hex6(FromHsl(h, .15, .11)); r.Text2 = Hex6(FromHsl(h, .1, .37)); r.Accent = Hex6(FromHsl(ah, a, .34)); }
        r.Border = "#1A" + r.Text[1..];
        return r;
    }

    /// <summary>Thème « couleurs du fond » rendu en couleurs fixes (base d'un thème perso).</summary>
    public static Look Resolved(Look l) => l.Style != "dynamique" ? l : Dyn(l, Wallpaper().Seed, Wallpaper().Palette is { Length: > 1 } p ? p[1] : Wallpaper().Seed);

    // Variantes du style « Thèmes » : sombre ou clair, teinte des surfaces, profondeur du noir, accent tiré de la 2e couleur du fond
    static readonly Dictionary<string, (bool Dark, double Tint, double Depth, bool Duo)> Variants = new()
    {
        ["Sombre"] = (true, .3, 0, false), ["Noir"] = (true, .12, -.06, false), ["Intense"] = (true, .8, 0, false), ["Duo sombre"] = (true, .3, 0, true),
        ["Clair"] = (false, .3, 0, false), ["Pastel"] = (false, .85, 0, false), ["Duo clair"] = (false, .3, 0, true),
    };
    static Look Dyn(Look l, Color seed, Color second)
    {
        var v = Variants.TryGetValue(l.Name, out var x) ? x : Variants["Sombre"];      // thème perso tiré d'un ancien « couleurs du fond » : sombre
        return Tonal(l, seed, v.Dark, v.Tint, v.Depth, v.Duo ? second : null);
    }

    /// <summary>Auto-contrôle : texte principal ≥ 4,5:1 sur le fond, les panneaux et les champs de chaque thème intégré,
    /// et pour les thèmes « couleurs du fond », sur 24 teintes de départ (toutes les couleurs vives et ternes). Renvoie les échecs.</summary>
    public static List<string> Check()
    {
        var bad = new List<string>();
        var cases = Styles[1].Themes.Select(l => (l, l.Name));
        for (int i = 0; i < 24; i++)
        {
            var s = FromHsl(i * 30 % 360, i < 12 ? .9 : .15, i < 12 ? .5 : .3);
            foreach (var t in Styles[0].Themes) cases = cases.Append((Dyn(t, s, FromHsl((i * 30 + 150) % 360, .6, .5)), $"{t.Name}, teinte {i}"));
        }
        foreach (var (l, name) in cases)
        {
            var t = From(l);
            var bg = t.Background; var pan = Over(t.Panel, bg); var fld = Over(t.Field, pan);
            foreach (var (what, c) in new[] { ("fond", bg), ("panneau", pan), ("champ", fld) })
                if (Contrast(t.Text, c) < 4.5) bad.Add($"{name} : texte sur {what} {Contrast(t.Text, c):0.00}:1");
            if (Contrast(t.OnAccent, t.Accent) < 4.5) bad.Add($"{name} : texte sur l'accent {Contrast(t.OnAccent, t.Accent):0.00}:1");
        }
        return bad;
    }

    public static Theme From(Look l)
    {
        l = Resolved(l);
        var t = new Theme
        {
            Style = StyleOf(l.Style).Id,
            Background = Parse(l.Background, Colors.Black), Field = Parse(l.Field, Colors.Gray), Text = Parse(l.Text, Colors.White),
            Text2 = Parse(l.Text2, Colors.Gray), Border = Parse(l.Border, Colors.Gray),
            Radius = l.PanelRadius, ButtonRadius = l.ButtonRadius, CardRadius = l.CardRadius, EdgeWidth = l.EdgeWidth,
            FontSize = Math.Clamp(l.FontSize, 10, 22), BarScale = Math.Clamp(l.BarScale, 50, 200) / 100.0,
            Reflections = l.Reflections, ShowFooter = l.ShowFooter
        };
        var p = Parse(l.Panel, Colors.Black);
        t.Panel = Color.FromArgb((byte)(Math.Clamp(l.PanelOpacity, 0, 100) * 255 / 100), p.R, p.G, p.B);
        t.Dark = Luminance(t.Background) < .5;
        t.FieldHover = Mix(t.Field, t.Text, .08);
        t.FieldPress = Mix(t.Field, t.Text, .16);
        t.Accent = l.Accent == "" ? AccentColor() : Parse(l.Accent, AccentColor());
        t.OnAccent = Contrast(Colors.White, t.Accent) >= Contrast(Color.FromRgb(20, 20, 22), t.Accent) ? Colors.White : Color.FromRgb(20, 20, 22);
        t.Edge = l.Edge == "" ? t.Accent : Parse(l.Edge, t.Accent);
        try { t.Font = new FontFamily(l.Font + ", Segoe UI"); } catch { }
        return t;
    }

    internal static (double H, double S, double L) Hsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), l = (mx + mn) / 2, d = mx - mn;
        if (d < 1e-6) return (0, 0, l);
        double s = d / (1 - Math.Abs(2 * l - 1));
        double h = mx == r ? 60 * (((g - b) / d) % 6) : mx == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        return ((h + 360) % 360, s, l);
    }
    internal static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h < 60 ? (c, x, 0d) : h < 120 ? (x, c, 0d) : h < 180 ? (0d, c, x) : h < 240 ? (0d, x, c) : h < 300 ? (x, 0d, c) : (c, 0d, x);
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
    /// <summary>Encre de la teinte « c » lisible à même le fond d'écran : claire sur une zone sombre, foncée sur une zone claire.</summary>
    public static Color Ink(Color c, bool light) { var (h, s, _) = Hsl(c); return FromHsl(h, s, light ? .86 : .18); }
    static string Hex6(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Lit #RRGGBB / #AARRGGBB ; null si la valeur n'est pas une couleur.</summary>
    public static Color? TryParse(string s)
    {
        try { return (Color)ColorConverter.ConvertFromString(s.Trim()); } catch { return null; }
    }
    static Color Parse(string s, Color def) => TryParse(s) ?? def;

    static Color Mix(Color a, Color b, double f) => Color.FromArgb((byte)(a.A + (b.A - a.A) * f), (byte)(a.R + (b.R - a.R) * f), (byte)(a.G + (b.G - a.G) * f), (byte)(a.B + (b.B - a.B) * f));

    /// <summary>Couleur posée sur un fond opaque (pour mesurer le contraste réel).</summary>
    public static Color Over(Color top, Color under) => Mix(Color.FromRgb(under.R, under.G, under.B), Color.FromRgb(top.R, top.G, top.B), top.A / 255.0);

    static double Lin(byte c) { double v = c / 255.0; return v <= .03928 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
    public static double Luminance(Color c) => .2126 * Lin(c.R) + .7152 * Lin(c.G) + .0722 * Lin(c.B);
    /// <summary>Rapport de contraste WCAG (1 à 21). 4,5 minimum pour du texte courant.</summary>
    public static double Contrast(Color a, Color b) { double x = Luminance(a), y = Luminance(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }

    static bool SystemLight()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is int v && v != 0; }
        catch { return false; }
    }

    // Couleur d'accent de Windows (celle que l'application met aussi à jour d'après le fond d'écran)
    public static Color AccentColor()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null) is int v)
                return Color.FromRgb((byte)(v & 0xFF), (byte)((v >> 8) & 0xFF), (byte)((v >> 16) & 0xFF));   // valeur stockée en ABGR
        }
        catch { }
        var g = SystemParameters.WindowGlassColor;
        return Color.FromRgb(g.R, g.G, g.B);
    }

    static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Modèle des boutons : fond du thème, survol, et couleur d'accent quand on appuie.</summary>
    public string ButtonXaml() =>
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
        $"<Border x:Name='b' Background='{Hex(Field)}' CornerRadius='{(int)ButtonRadius}' Padding='14,6' BorderBrush='{Hex(Border)}' BorderThickness='0'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
        $"<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{Hex(FieldHover)}'/></Trigger>" +
        $"<Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='{Hex(Accent)}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
}
