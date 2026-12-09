using System.IO;

namespace VisualizadorMD;

/// <summary>
/// Traduce rutas de disco a direcciones https://visor.local/... y viceversa.
/// El documento se sirve con la misma estructura de carpetas que tiene en disco,
/// así las imágenes y enlaces relativos (incluidos "../") funcionan igual que en GitHub.
/// </summary>
public static class LocalFileHost
{
    public const string Host = "visor.local";
    public const string Filter = "https://" + Host + "/*";

    public static string ToUrl(string fullPath)
    {
        var p = fullPath.Replace('\\', '/');
        var prefix = "";
        if (p.StartsWith("//"))            // rutas de red \\servidor\recurso
        {
            prefix = "unc/";
            p = p[2..];
        }
        var segments = p.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString);
        return $"https://{Host}/{prefix}{string.Join('/', segments)}";
    }

    /// <summary>Devuelve la ruta local o null si la dirección no es de este host.</summary>
    public static string? ToPath(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase))
            return null;

        var p = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (p.StartsWith("unc/", StringComparison.OrdinalIgnoreCase))
            p = "//" + p[4..];

        p = p.Replace('/', Path.DirectorySeparatorChar);
        if (!Path.IsPathFullyQualified(p))
            return null;

        return Path.GetFullPath(p);
    }

    private static readonly Dictionary<string, string> Mime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif",
        [".webp"] = "image/webp", [".svg"] = "image/svg+xml", [".bmp"] = "image/bmp", [".ico"] = "image/x-icon",
        [".avif"] = "image/avif", [".css"] = "text/css", [".mp4"] = "video/mp4", [".webm"] = "video/webm",
        [".mp3"] = "audio/mpeg", [".wav"] = "audio/wav", [".woff"] = "font/woff", [".woff2"] = "font/woff2",
        [".ttf"] = "font/ttf", [".txt"] = "text/plain; charset=utf-8",
    };

    public static string MimeType(string path) =>
        Mime.TryGetValue(Path.GetExtension(path), out var m) ? m : "application/octet-stream";
}
