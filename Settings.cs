using System.IO;
using System.Text.Json;

namespace GreentextLibrary;

/// <summary>Per-user app settings, stored in %APPDATA%\GreentextLibrary\settings.json.</summary>
public sealed class Settings
{
    public static Settings Current { get; set; } = new();

    public static string DefaultLibrary =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Greentexts");

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GreentextLibrary", "settings.json");

    public string LibraryPath { get; set; } = DefaultLibrary;
    public string Theme { get; set; } = "Blue";
    public double FontSize { get; set; } = 15;
    public int SortIndex { get; set; }
    public int FilterIndex { get; set; }
    public string? LastOpened { get; set; }
    public double Width { get; set; } = 1200;
    public double Height { get; set; } = 760;
    public double? Left { get; set; }
    public double? Top { get; set; }
    public bool Maximized { get; set; }
    public double ListWidth { get; set; } = 340;

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
                if (s != null)
                {
                    if (string.IsNullOrWhiteSpace(s.LibraryPath)) s.LibraryPath = DefaultLibrary;
                    return s;
                }
            }
        }
        catch { /* corrupt settings: start fresh */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* not fatal */ }
    }
}
