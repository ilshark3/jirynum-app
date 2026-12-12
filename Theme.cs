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

    public Look Clone() => (Look)MemberwiseClone();
}

/// <summary>Valeurs prêtes à l'emploi, calculées depuis un Look. Source unique pour la galerie et les paramètres.</summary>
sealed class Theme
{
    public static readonly string[] Names = { "Windows (auto)", "Verre sombre", "Verre clair", "Minimal" };

    public bool Dark;
    public Color Background, Panel, Field, FieldHover, FieldPress, Border, Text, Text2, Accent, Edge;
    public double Radius, ButtonRadius, CardRadius, EdgeWidth, FontSize, BarScale;
    public FontFamily Font = new("Segoe UI");
    public bool Reflections, ShowFooter;

    /// <summary>Préréglages. « Windows (auto) » prend la version sombre ou claire selon le réglage de Windows.</summary>
    public static Look Preset(int i) => Math.Clamp(i, 0, Names.Length - 1) switch
    {
        1 => new Look(),
        2 => new Look { Name = Names[2], Background = "#F3F4F8", Panel = "#F6F7FB", PanelOpacity = 92, Field = "#26000000", Text = "#181822", Text2 = "#5A5A6A", Border = "#3C000000" },
        3 => new Look { Name = Names[3], Background = "#0C0C0E", Panel = "#0C0C0E", PanelOpacity = 94, Field = "#242428", Text = "#FFFFFF", Text2 = "#9A9AA2", Border = "#46FFFFFF", PanelRadius = 6, ButtonRadius = 4, CardRadius = 4 },
        _ => With(SystemLight() ? Preset(2) : Preset(1), Names[0])
    };
    static Look With(Look l, string name) { l.Name = name; return l; }

    public static Theme Resolve(Config c) => From(c.Look ?? Preset(c.Theme));

    public static Theme From(Look l)
    {
        var t = new Theme
        {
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
        $"<Border x:Name='b' Background='{Hex(Field)}' CornerRadius='{(int)ButtonRadius}' Padding='14,6'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
        $"<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{Hex(FieldHover)}'/></Trigger>" +
        $"<Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='{Hex(Accent)}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
}
