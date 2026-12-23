using System.Runtime.InteropServices;

namespace WallSwitch;

/// <summary>Écoute de ce que joue le PC (boucle WASAPI : rien n'est enregistré, rien ne sort de l'application) et découpage en bandes
/// du grave à l'aigu pour le widget « Barres ». Un fil à part, lancé seulement tant que les barres sont visibles.</summary>
static class Audio
{
    public const int Bands = 64;
    const int N = 4096;
    static volatile float[] levels = new float[Bands];      // remplacé d'un bloc par le fil du son : lu sans verrou par l'interface
    public static float[] Levels => levels;

    static CancellationTokenSource? run;
    public static void Start()
    {
        if (run != null) return;
        var ct = (run = new CancellationTokenSource()).Token;
        new Thread(() => Loop(ct)) { IsBackground = true, Name = "Barres" }.Start();
    }
    public static void Stop() { if (run == null) return; run.Cancel(); run = null; levels = new float[Bands]; }

    static void Loop(CancellationToken ct)
    {
        bool logged = false;
        while (!ct.IsCancellationRequested)
        {
            try { Listen(ct); logged = false; }
            catch (Exception ex) { if (!logged) { logged = true; Log.Ex("Barres : écoute du son", ex); } }
            ct.WaitHandle.WaitOne(1000);      // sortie changée ou débranchée : on rouvre la sortie par défaut
        }
    }

    /// <summary>Écoute la sortie par défaut jusqu'à l'arrêt, ou jusqu'à ce que Windows en change.</summary>
    static void Listen(CancellationToken ct)
    {
        var en = (IEnum)new MMDeviceEnumerator();
        IDevice? dev = null; IClient? ac = null; ICapture? cap = null; IntPtr f = IntPtr.Zero;
        try
        {
            Ok(en.GetDefaultAudioEndpoint(0, 0, out dev));
            dev.GetId(out var id);
            var g = typeof(IClient).GUID; Ok(dev.Activate(ref g, 23, IntPtr.Zero, out var o)); ac = (IClient)o;
            Ok(ac.GetMixFormat(out f));
            int ch = Marshal.ReadInt16(f, 2), rate = Marshal.ReadInt32(f, 4), bits = Marshal.ReadInt16(f, 14);
            if (bits != 32) throw new NotSupportedException("format de sortie " + bits + " bits");      // le mélangeur de Windows est toujours en flottant 32 bits
            Ok(ac.Initialize(0, 0x20000, 2000000, 0, f, IntPtr.Zero));      // 0x20000 : boucle (ce qui sort des haut-parleurs)
            g = typeof(ICapture).GUID; Ok(ac.GetService(ref g, out o)); cap = (ICapture)o;
            Ok(ac.Start());

            var ring = new float[N]; var buf = Array.Empty<float>(); var target = new double[Bands];
            double peak = .01; int at = 0; long last = 0, check = Environment.TickCount64, prev = check;
            while (!ct.WaitHandle.WaitOne(12))
            {
                while (true)
                {
                    Ok(cap.GetNextPacketSize(out var n));
                    if (n == 0) break;
                    Ok(cap.GetBuffer(out var p, out n, out var flags, out _, out _));
                    int len = (int)n * ch;
                    if (buf.Length < len) buf = new float[len];
                    if ((flags & 2) != 0) Array.Clear(buf, 0, len); else Marshal.Copy(p, buf, 0, len);      // 2 : silence
                    cap.ReleaseBuffer(n);
                    for (int i = 0; i < len; i += ch) { float s = 0; for (int c = 0; c < ch; c++) s += buf[i + c]; ring[at] = s / ch; at = (at + 1) % N; }
                    last = Environment.TickCount64;
                }
                long now = Environment.TickCount64; double dt = (now - prev) / 1000.0; prev = now;
                if (now - last > 60) Array.Clear(target);      // plus rien ne joue : Windows n'envoie plus de paquets
                else Analyse(ring, at, rate, target);
                peak = Math.Max(.004, Math.Max(target.Max(), peak * Math.Pow(.9, dt)));      // sensibilité automatique : les barres gardent la même hauteur à bas volume
                var old = levels; var next = new float[Bands];
                for (int i = 0; i < Bands; i++)
                {
                    double v = Math.Pow(target[i] / peak, .7), o0 = old[i];
                    next[i] = (float)(v > o0 ? o0 + (v - o0) * Math.Min(1, dt * 28) : Math.Max(v, o0 - dt * (.6 + o0 * 1.6)));      // monte vite, retombe doucement
                }
                if (!ct.IsCancellationRequested) levels = next;
                if (now - check > 2000)      // casque branché : la sortie par défaut n'est plus la même
                {
                    check = now;
                    if (en.GetDefaultAudioEndpoint(0, 0, out var d2) == 0) { d2.GetId(out var id2); Marshal.ReleaseComObject(d2); if (id2 != id) return; }
                }
            }
        }
        finally
        {
            try { ac?.Stop(); } catch { }
            if (f != IntPtr.Zero) Marshal.FreeCoTaskMem(f);
            foreach (var c in new object?[] { cap, ac, dev, en }) if (c != null) Marshal.ReleaseComObject(c);
        }
    }
    static void Ok(int hr) => Marshal.ThrowExceptionForHR(hr);

