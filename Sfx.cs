using System.IO;
using System.Runtime.InteropServices;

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
            Out(wav);
        }
        catch (Exception ex) { Log.Ex("Son", ex); On = false; }      // pas de carte son : on n'insiste pas
    }

    // Notes de ré majeur (Hz)
    const double A4 = 440, D5 = 587.33, A5 = 880, A6 = 1760;

    // Activer = quinte qui monte (ré → la), désactiver = qui descend, un peu moins fort (retirer n'est pas négatif, juste neutre).
    // Ouvrir = monte, fermer = descend. Clic et appliquer : frappes de clavier (Key).
    static float[] Make(Kind k, double pitch) => k switch
    {
        Kind.Tick => Tap(A6, 0.035, 0.02, 120),
        Kind.Clic => Thock(pitch),
        Kind.On => Mix(Tap(D5, 0.12, 0.042, 30), Tap(A5, 0.14, 0.042, 28), 0.05),
        Kind.Off => Mix(Tap(A5, 0.12, 0.036, 30), Tap(D5, 0.14, 0.036, 28), 0.05),
        Kind.Open => Mix(Tap(A4, 0.2, 0.05, 18), Tap(D5, 0.22, 0.05, 16), 0.06),
        Kind.Close => Mix(Tap(D5, 0.16, 0.045, 24), Tap(A4, 0.18, 0.045, 22), 0.05),
        // Appliquer = frappe « creamy » : touche enfoncée (grave, ronde, étouffée) puis remontée plus légère, ≈ 200 ms ; le son le plus présent
        _ => Mix(Key(1, 0.07, 165, 110, 0.7, 1.7, 0.13), Key(1.05, 0.1, 196, 131, 0.9, 0.7, 0.09), 0.085),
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
    static float[] Thock(double pitch) => Key(pitch, 0.18, 220, 147, 1, 0.6, 0.07);      // les graves paraissent moins forts : à peine plus d'énergie que l'ancien clic aigu, toujours le son le plus discret
    // Une frappe : « tac » de bruit filtré (soft : plus petit = plus étouffé ; 0,18 ≈ 1,3 kHz) + corps grave sur deux notes ;
    // damp < 1 : le corps résonne plus longtemps (son « creamy », rond).
    static float[] Key(double pitch, double soft, double f1, double f2, double damp, double gain, double sec)
    {
        int n = (int)(sec * Rate);
        var s = new float[n];
        var rnd = new Random((int)(pitch * 1000));
        double low = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            low += (rnd.NextDouble() * 2 - 1 - low) * soft;
            double tac = low * Math.Exp(-t * 900) * 0.3;
            double body = Math.Sin(2 * Math.PI * f1 * pitch * t) * Math.Exp(-t * 70 * damp) + 0.35 * Math.Sin(2 * Math.PI * f2 * pitch * t) * Math.Exp(-t * 55 * damp);
            double attack = Math.Min(1, i / (0.0008 * Rate)), tail = 1 - Math.Pow((double)i / n, 4);
            s[i] = (float)((tac + body * 0.055) * attack * tail * gain);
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

    // Une seule sortie audio, ouverte au premier son et gardée : PlaySound ouvrait et refermait la carte son à chaque son,
    // et beaucoup de sons d'affilée la faisaient décrocher une dizaine de secondes. Un nouveau son remplace le précédent (waveOutReset).
    // Windows lit le son dans notre mémoire pendant qu'il joue : le tableau est épinglé (ne bouge jamais), sinon le ramasse-miettes le déplace.
    static IntPtr dev, hdr;
    static void Out(byte[] wav)
    {
        lock (cache)      // sons immédiats (fil de l'interface) et différés (Task.Delay) : jamais deux à la fois sur la sortie
        {
            for (int tries = 0; ; tries++)
            {
                if (dev == IntPtr.Zero)
                {
                    var f = new WaveFmt { Tag = 1, Channels = 1, Rate = Rate, Bytes = Rate * 2, Align = 2, Bits = 16 };
                    if (waveOutOpen(out dev, uint.MaxValue, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) { dev = IntPtr.Zero; throw new IOException("waveOutOpen"); }
                    if (hdr == IntPtr.Zero) hdr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHdr>());
                    Marshal.StructureToPtr(new WaveHdr(), hdr, false);
                }
                waveOutReset(dev);
                waveOutUnprepareHeader(dev, hdr, Marshal.SizeOf<WaveHdr>());
                Marshal.StructureToPtr(new WaveHdr { Data = Marshal.UnsafeAddrOfPinnedArrayElement(wav, 44), Length = wav.Length - 44 }, hdr, false);      // 44 : en-tête WAV
                if (waveOutPrepareHeader(dev, hdr, Marshal.SizeOf<WaveHdr>()) == 0 && waveOutWrite(dev, hdr, Marshal.SizeOf<WaveHdr>()) == 0) return;
                waveOutClose(dev); dev = IntPtr.Zero;      // casque débranché, autre sortie : on rouvre une fois
                if (tries > 0) return;
            }
        }
    }
    struct WaveFmt { public short Tag, Channels; public int Rate, Bytes; public short Align, Bits, Extra; }
#pragma warning disable CS0649      // champs remplis par Windows
    struct WaveHdr { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
#pragma warning restore CS0649
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, uint device, ref WaveFmt f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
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
