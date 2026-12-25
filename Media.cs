using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using MediaManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace WallSwitch;

/// <summary>Lecture en cours d'après le contrôle média de Windows (Spotify, navigateur, lecteurs…) : titre, artiste, pochette, et les boutons.</summary>
static class Media
{
    static MediaManager? manager;
    static GlobalSystemMediaTransportControlsSession? session;
    static bool starting;
    static int ver;
    public static string Title { get; private set; } = "";
    public static string Artist { get; private set; } = "";
    public static bool Playing { get; private set; }
    public static BitmapSource? Cover { get; private set; }
    /// <summary>Pochette réduite à quelques points : étirée, elle donne un fond flou sans effet coûteux.</summary>
    public static BitmapSource? Blur { get; private set; }
    /// <summary>Quelque chose a changé : les widgets se redessinent (fil de l'interface).</summary>
    public static event Action? Changed;

    public static async void Start()
    {
        if (manager != null || starting) return;
        starting = true;
        try
        {
            manager = await MediaManager.RequestAsync();
            manager.CurrentSessionChanged += (_, _) => Ui(Attach);
            Attach();
        }
        catch (Exception ex) { Log.Ex("Lecteur", ex); }
        finally { starting = false; }
    }

    public static void Stop()
    {
        if (manager == null) return;
        Detach(); manager = null;      // les abonnements du gestionnaire partent avec lui
        Title = Artist = ""; Playing = false; Cover = Blur = null;
    }

    public static void Toggle() => Try(s => s.TryTogglePlayPauseAsync());
    public static void Next() => Try(s => s.TrySkipNextAsync());
    public static void Previous() => Try(s => s.TrySkipPreviousAsync());
    static async void Try(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> f)
    {
        if (session == null) return;
        try { await f(session); } catch (Exception ex) { Log.Ex("Lecteur", ex); }
    }

    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    static void Attach()
    {
        Detach();
        session = manager?.GetCurrentSession();
        if (session != null)
        {
            session.MediaPropertiesChanged += OnProps;
            session.PlaybackInfoChanged += OnPlayback;
        }
        Read();
    }
    static void Detach()
    {
        if (session == null) return;
        session.MediaPropertiesChanged -= OnProps; session.PlaybackInfoChanged -= OnPlayback; session = null;
    }
    static void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => Ui(Read);
    static void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => Ui(() =>
    {
        Playing = session?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        Changed?.Invoke();
    });

    static async void Read()
    {
        int v = ++ver;
        var s = session;
        if (s == null) { Title = Artist = ""; Playing = false; Cover = Blur = null; Changed?.Invoke(); return; }
        try
        {
            Playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var p = await s.TryGetMediaPropertiesAsync();
            if (v != ver) return;
            Title = p?.Title ?? ""; Artist = p?.Artist ?? "";
            BitmapSource? cover = null, blur = null;
            if (p?.Thumbnail != null)
            {
                using var ws = await p.Thumbnail.OpenReadAsync();
                using var st = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(ws);
                var ms = new System.IO.MemoryStream(); await st.CopyToAsync(ms); ms.Position = 0;
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 200; b.StreamSource = ms; b.EndInit(); b.Freeze();
                cover = b;
                var small = new TransformedBitmap(b, new ScaleTransform(10.0 / b.PixelWidth, 10.0 / b.PixelWidth)); small.Freeze(); blur = small;
            }
            if (v != ver) return;
            Cover = cover; Blur = blur;
        }
        catch (Exception ex) { Log.Ex("Lecteur", ex); }
        Changed?.Invoke();
    }
}
