using System.IO;
using System.Media;

namespace WallSwitch;

/// <summary>Sons d'interface discrets, synthétisés en mémoire, sauf le clic des boutons (Sons\clic.wav, intégré à l'exe). Coupés par Paramètres › Général › Sons de l'interface.</summary>
static class Sfx
{
    public static bool On = true;
    public enum Kind { Tick, Tab, On, Off, Open, Close, Apply, Clic }

    /// <summary>Clic sur n'importe quel bouton de l'application ; onglets et interrupteurs (ToggleButton) gardent leur propre son.</summary>
    public static void HookClicks() => System.Windows.EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.ButtonBase),
        System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new System.Windows.RoutedEventHandler((s, _) => { if (s is not System.Windows.Controls.Primitives.ToggleButton) Play(Kind.Clic); }));
    const int Rate = 44100;
    static readonly Dictionary<Kind, byte[]> cache = new();
    static long last;

    public static void Play(Kind k)
    {
        if (!On) return;
        long now = Environment.TickCount64;
        if (k == Kind.Tick && now - last < 45) return;      // molette rapide : pas de crépitement
        last = now;
        try
        {
            byte[] wav;
            lock (cache) if (!cache.TryGetValue(k, out wav!)) cache[k] = wav = k == Kind.Clic ? File("clic.wav") : Wav(Make(k));
            using var p = new SoundPlayer(new MemoryStream(wav, false));
            p.Play();      // asynchrone : un nouveau son remplace le précédent
        }
        catch (Exception ex) { Log.Ex("Son", ex); On = false; }      // pas de carte son : on n'insiste pas
    }

    // Petites frappes douces (type marimba : fondamentale + partiel aigu qui s'éteint plus vite), aucun bruit de souffle.
    // Activer = deux notes qui montent, désactiver = qui descendent.
    static float[] Make(Kind k) => k switch
    {
        Kind.Tick => Tap(1760, 0.05, 0.03, 90),
        Kind.Tab => Mix(Tap(587, 0.16, 0.07, 26), Tap(880, 0.14, 0.035, 30), 0.03),
        Kind.On => Mix(Tap(659, 0.12, 0.06, 30), Tap(988, 0.14, 0.06, 28), 0.05),
        Kind.Off => Mix(Tap(988, 0.12, 0.05, 30), Tap(659, 0.14, 0.05, 28), 0.05),
        Kind.Open => Mix(Tap(523, 0.18, 0.05, 20), Tap(784, 0.2, 0.05, 18), 0.06),
        Kind.Close => Mix(Tap(784, 0.14, 0.045, 26), Tap(523, 0.16, 0.045, 24), 0.05),
        _ => Mix(Mix(Tap(784, 0.2, 0.055, 14), Tap(988, 0.19, 0.045, 14), 0.045), Tap(1175, 0.16, 0.04, 16), 0.09),      // ≤ 250 ms
    };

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
    static float[] Mix(float[] a, float[] b, double offset)
    {
        int o = (int)(offset * Rate);
        var s = new float[Math.Max(a.Length, b.Length + o)];
        for (int i = 0; i < a.Length; i++) s[i] += a[i];
        for (int i = 0; i < b.Length; i++) s[i + o] += b[i];
        return s;
    }

    static byte[] File(string name)      // WAV PCM intégré à l'exe (Sons\)
    {
        using var src = typeof(Sfx).Assembly.GetManifestResourceStream(name)!;
        using var ms = new MemoryStream(); src.CopyTo(ms); return ms.ToArray();
    }

    static byte[] Wav(float[] s)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int data = s.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data);
        foreach (var v in s) w.Write((short)(Math.Clamp(v, -1f, 1f) * short.MaxValue));
        w.Flush();
        return ms.ToArray();
    }
}
