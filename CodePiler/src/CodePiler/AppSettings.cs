using System.Text.Json;
using System.Text.Json.Serialization;
using CodePiler.Core;

namespace CodePiler;

public class AppSettings
{
    public ConvertOptions Options { get; set; } = new();
    public bool AutoConvert { get; set; }
    public bool OpenWhenDone { get; set; } = true;
    public string LastFolder { get; set; } = "";

    static readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodePiler", "settings.json");
    static readonly JsonSerializerOptions json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(file)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), json) ?? new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, JsonSerializer.Serialize(this, json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
