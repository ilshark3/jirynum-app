using System.IO;

namespace WallSwitch;

/// <summary>Sons d'interface discrets, tous synthétisés en mémoire (aucun fichier audio). Coupés par Paramètres › Général › Sons de l'interface.</summary>
/// <remarks>Une seule famille : petites frappes de marimba, toutes dans la gamme de ré majeur (ré, mi, fa#, la, si), donc toujours accordées entre elles.
/// Volume selon la fréquence d'écoute : tic et clic (entendus sans arrêt) les plus discrets, puis activer / désactiver,
/// ouvrir / fermer la galerie, et « fond appliqué » le plus présent (le moment qui compte).</remarks>
static class Sfx
{
    public static bool On = true;
    public static double Volume = 1;      // Paramètres › Général › Volume des sons (0 à 1)
    public enum Kind { Tick, Clic, On, Off, Open, Close, Apply }

    /// <summary>Le clic partout : boutons, onglets, listes déroulantes et leurs choix.
    /// Pas sur les interrupteurs et cases (son activer / désactiver), ni les champs de saisie et curseurs.</summary>
    public static void HookClicks()
    {
        static void Hook(Type t, System.Windows.RoutedEvent ev, Func<object, bool> when) =>
            System.Windows.EventManager.RegisterClassHandler(t, ev, new System.Windows.RoutedEventHandler((s, _) => { if (when(s)) Play(Kind.Clic); }), true);
        Hook(typeof(System.Windows.Controls.Primitives.ButtonBase), System.Windows.Controls.Primitives.ButtonBase.ClickEvent,
            s => s is not System.Windows.Controls.Primitives.ToggleButton || s is System.Windows.Controls.RadioButton);
        Hook(typeof(System.Windows.Controls.ComboBox), System.Windows.UIElement.PreviewMouseLeftButtonDownEvent, s => !((System.Windows.Controls.ComboBox)s).IsDropDownOpen);
        Hook(typeof(System.Windows.Controls.ComboBoxItem), System.Windows.UIElement.PreviewMouseLeftButtonUpEvent, _ => true);
    }
    const int Rate = 44100, Variants = 5;
    static readonly Dictionary<int, byte[]> cache = new();
    static long last;

    /// <summary>Joue un son ; « delay » : attendre que le mouvement se pose (Motion.Land) pour que le son tombe avec lui.</summary>
    public static void Play(Kind k, int delay = 0)
    {
        if (!On) return;
        if (delay > 0) { _ = Task.Delay(delay).ContinueWith(_ => Play(k)); return; }
        long now = Environment.TickCount64;
        if (k is Kind.Tick or Kind.Clic && now - last < 45) return;      // molette ou clics rapides : pas de crépitement
        last = now;
        try
        {
            int v = k == Kind.Clic ? Random.Shared.Next(Variants) : 0;      // clic : hauteur qui varie de ±3 %, pour éviter l'effet mitraillette
            int vol = (int)Math.Round(Math.Clamp(Volume, 0, 1) * 20), key = ((int)k * 8 + v) * 32 + vol;      // volume par crans de 5 % : un son par cran, gardé (jamais libéré pendant qu'il joue)
            if (vol == 0) return;
            byte[] wav;
            lock (cache) if (!cache.TryGetValue(key, out wav!)) cache[key] = wav = Pin(Wav(Make(k, 1 + (v - Variants / 2) * 0.015), vol / 20.0));
            // Windows lit le son dans notre mémoire pendant qu'il joue : le tableau est épinglé (ne bouge jamais), sinon le ramasse-miettes
            // le déplace quand la galerie alloue beaucoup, et le son grésille ou se coupe. Asynchrone : un nouveau son remplace le précédent.
            PlaySound(System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(wav, 0), IntPtr.Zero, 0x0004 | 0x0001 | 0x0002);      // SND_MEMORY | SND_ASYNC | SND_NODEFAULT
        }
        catch (Exception ex) { Log.Ex("Son", ex); On = false; }      // pas de carte son : on n'insiste pas
    }

    // Notes de ré majeur (Hz)
    const double A4 = 440, D5 = 587.33, Fs5 = 739.99, A5 = 880, D6 = 1174.66, A6 = 1760;

