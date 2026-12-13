using System.IO;

namespace WallSwitch;

/// <summary>Sons d'interface discrets, synthétisés en mémoire, sauf le clic des boutons (Sons\clic.wav, intégré à l'exe). Coupés par Paramètres › Général › Sons de l'interface.</summary>
static class Sfx
{
    public static bool On = true;
    public enum Kind { Tick, Tab, On, Off, Open, Close, Apply, Clic }

    /// <summary>Le clic de l'utilisateur partout : boutons, onglets, listes déroulantes et leurs choix.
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
            lock (cache) if (!cache.TryGetValue(k, out wav!)) cache[k] = wav = Pin(k == Kind.Clic ? File("clic.wav") : Wav(Make(k)));
            // Windows lit le son dans notre mémoire pendant qu'il joue : le tableau est épinglé (ne bouge jamais), sinon le ramasse-miettes
            // le déplace quand la galerie alloue beaucoup, et le son grésille ou se coupe. Asynchrone : un nouveau son remplace le précédent.
            PlaySound(System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(wav, 0), IntPtr.Zero, 0x0004 | 0x0001 | 0x0002);      // SND_MEMORY | SND_ASYNC | SND_NODEFAULT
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

    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
    static byte[] Pin(byte[] src) { var a = GC.AllocateArray<byte>(src.Length, pinned: true); src.CopyTo(a, 0); return a; }      // tas épinglé : adresse fixe pour toujours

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
