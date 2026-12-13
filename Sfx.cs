using System.IO;
using System.Media;

namespace WallSwitch;

/// <summary>Sons d'interface discrets, synthétisés en mémoire (aucun fichier audio). Coupés par Paramètres › Général › Sons de l'interface.</summary>
static class Sfx
{
    public static bool On = true;
    public enum Kind { Tick, Tab, Toggle, Open, Close, Apply }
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
            lock (cache) if (!cache.TryGetValue(k, out wav!)) cache[k] = wav = Wav(Make(k));
            using var p = new SoundPlayer(new MemoryStream(wav, false));
            p.Play();      // asynchrone : un nouveau son remplace le précédent
        }
        catch (Exception ex) { Log.Ex("Son", ex); On = false; }      // pas de carte son : on n'insiste pas
    }

    // Formes : sinus court à enveloppe exponentielle (clics), glissando doux (ouverture/fermeture), souffle filtré (onglets), carillon (fond appliqué)
    static float[] Make(Kind k) => k switch
    {
        Kind.Tick => Tone(2400, 2400, 0.022, 0.05, 260),
        Kind.Toggle => Mix(Tone(1500, 1500, 0.03, 0.09, 180), Tone(2100, 2100, 0.03, 0.06, 180), 0.018),
        Kind.Tab => Mix(Breath(0.12, 0.09), Tone(900, 1100, 0.07, 0.035, 40), 0),
        Kind.Open => Mix(Breath(0.16, 0.06), Tone(520, 880, 0.17, 0.07, 18), 0),
        Kind.Close => Mix(Breath(0.11, 0.05), Tone(860, 540, 0.12, 0.06, 26), 0),
        _ => Mix(Tone(880, 880, 0.24, 0.07, 14), Tone(1320, 1320, 0.22, 0.05, 16), 0.05),
    };

    static float[] Tone(double f0, double f1, double sec, double amp, double decay)
    {
        int n = (int)(sec * Rate);
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / n, f = f0 + (f1 - f0) * (1 - Math.Pow(1 - t, 3));      // glissando qui décélère
            ph += 2 * Math.PI * f / Rate;
            double attack = Math.Min(1, i / (0.004 * Rate));
            s[i] = (float)(Math.Sin(ph) * amp * attack * Math.Exp(-decay * i / Rate) * (1 - t * t));
        }
        return s;
    }

    static float[] Breath(double sec, double amp)
    {
        int n = (int)(sec * Rate);
        var s = new float[n];
        var r = new Random(7);
        double lp = 0;
        for (int i = 0; i < n; i++)
        {
            lp += 0.08 * (r.NextDouble() * 2 - 1 - lp);      // bruit filtré passe-bas : un souffle, pas un grésillement
            s[i] = (float)(lp * amp * 4 * Math.Sin(Math.PI * i / n));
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
