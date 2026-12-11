using System.IO;

namespace WallSwitch;

/// <summary>Journal de diagnostic (%APPDATA%\WallSwitch\log.txt, plafonné à 256 Ko) : événements clés et erreurs qui étaient jusqu'ici avalées en silence.</summary>
static class Log
{
    public static readonly string FilePath = System.IO.Path.Combine(Core.AppDir, "log.txt");
    static readonly object gate = new();

    public static void Write(string msg)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Core.AppDir);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 256 * 1024) File.Delete(FilePath);
                File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
        }
        catch { }
    }

    public static void Ex(string where, Exception ex) => Write(where + " : " + ex);
}
