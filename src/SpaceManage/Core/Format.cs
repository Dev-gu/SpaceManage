namespace SpaceManage.Core;

public static class Format
{
    private static readonly string[] Units = { "bytes", "KB", "MB", "GB", "TB", "PB" };

    /// <summary>Formats a size the way File Explorer does (1 KB = 1024 bytes).</summary>
    public static string Size(long bytes)
    {
        if (bytes < 1024) return bytes == 1 ? "1 byte" : $"{bytes} bytes";
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        return v >= 100 ? $"{v:0} {Units[u]}" : v >= 10 ? $"{v:0.#} {Units[u]}" : $"{v:0.##} {Units[u]}";
    }

    public static string Count(long n, string singular, string plural) => n == 1 ? $"1 {singular}" : $"{n:N0} {plural}";
}
