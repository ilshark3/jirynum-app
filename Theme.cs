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
    public string Style = "verre";
    public Color Background, Panel, Field, FieldHover, FieldPress, Border, Text, Text2, Accent, Edge;
    public double Radius, ButtonRadius, CardRadius, EdgeWidth, FontSize, BarScale;
    public FontFamily Font = new("Segoe UI");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");      // petits libellés (Cyberpunk) et tout le texte (Terminal)
    public bool Reflections, ShowFooter;

    // ---------- Les 5 styles et leurs thèmes ----------
    static string A(string hex, int alpha) => $"#{alpha:X2}{hex.TrimStart('#')}";
    static Look L(string style, string name, string bg, string panel, string field, string text, string text2, string accent)
    {
        var l = new Look { Style = style, Name = name, Background = bg, Panel = panel, Field = field, Text = text, Text2 = text2, Accent = accent, Font = "Segoe UI Variable Text", FontSize = 14 };
        bool dark = Luminance(Parse(bg, Colors.Black)) < .5;
        switch (style)
        {
            case "cyber":
                l.Font = "Bahnschrift"; l.PanelRadius = 3; l.ButtonRadius = 2; l.CardRadius = 3; l.EdgeWidth = 2; l.PanelOpacity = 94; l.Reflections = false;
                l.Border = A(accent, 0x66); break;
            case "verre":
                l.PanelRadius = 20; l.ButtonRadius = 14; l.CardRadius = 18; l.EdgeWidth = 2; l.PanelOpacity = 74; l.Reflections = true;
                l.Border = dark ? "#38FFFFFF" : "#2A000000"; break;
            case "nordique":
                l.Font = "Segoe UI Variable Display"; l.PanelRadius = 6; l.ButtonRadius = 4; l.CardRadius = 6; l.EdgeWidth = 2; l.PanelOpacity = 100; l.Reflections = false;
                l.Border = A(text, 0x22); break;
            case "terminal":
                l.Font = "Cascadia Mono"; l.PanelRadius = 0; l.ButtonRadius = 0; l.CardRadius = 0; l.EdgeWidth = 2; l.PanelOpacity = 96; l.Reflections = false;
                l.Border = text2; break;
            default:      // brutal
                l.Font = "Segoe UI"; l.FontSize = 15; l.PanelRadius = 0; l.ButtonRadius = 0; l.CardRadius = 0; l.EdgeWidth = 4; l.PanelOpacity = 100; l.Reflections = false;
                l.Border = text; l.Edge = text; break;
        }
        return l;
    }

    public static readonly StyleDef[] Styles =
    {
        new("cyber", "Cyberpunk sobre", "Fond très sombre, néon discret, coins coupés, libellés monospace", new[]
        {
            L("cyber", "Néon cyan",    "#0A0D12", "#10151C", "#18202A", "#E6F1FF", "#8A9BB0", "#00E5D4"),
            L("cyber", "Magenta nuit", "#0D0A12", "#15101C", "#201828", "#F2E8FF", "#A595B8", "#FF3DA8"),
            L("cyber", "Ambre",        "#0E0C08", "#16130D", "#221D14", "#FFF3E0", "#B5A487", "#FFB020"),
            L("cyber", "Givre",        "#EEF2F6", "#F7F9FB", "#E2E8EF", "#0B1220", "#4A5568", "#00708A"),
        }),
        new("verre", "Verre", "Panneaux translucides, coins très arrondis, ombres douces", new[]
        {
            L("verre", "Aurore", "#141826", "#1E2336", "#2A3048", "#FFFFFF", "#B4BCD6", "#8AB4FF"),
            L("verre", "Lagune", "#0B1E24", "#12303A", "#1A3F4B", "#F0FBFF", "#A6C6CF", "#4FD1C5"),
            L("verre", "Brume",  "#E8ECF4", "#F8FAFD", "#DDE3EE", "#141826", "#4E5670", "#2F5FCC"),
            L("verre", "Rosée",  "#F6EEF2", "#FDF9FB", "#EBDDE4", "#2A1520", "#6E5562", "#B83A72"),
        }),
        new("nordique", "Minimal nordique", "Aplats, beaucoup d'espace, bordures rares, typographie fine", new[]
        {
            L("nordique", "Neige",   "#F7F7F5", "#FFFFFF", "#ECECE8", "#1F2328", "#5F6670", "#3D6E8F"),
            L("nordique", "Bouleau", "#F3EFE8", "#FAF7F2", "#E7E1D6", "#2B2620", "#6B6257", "#5E6E42"),
            L("nordique", "Fjord",   "#1B2229", "#222B33", "#2C3640", "#ECEFF2", "#9AA5B1", "#88B4D0"),
            L("nordique", "Ardoise", "#2A2D31", "#32363B", "#3D4248", "#F2F2F0", "#A9AEB4", "#D9B38C"),
        }),
        new("terminal", "Rétro terminal", "Monospace partout, bordures de 1 px, couleurs phosphore", new[]
        {
            L("terminal", "Phosphore vert", "#050A05", "#081208", "#0E1E0E", "#33FF66", "#1FA845", "#66FF8C"),
            L("terminal", "Ambre",          "#0A0700", "#120D02", "#1E1604", "#FFB000", "#B07A00", "#FFCC4D"),
            L("terminal", "Bleu mainframe", "#001A33", "#002244", "#003060", "#CFE8FF", "#7FA8CC", "#4FC3F7"),
            L("terminal", "Papier",         "#F2EFE4", "#F8F6EE", "#E6E1D0", "#1A1A1A", "#555048", "#1F7A3A"),
        }),
        new("brutal", "Néo-brutaliste", "Gros contours, ombres pleines décalées, couleurs franches", new[]
        {
            L("brutal", "Crème",  "#FFF4D6", "#FFFFFF", "#FFE066", "#111111", "#3A3A3A", "#FF5C39"),
            L("brutal", "Menthe", "#D8F5E3", "#FFFFFF", "#A3E4FF", "#111111", "#333333", "#7B61FF"),
            L("brutal", "Bonbon", "#FFD6E8", "#FFFFFF", "#FFF27A", "#111111", "#3A3A3A", "#2D7DFF"),
            L("brutal", "Nuit",   "#161616", "#222222", "#2E2E2E", "#FFFFFF", "#CFCFCF", "#FFD23F"),
        }),
    };
    public static IEnumerable<Look> Builtins => Styles.SelectMany(s => s.Themes);
    public static StyleDef StyleOf(string id) => Styles.FirstOrDefault(s => s.Id == id) ?? Styles[1];
    public static bool IsBuiltin(Look l) => Builtins.Any(b => b.Style == l.Style && b.Name == l.Name);

    /// <summary>Ancienne config (sans style) : « Minimal » va vers Nordique, le reste vers Verre. Couleurs et réglages gardés tels quels.</summary>
    public static void Fix(Look? l)
    {
        if (l != null && Styles.All(s => s.Id != l.Style)) l.Style = l.Name == "Minimal" ? "nordique" : "verre";
    }

    /// <summary>Thème par défaut quand config.json n'a pas encore d'apparence : d'après l'ancien préréglage « Theme » (0 auto, 1 verre sombre, 2 verre clair, 3 minimal).</summary>
    public static Look Default(int oldTheme) => (oldTheme switch { 1 => Styles[1].Themes[0], 2 => Styles[1].Themes[2], 3 => Styles[2].Themes[2], _ => Styles[1].Themes[SystemLight() ? 2 : 0] }).Clone();

    public static Look SettingsLook(Config c) => c.Look ?? Default(c.Theme);
    public static Look GalleryLook(Config c) => !c.SameStyle && c.GalleryLook != null ? c.GalleryLook : SettingsLook(c);

    /// <summary>Auto-contrôle : texte principal ≥ 4,5:1 sur le fond, les panneaux et les champs de chaque thème intégré. Renvoie les échecs.</summary>
    public static List<string> Check()
    {
        var bad = new List<string>();
        foreach (var l in Builtins)
        {
            var t = From(l);
            var bg = t.Background; var pan = Over(t.Panel, bg); var fld = Over(t.Field, pan);
            foreach (var (what, c) in new[] { ("fond", bg), ("panneau", pan), ("champ", fld) })
                if (Contrast(t.Text, c) < 4.5) bad.Add($"{StyleOf(l.Style).Name} / {l.Name} : texte sur {what} {Contrast(t.Text, c):0.00}:1");
        }
        return bad;
    }

    public static Theme From(Look l)
    {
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
        t.FieldHover = Mix(t.Field, t.Text, .12);
        t.FieldPress = Mix(t.Field, t.Text, .25);
        t.Accent = l.Accent == "" ? AccentColor() : Parse(l.Accent, AccentColor());
        t.Edge = l.Edge == "" ? t.Accent : Parse(l.Edge, t.Accent);
        try { t.Font = new FontFamily(l.Font + ", Segoe UI"); } catch { }
        return t;
    }

    /// <summary>Lit #RRGGBB / #AARRGGBB ; null si la valeur n'est pas une couleur.</summary>
    public static Color? TryParse(string s)
    {
        try { return (Color)ColorConverter.ConvertFromString(s.Trim()); } catch { return null; }
    }
    static Color Parse(string s, Color def) => TryParse(s) ?? def;

    // Mélange a -> b (canaux et opacité)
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
        $"<Border x:Name='b' Background='{Hex(Field)}' CornerRadius='{(int)ButtonRadius}' Padding='14,6' BorderBrush='{Hex(Border)}' BorderThickness='{(Style == "brutal" ? 2 : Style == "terminal" ? 1 : 0)}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
        $"<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{Hex(FieldHover)}'/></Trigger>" +
        $"<Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='{Hex(Accent)}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
}
