using System.Text.Json;

namespace mazal.LenovoChargingLimit;

/// <summary>Saved settings. Limit is null when never chosen or not a supported preset.</summary>
internal readonly record struct Settings(int? Limit, int ExitSleepLimit)
{
    public static Settings Default => new(null, ChargeController.DefaultExitSleepLimit);
}

internal static class SettingsStore
{
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "mazal", "LenovoChargingLimit", "settings.json");

    public static Settings Load()
    {
        try
        {
            return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath)) : Settings.Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Settings.Default;
        }
    }

    public static void Save(Settings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, Serialize(settings));
        File.Move(temp, FilePath, overwrite: true);
    }

    public static Settings Parse(string json)
    {
        var result = Settings.Default;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return result;
            // Ignore values outside the supported presets.
            if (ReadInt(root, "limit") is int limit && ChargeController.IsPreset(limit))
                result = result with { Limit = limit };
            if (ReadInt(root, "exitSleepLimit") is int exitSleep && ChargeController.IsExitSleepLimit(exitSleep))
                result = result with { ExitSleepLimit = exitSleep };
        }
        catch (JsonException)
        {
        }
        return result;
    }

    public static string Serialize(Settings settings)
    {
        string limit = settings.Limit is int l ? $"\"limit\": {l}, " : "";
        return $"{{ {limit}\"exitSleepLimit\": {settings.ExitSleepLimit} }}" + Environment.NewLine;
    }

    private static int? ReadInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out int result)
            ? result
            : null;
}
