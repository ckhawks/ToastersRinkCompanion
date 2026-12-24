using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ToastersRinkCompanion;

public class ModSettings
{
    // Spawn puck and vote yes/no use the game's own Respawn Puck, Vote Yes and Vote No binds.
    public string panelKeybind { get; set; } = "<keyboard>/f3";
    public string drillSaveKeybind { get; set; } = "<keyboard>/j";
    public string drillLoadKeybind { get; set; } = "<keyboard>/k";
    public string openCaseKeybind { get; set; } = "<keyboard>/o";
    // Not Left Alt: that is the game's stop/brake bind.
    public string puckBlockKeybind { get; set; } = "<keyboard>/b";
    // Hold to relieve yourself, when the server has pissing switched on.
    // Not P: that is the game's own Position Select.
    public string pissKeybind { get; set; } = "<keyboard>/n";
    // Experimental: swap stick hands. Costs stamina and has a cooldown, set by the server.
    public string handednessSwapKeybind { get; set; } = "<keyboard>/h";
    // Gun mode trigger. Left click is also the game's Track bind; GunMode holds Track off
    // while this is pressed.
    public string fireKeybind { get; set; } = "<mouse>/leftButton";
    // Gun mode reload. R is also the game's Respawn Puck, which spawns a puck here; while
    // you hold a gun, a press of this bind reloads and does not also spawn a puck.
    public string reloadKeybind { get; set; } = "<keyboard>/r";
    // Opens the gun mode weapon menu. B is the puck block bind, so G.
    public string gunMenuKeybind { get; set; } = "<keyboard>/g";
    // Hold to open the equipment wheel. Shares G with the weapon menu: no mode runs both yet.
    public string equipWheelKeybind { get; set; } = "<keyboard>/g";

    // Drives both the outline on blocking players and your own shield, so the two
    // always read as the same ability. Yellow by default.
    public string puckBlockColor { get; set; } = "FFDB33";
    // Series shorthand of the last case the player opened; the open-case keybind
    // re-opens this one. Persisted so "previous case" survives a relog.
    public string lastOpenedCaseShorthand { get; set; } = null;
    public bool showModifiersHUD { get; set; } = true;
    public bool showMinimapObjects { get; set; } = true;
    public bool showJuggleNotifications { get; set; } = true;
    public int hudPositionX { get; set; } = 0;   // 0-100%, 0=left edge, 100=right edge
    public int hudPositionY { get; set; } = 95;   // 0-100%, 0=top edge, 100=bottom edge
    public int votePositionX { get; set; } = 50;   // 0-100%, 0=left edge, 100=right edge
    public int votePositionY { get; set; } = 85;   // 0-100%, 0=top edge, 100=bottom edge
    public List<string> favoriteModifiers { get; set; } = new();
    // When true, JsonMessageRouter logs every envelope sent and received plus
    // every handler registration. Useful for debugging protocol issues, but
    // very noisy because most messages fire multiple times per second.
    public bool verboseMessageLogging { get; set; } = false;
    // Adds the F3 Lighting tab (live knobs for a hub map's own lighting). Set by hand; no UI.
    public bool lightingDebug { get; set; } = false;

    static string ConfigurationFileName = $"{Plugin.MOD_NAME}.json";

    public static ModSettings Load()
    {
        Plugin.Log($"Loading {ConfigurationFileName}...");
        var path = GetConfigPath();
        var dir = Path.GetDirectoryName(path);

        // 1) make sure "config/" exists
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
            Plugin.Log($"Created missing /config directory");
        }
        
        if (File.Exists(path))
        {
            try
            {
                var json = File.ReadAllText(path);
                var settings = JsonSerializer.Deserialize<ModSettings>(json,
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                settings ??= new ModSettings();
                settings.MigrateKeybinds();
                return settings;
            }
            catch (JsonException je)
            {
                Plugin.Log($"Corrupt config JSON, using defaults: {je.Message}");
                return new ModSettings();
            }
        }
        
        var defaults = new ModSettings();
        File.WriteAllText(path,
            JsonSerializer.Serialize(defaults, new JsonSerializerOptions
            {
                WriteIndented = true
            }));
                
        Plugin.Log($"Config file `{path}` did not exist, created with defaults.");
        return defaults;
    }

    public void Save()
    {
        Plugin.Log($"Saving {ConfigurationFileName}...");
        var path = GetConfigPath();
        var dir  = Path.GetDirectoryName(path);

        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(path,
            JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                WriteIndented = true
            }));
    }

    public void MigrateKeybinds()
    {
        panelKeybind = MigrateKeyValue(panelKeybind);
        drillSaveKeybind = MigrateKeyValue(drillSaveKeybind);
        drillLoadKeybind = MigrateKeyValue(drillLoadKeybind);
        openCaseKeybind = MigrateKeyValue(openCaseKeybind);
        puckBlockKeybind = MigrateKeyValue(puckBlockKeybind);
        pissKeybind = MigrateKeyValue(pissKeybind);
        handednessSwapKeybind = MigrateKeyValue(handednessSwapKeybind);
        fireKeybind = MigrateKeyValue(fireKeybind);
        reloadKeybind = MigrateKeyValue(reloadKeybind);
        gunMenuKeybind = MigrateKeyValue(gunMenuKeybind);
        equipWheelKeybind = MigrateKeyValue(equipWheelKeybind);
    }

    private static string MigrateKeyValue(string value)
    {
        if (string.IsNullOrEmpty(value)) return "<keyboard>/f1";
        if (value.StartsWith("<")) return value;
        return $"<keyboard>/{value}";
    }

    public static string GetConfigPath()
    {
        string rootPath = Path.GetFullPath(".");
        string configPath = Path.Combine(rootPath, "config", ConfigurationFileName);
        return configPath;
    }
}