    static readonly double[] window = Enumerable.Range(0, N).Select(i => .5 - .5 * Math.Cos(2 * Math.PI * i / (N - 1))).ToArray();
    internal static double Edge(int i) => 45 * Math.Pow(12000 / 45.0, i / (double)Bands);      // bandes de même largeur à l'oreille, de 45 Hz à 12 kHz
    /// <summary>Niveau de chaque bande ; « start » = plus ancien échantillon de l'anneau.</summary>
    internal static void Analyse(float[] ring, int start, int rate, double[] bands)
    {
        var re = new double[N]; var im = new double[N];
        for (int i = 0; i < N; i++) re[i] = ring[(start + i) % N] * window[i];
        Fft(re, im);
        double Mag(int k) => Math.Sqrt(re[k] * re[k] + im[k] * im[k]) * 4 / N;
        for (int b = 0; b < bands.Length; b++)
        {
            double lo = Edge(b) * N / rate, hi = Edge(b + 1) * N / rate, m = 0;
            if (hi - lo < 1) { double x = (lo + hi) / 2; int k = (int)x; m = Mag(k) * (1 - (x - k)) + Mag(k + 1) * (x - k); }      // graves : bande plus étroite qu'un point, on interpole
            else for (int k = (int)Math.Ceiling(lo); k < hi && k < N / 2; k++) m = Math.Max(m, Mag(k));
            bands[b] = m * Math.Sqrt(Edge(b) / 45);      // la musique a bien moins d'énergie dans l'aigu : on rééquilibre
        }
    }

    static void Fft(double[] re, double[] im)
    {
        for (int i = 1, j = 0; i < N; i++)
        {
            int bit = N >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= N; len <<= 1)
        {
            double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < N; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = i; k < i + len / 2; k++)
                {
                    int q = k + len / 2;
                    double xr = re[q] * cr - im[q] * ci, xi = re[q] * ci + im[q] * cr;
                    re[q] = re[k] - xr; im[q] = im[k] - xi; re[k] += xr; im[k] += xi;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }

    // ---------- WASAPI (interfaces COM de Windows ; les méthodes sans paramètre ne servent qu'à garder l'ordre) ----------
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnum { void EnumAudioEndpoints(); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        void OpenPropertyStore();
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClient
    {
        [PreserveSig] int Initialize(int mode, int flags, long duration, long period, IntPtr format, IntPtr session);
        void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported();
        [PreserveSig] int GetMixFormat(out IntPtr format);
        void GetDevicePeriod();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void Reset(); void SetEventHandle();
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }
    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICapture
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong pos, out ulong qpc);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