    // Activer = quinte qui monte (ré → la), désactiver = qui descend, un peu moins fort (retirer n'est pas négatif, juste neutre).
    // Ouvrir = monte, fermer = descend. Appliquer = arpège ré-fa#-la-ré : le seul son à trois notes.
    static float[] Make(Kind k, double pitch) => k switch
    {
        Kind.Tick => Tap(A6, 0.035, 0.02, 120),
        Kind.Clic => Thock(pitch),
        Kind.On => Mix(Tap(D5, 0.12, 0.042, 30), Tap(A5, 0.14, 0.042, 28), 0.05),
        Kind.Off => Mix(Tap(A5, 0.12, 0.036, 30), Tap(D5, 0.14, 0.036, 28), 0.05),
        Kind.Open => Mix(Tap(A4, 0.2, 0.05, 18), Tap(D5, 0.22, 0.05, 16), 0.06),
        Kind.Close => Mix(Tap(D5, 0.16, 0.045, 24), Tap(A4, 0.18, 0.045, 22), 0.05),
        _ => Mix(Mix(Mix(Tap(D5, 0.22, 0.06, 14), Tap(Fs5, 0.2, 0.055, 14), 0.055), Tap(A5, 0.2, 0.055, 15), 0.11), Tap(D6, 0.22, 0.065, 12), 0.165),      // ≈ 390 ms
    };

    // Petite frappe douce (type marimba : fondamentale + partiel aigu qui s'éteint plus vite), aucun bruit de souffle.
    static float[] Tap(double f, double sec, double amp, double decay)
    {
        int n = (int)(sec * Rate);
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate, fall = 1 - 0.02 * Math.Min(1, t * 40);      // la note se pose : très léger glissement vers le bas
            double attack = Math.Min(1, i / (0.0015 * Rate)), tail = 1 - Math.Pow((double)i / n, 4);      // attaque sans clic, fin sans coupure
            double v = Math.Sin(2 * Math.PI * f * fall * t) * Math.Exp(-decay * t) + 0.25 * Math.Sin(2 * Math.PI * f * 3.98 * t) * Math.Exp(-decay * 3 * t);
            s[i] = (float)(v * amp * attack * tail);
        }
        return s;
    }
    // Frappe de clavier mécanique à switch linéaire lubrifié (« thock ») : un claquement court et étouffé (bruit filtré, 3 ms)
    // posé sur un corps grave qui résonne à peine (la et ré graves de la gamme), rien d'aigu. Graine fixe : chaque variante sonne pareil.
    static float[] Thock(double pitch)
    {
        int n = (int)(0.07 * Rate);
        var s = new float[n];
        var rnd = new Random((int)(pitch * 1000));
        double low = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            low += (rnd.NextDouble() * 2 - 1 - low) * 0.18;      // bruit passé dans un filtre doux (≈ 1,3 kHz) : un « tac » mat, pas un cliquetis
            double tac = low * Math.Exp(-t * 900) * 0.3;
            double body = Math.Sin(2 * Math.PI * 220 * pitch * t) * Math.Exp(-t * 70) + 0.35 * Math.Sin(2 * Math.PI * 147 * pitch * t) * Math.Exp(-t * 55);
            double attack = Math.Min(1, i / (0.0008 * Rate)), tail = 1 - Math.Pow((double)i / n, 4);
            s[i] = (float)((tac + body * 0.055) * attack * tail * 0.6);      // les graves paraissent moins forts : à peine plus d'énergie que l'ancien clic aigu, toujours le son le plus discret
        }
        return s;
    }
    static float[] Mix(float[] a, float[] b, double offset)
    {
        int o = (int)(offset * Rate);
        var s = new float[Math.Max(a.Length, b.Length + o)];
        for (int i = 0; i < a.Length; i++) s[i] += a[i];
        for (int i = 0; i < b.Length; i++) s[i + o] += b[i];
        return s;
    }

    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
    static byte[] Pin(byte[] src) { var a = GC.AllocateArray<byte>(src.Length, pinned: true); src.CopyTo(a, 0); return a; }      // tas épinglé : adresse fixe pour toujours

    static byte[] Wav(float[] s, double gain)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int data = s.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data);
        foreach (var v in s) w.Write((short)(Math.Clamp(v * gain, -1, 1) * short.MaxValue));
        w.Flush();
        return ms.ToArray();
    }
}
