using System.Collections.Generic;

namespace ToastersRinkCompanion.modifiers;

/// <summary>
/// Client-side cache of modifier data received from the server.
/// </summary>
public static class ModifierRegistry
{
    public static bool IsAdmin { get; set; }
    public static string ServerFlavor { get; set; } = "";

    // Full modifier list from server (keyed by modifier key)
    public static Dictionary<string, ModifierRegistryEntry> Modifiers { get; set; } = new();

    // Categories from server (ordered)
    public static CategoryEntry[] Categories { get; set; } = System.Array.Empty<CategoryEntry>();

    // Currently active modifiers
    public static List<ActiveModifierEntry> ActiveModifiers { get; set; } = new();

    // Current vote state
    public static VoteState CurrentVote { get; set; }

    public static void SetRegistry(ModifierRegistryPayload payload)
    {
        IsAdmin = payload.isAdmin;
        ServerFlavor = payload.flavor;
        Categories = payload.categories ?? System.Array.Empty<CategoryEntry>();
        Modifiers.Clear();
        foreach (var mod in payload.modifiers)
        {
            Modifiers[mod.key] = mod;
        }
    }

    public static void SetState(ModifierStatePayload payload)
    {
        ActiveModifiers.Clear();
        if (payload.activeModifiers != null)
        {
            ActiveModifiers.AddRange(payload.activeModifiers);
        }

        // Sync modifier states to client-side patches
        handlers.StickModifiers.SetFreeBlade(ActiveModifiers.Exists(m => m.key == "freeblade"));
        handlers.StickModifiers.SetHighSticking(ActiveModifiers.Exists(m => m.key == "highsticking"));
        handlers.PuckBlockInput.SetModifierEnabled(ActiveModifiers.Exists(m => m.key == "puckbodyblock"));
        handlers.HandednessSwapInput.SetDisabledByServer(ActiveModifiers.Exists(m => m.key == "disablehandednessswap"));
        handlers.GoalieShapes.OnModifiersChanged(ActiveModifiers);
        handlers.MinimapFog.SetEnabled(ActiveModifiers.Exists(m => m.key == "fogofwar"));
        handlers.DoubleFade.SetEnabled(ActiveModifiers.Exists(m => m.key is "bodydouble" or "mirrordouble" or "farmirror"));
        handlers.Skateboards.SetEnabled(ActiveModifiers.Exists(m => m.key == "skateboards"));
    }

    public static void Clear()
    {
        IsAdmin = false;
        ServerFlavor = "";
        Modifiers.Clear();
        ActiveModifiers.Clear();
        CurrentVote = null;

        // Reset client-side patches so they don't persist across servers
        handlers.StickModifiers.SetFreeBlade(false);
        handlers.StickModifiers.SetHighSticking(false);
        handlers.PuckBlockInput.SetModifierEnabled(false);
        handlers.HandednessSwapInput.SetDisabledByServer(false);
        handlers.GoalieShapes.OnModifiersChanged(ActiveModifiers);
        handlers.MinimapFog.SetEnabled(false);
        handlers.DoubleFade.SetEnabled(false);
        handlers.Skateboards.SetEnabled(false);
    }
}

public class VoteState
{
    public string ModifierKey;
    public string ModifierName;
    public string Description;
    public string InitiatorName;
    public Dictionary<string, string> Parameters;
    public int YesCount;
    public int NoCount;
    public int RequiredVotes;
    public int TotalPlayers;
    public float InitialSoftSeconds;
    public float SoftSecondsRemaining;
    public float HardSecondsRemaining;
    public bool IsDisabling;
    public string Result; // null while active, set on vote_ended
}
