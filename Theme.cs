using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace WallSwitch;

/// <summary>Style graphique de la galerie (couleurs, arrondis). La couleur d'accent vient toujours de Windows.</summary>
sealed class Theme
{
    public static readonly string[] Names = { "Windows (auto)", "Verre sombre", "Verre clair", "Minimal" };

    public bool Dark;
    public Color Panel, Field, FieldHover, FieldPress, Border, Text, Accent;
    public double Radius, ButtonRadius;

    public static Theme Resolve(Config c)
    {
        int i = Math.Clamp(c.Theme, 0, Names.Length - 1);
        var t = i switch
        {
            1 => Glass(true),
            2 => Glass(false),
            3 => Minimal(),
            _ => Glass(!SystemLight())      // « Windows (auto) » : sombre ou clair selon Windows
        };
        t.Accent = AccentColor();
        return t;
    }

    static Theme Glass(bool dark) => dark
        ? new Theme { Dark = true, Panel = Color.FromArgb(222, 22, 22, 30), Field = Color.FromArgb(48, 255, 255, 255), FieldHover = Color.FromArgb(90, 255, 255, 255),
                      FieldPress = Color.FromArgb(130, 255, 255, 255), Border = Color.FromArgb(50, 255, 255, 255), Text = Colors.White, Radius = 18, ButtonRadius = 12 }
        : new Theme { Dark = false, Panel = Color.FromArgb(235, 246, 247, 251), Field = Color.FromArgb(38, 0, 0, 0), FieldHover = Color.FromArgb(70, 0, 0, 0),
                      FieldPress = Color.FromArgb(100, 0, 0, 0), Border = Color.FromArgb(60, 0, 0, 0), Text = Color.FromRgb(24, 24, 34), Radius = 18, ButtonRadius = 12 };

    static Theme Minimal() => new Theme
    {
        Dark = true, Panel = Color.FromArgb(240, 12, 12, 14), Field = Color.FromRgb(36, 36, 40), FieldHover = Color.FromRgb(52, 52, 58),
        FieldPress = Color.FromRgb(70, 70, 78), Border = Color.FromArgb(70, 255, 255, 255), Text = Colors.White, Radius = 6, ButtonRadius = 4
    };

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
