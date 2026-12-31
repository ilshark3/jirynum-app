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
    static TimeSpan pos, len; static DateTimeOffset posAt;
    /// <summary>Durée du morceau ; zéro si le lecteur ne la donne pas.</summary>
    public static TimeSpan Length => len;
    /// <summary>Position, avancée depuis la dernière mise à jour du lecteur quand ça joue.</summary>
    public static TimeSpan Position { get { var p = pos + (Playing && posAt != default ? DateTimeOffset.Now - posAt : TimeSpan.Zero); return p < TimeSpan.Zero ? TimeSpan.Zero : p > len ? len : p; } }
    /// <summary>Pochette réduite à quelques points : étirée, elle donne un fond flou sans effet coûteux.</summary>
    public static BitmapSource? Blur { get; private set; }
    /// <summary>Couleur vive de la pochette ; null sans pochette ou si elle est en noir et blanc.</summary>
    public static System.Windows.Media.Color? Tint { get; private set; }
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
        ver++; Detach(); manager = null;      // les abonnements du gestionnaire partent avec lui
        Title = Artist = ""; Playing = false; Cover = Blur = null; Tint = null; pos = len = TimeSpan.Zero; posAt = default;
    }

    public static void Toggle() => Try(s => s.TryTogglePlayPauseAsync());
    public static void Next() => Try(s => s.TrySkipNextAsync());
    public static void Previous() => Try(s => s.TrySkipPreviousAsync());
    /// <summary>Va à cette part du morceau (0 à 1) ; sans effet si le lecteur ne le permet pas.</summary>
    public static async void Seek(double part)
    {
        if (session is not { } s || len.TotalSeconds < 1) return;
        try
        {
            if (s.GetPlaybackInfo()?.Controls.IsPlaybackPositionEnabled != true) return;
            var to = len * Math.Clamp(part, 0, 1);
            if (!await s.TryChangePlaybackPositionAsync((s.GetTimelineProperties().StartTime + to).Ticks) || s != session) return;
            pos = to; posAt = DateTimeOffset.Now; Changed?.Invoke();      // sans attendre que le lecteur l'annonce
        }
        catch (Exception ex) { Log.Ex("Lecteur", ex); }
    }
    static async void Try(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> f)
    {
        if (session == null) return;
        try { await f(session); } catch (Exception ex) { Log.Ex("Lecteur", ex); }
    }

    /// <summary>Sur le fil de l'interface ; un lecteur qui se ferme juste à ce moment peut refuser de répondre.</summary>
    static void Ui(Action a) => Application.Current?.Dispatcher.BeginInvoke(() => { try { a(); } catch (Exception ex) { Log.Ex("Lecteur", ex); } });

    static void Attach()
    {
        Detach();
        session = manager?.GetCurrentSession();
        if (session != null)
        {
            session.MediaPropertiesChanged += OnProps;
            session.PlaybackInfoChanged += OnPlayback;
            session.TimelinePropertiesChanged += OnTimeline;
        }
        Read();
    }
    static void Detach()
    {
        if (session == null) return;
        session.MediaPropertiesChanged -= OnProps; session.PlaybackInfoChanged -= OnPlayback; session.TimelinePropertiesChanged -= OnTimeline; session = null;
    }
    static void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => Ui(Read);
    static void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) => Ui(() => { Timeline(); Changed?.Invoke(); });
    static void Timeline()
    {
        var tl = session?.GetTimelineProperties();
        if (tl == null) { pos = len = TimeSpan.Zero; posAt = default; return; }
        len = tl.EndTime - tl.StartTime; pos = tl.Position - tl.StartTime; posAt = tl.LastUpdatedTime;
    }
    static void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => Ui(() =>
    {
        Playing = session?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        Timeline(); Changed?.Invoke();
    });

    static async void Read()
    {
        int v = ++ver;
        var s = session;
        if (s == null) { Title = Artist = ""; Playing = false; Cover = Blur = null; Tint = null; Timeline(); Changed?.Invoke(); return; }
        try
        {
            Playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            Timeline();
            var p = await s.TryGetMediaPropertiesAsync();
            if (v != ver) return;
            Title = p?.Title ?? ""; Artist = p?.Artist ?? "";
            BitmapSource? cover = null, blur = null;
            if (p?.Thumbnail != null)
            {
                using var ws = await p.Thumbnail.OpenReadAsync();
                using var st = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(ws);
                var ms = new System.IO.MemoryStream(); await st.CopyToAsync(ms); ms.Position = 0;
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 480; b.StreamSource = ms; b.EndInit(); b.Freeze();
                cover = b;
                var small = new TransformedBitmap(b, new ScaleTransform(10.0 / b.PixelWidth, 10.0 / b.PixelWidth)); small.Freeze(); blur = small;
            }
            if (v != ver) return;
            Cover = cover; Blur = blur; Tint = cover == null ? null : Core.Vivid(cover);
        }
        catch (Exception ex) { Log.Ex("Lecteur", ex); if (v != ver) return; Cover = Blur = null; Tint = null; }      // pas la pochette du morceau d'avant
        Changed?.Invoke();
    }
}
