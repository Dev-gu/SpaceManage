using System.Text;

namespace SpaceManage.Core;

/// <summary>
/// A plain CSV log of everything Deep clean removed, so there is always a record of what went where.
/// Stored next to the settings: %LOCALAPPDATA%\SpaceManage\history.csv on Windows.
/// </summary>
public static class History
{
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(AppSettings.DataFolder, "history.csv");

    public static void Record(string action, string path, long bytes, string what)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataFolder);
                bool isNew = !File.Exists(FilePath);
                var sb = new StringBuilder();
                if (isNew) sb.AppendLine("Time,Action,Size,Bytes,What,Path");
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(',')
                  .Append(Csv(action)).Append(',')
                  .Append(Csv(Format.Size(bytes))).Append(',')
                  .Append(bytes).Append(',')
                  .Append(Csv(what)).Append(',')
                  .Append(Csv(path)).AppendLine();
                File.AppendAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { /* logging must never stop a cleanup */ }
        }
    }

    /// <summary>Makes sure the file exists so it can be opened from the app.</summary>
    public static string EnsureExists()
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.DataFolder);
                if (!File.Exists(FilePath)) File.WriteAllText(FilePath, "Time,Action,Size,Bytes,What,Path" + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
        return FilePath;
    }

    private static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}
