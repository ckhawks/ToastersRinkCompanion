using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Vanilla HUD pieces a festival server has no use for: the minimap, the music player popup (the song
/// card that slides in on every track change; the festival brings its own music), and the team colour bar and
/// team box (BLUE / RED and the position) along the bottom, since the server puts everyone on a team
/// only so they can play.
/// </summary>
public static class FestivalHud
{
    private static readonly MethodInfo ApplyVisibilityMethod =
        typeof(UIView).GetMethod("ApplyVisibility", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly MethodInfo MarkDirtyMethod = AccessTools.Method(typeof(UIView), "MarkDirty");
    private static readonly FieldInfo TeamColorBarField = AccessTools.Field(typeof(UIHUD), "teamColorBar");
    private static readonly FieldInfo TeamIndicatorField = AccessTools.Field(typeof(UIHUD), "teamIndicator");

    public static bool Hidden => MessagingHandler.module == "festival";

    /// <summary>Hubs pick the player's team themselves too, so the team bar and box go there as well.</summary>
    public static bool TeamHidden => Hidden || HubMapDisplay.IsShown;

    /// <summary>Repaints the HUD so the team bar and box follow TeamHidden now.</summary>
    public static void RefreshTeam()
    {
        try
        {
            var hud = compat.UiViews.Get<UIHUD>();
            if (hud != null) MarkDirtyMethod?.Invoke(hud, null);
        }
        catch (Exception e)
        {
            Plugin.LogError($"FestivalHud team refresh: {e.Message}");
        }
    }

    /// <summary>Puts the pieces in line with the server's module now, after it changed.</summary>
    public static void Refresh()
    {
        try
        {
            var player = compat.UiViews.Get<UIMusicPlayer>();
            if (player != null) ApplyVisibilityMethod?.Invoke(player, null);
            var minimap = compat.UiViews.Get<UIMinimap>();
            if (minimap != null) ApplyVisibilityMethod?.Invoke(minimap, null);
            var hud = compat.UiViews.Get<UIHUD>();
            if (hud != null) MarkDirtyMethod?.Invoke(hud, null);
        }
        catch (Exception e)
        {
            Plugin.LogError($"FestivalHud: {e.Message}");
        }
    }

    /// <summary>Plugin disable: the team bar and box come back. Call after Harmony is unpatched.</summary>
    public static void Teardown()
    {
        try
        {
            var hud = compat.UiViews.Get<UIHUD>();
            if (hud != null) SetTeamShown(hud, true);
        }
        catch (Exception e)
        {
            Plugin.LogError($"FestivalHud teardown: {e.Message}");
        }
    }

    private static void SetTeamShown(UIHUD hud, bool shown)
    {
        foreach (var field in new[] { TeamColorBarField, TeamIndicatorField })
        {
            if (field?.GetValue(hud) is not VisualElement element) continue;
            // Null drops our inline value, so vanilla's USS decides again.
            element.style.display = shown ? new StyleEnum<DisplayStyle>(StyleKeyword.Null) : DisplayStyle.None;
        }
    }

    [HarmonyPatch(typeof(UIMusicPlayer), "ShouldBeVisible", MethodType.Getter)]
    public static class HideMusicPlayerPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (Hidden) __result = false;
        }
    }

    [HarmonyPatch(typeof(UIMinimap), "ShouldBeVisible", MethodType.Getter)]
    public static class HideMinimapPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (Hidden) __result = false;
        }
    }

    /// <summary>Render redoes the team bar and box on every team, position and setting change.</summary>
    [HarmonyPatch(typeof(UIHUD), "Render")]
    public static class HideTeamPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIHUD __instance)
        {
            try
            {
                SetTeamShown(__instance, !TeamHidden);
            }
            catch (Exception e)
            {
                Plugin.LogError($"FestivalHud team: {e.Message}");
            }
        }
    }
}
