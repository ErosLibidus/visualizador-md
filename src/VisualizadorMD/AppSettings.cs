using System.IO;
using System.Text.Json;

namespace VisualizadorMD;

public enum AppTheme { Sistema, Claro, Oscuro }

/// <summary>Preferencias guardadas en %LOCALAPPDATA%\VisualizadorMD\settings.json.</summary>
public class AppSettings
{
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VisualizadorMD");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public AppTheme Theme { get; set; } = AppTheme.Sistema;
    public double Width { get; set; } = 1000;
    public double Height { get; set; } = 780;
    public bool Maximized { get; set; }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { /* archivo dañado: se usan los valores por defecto */ }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* no es crítico */ }
    }
}
