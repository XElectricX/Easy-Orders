using System;
using System.IO;
using Torpedia.ModLoader;

namespace EasyOrders;

/// <summary>
/// Loads and saves <c>EasyOrders.ini</c> inside the mod's folder so players can enable or disable
/// each Easy Order feature individually without recompiling.
///
/// All orders default to <c>true</c> (enabled). If <c>EasyOrders.ini</c> does not exist yet,
/// a well-commented default file is automatically created on first load.
/// </summary>
public sealed class EasyOrdersConfig
{
    public const string FileName = "EasyOrders.ini";

    /// <summary>Allow double-click / double-press Harvest to queue all visible harvestables.</summary>
    public bool EnableHarvest { get; set; } = true;

    /// <summary>Allow double-click / double-press Salvage to queue all visible salvageables.</summary>
    public bool EnableSalvage { get; set; } = true;

    /// <summary>Allow double-click / double-press Stow to queue all visible stowable items.</summary>
    public bool EnableStow { get; set; } = true;

    /// <summary>Show a brief in-game toast notification summarizing how many targets were queued.</summary>
    public bool ShowToasts { get; set; } = true;

    /// <summary>
    /// Returns whether the given order kind is currently enabled in <c>EasyOrders.ini</c>.
    /// </summary>
    public bool IsOrderEnabled(EasyOrderKind kind) => kind switch
    {
        EasyOrderKind.Harvest => EnableHarvest,
        EasyOrderKind.Salvage => EnableSalvage,
        EasyOrderKind.Stow => EnableStow,
        _ => false,
    };

    /// <summary>
    /// Reads <c>EasyOrders.ini</c> from <paramref name="filePath"/>, creating a default file if missing.
    /// Any invalid or unrecognized entries log a warning and fall back to safe defaults.
    /// </summary>
    public static EasyOrdersConfig LoadOrCreate(string filePath, ModLogger? log)
    {
        var config = new EasyOrdersConfig();

        try
        {
            if (!File.Exists(filePath))
            {
                WriteDefaultFile(filePath);
                log?.Info($"Created default config file at '{filePath}'.");
                return config;
            }

            string[] lines = File.ReadAllLines(filePath);
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i].Trim();

                // Skip blank lines, comments (# or ;), and section headers ([EasyOrders]).
                if (raw.Length == 0 || raw.StartsWith('#') || raw.StartsWith(';') || raw.StartsWith('['))
                    continue;

                int equalsIdx = raw.IndexOf('=');
                if (equalsIdx <= 0)
                {
                    log?.Warning($"Config line {i + 1} ignored (expected 'Key = true/false'): '{raw}'");
                    continue;
                }

                string key = raw.Substring(0, equalsIdx).Trim();
                string value = raw.Substring(equalsIdx + 1).Trim();

                // Strip optional inline comments after a value (e.g. "EnableStow = false # too noisy").
                int commentIdx = value.IndexOfAny(new[] { '#', ';' });
                if (commentIdx >= 0)
                    value = value.Substring(0, commentIdx).Trim();

                if (!TryParseBool(value, out bool parsed))
                {
                    log?.Warning($"Config line {i + 1} invalid boolean for '{key}': '{value}' (keeping default).");
                    continue;
                }

                switch (key.ToLowerInvariant())
                {
                    case "enableharvest":
                        config.EnableHarvest = parsed;
                        break;
                    case "enablesalvage":
                        config.EnableSalvage = parsed;
                        break;
                    case "enablestow":
                        config.EnableStow = parsed;
                        break;
                    case "showtoasts":
                        config.ShowToasts = parsed;
                        break;
                    default:
                        log?.Warning($"Config line {i + 1} unknown key ignored: '{key}'");
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            log?.Error($"Failed reading '{filePath}'; using default settings", ex);
            return new EasyOrdersConfig();
        }

        return config;
    }

    private static bool TryParseBool(string text, out bool result)
    {
        switch (text.ToLowerInvariant())
        {
            case "true":
            case "1":
            case "yes":
            case "on":
                result = true;
                return true;
            case "false":
            case "0":
            case "no":
            case "off":
                result = false;
                return true;
            default:
                result = false;
                return false;
        }
    }

    private static void WriteDefaultFile(string filePath)
    {
        string? parent = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        const string defaultContent =
            "# Easy Orders Configuration\n" +
            "# Set any option to true or false.\n" +
            "# Changes take effect on restart, or immediately via the 'easyorders_reload' console command.\n" +
            "\n" +
            "[EasyOrders]\n" +
            "EnableHarvest = true\n" +
            "EnableSalvage = true\n" +
            "EnableStow = true\n" +
            "ShowToasts = true\n";

        File.WriteAllText(filePath, defaultContent);
    }
}
