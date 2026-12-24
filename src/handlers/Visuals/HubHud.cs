using System;
using HarmonyLib;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The hub never plays a match (the server keeps it in warmup), so the top of the screen says the room
/// you're in (HubMinimap), or HUB, instead of WARMUP and the score and clock are hidden while a hub hall is shown, and the team and
/// position screens never show. The team bar and box along the bottom go too (FestivalHud.TeamHidden).
/// </summary>
public static class HubHud
{
    public const string PhaseText = "HUB";

    public static void Apply(bool hub)
    {
        try
        {
            var view = UiViews.Get<UIGameState>();
            if (view == null) return;
            foreach (string field in new[] { "blueScoreLabel", "redScoreLabel", "timeLabel" })
            {
                if (AccessTools.Field(typeof(UIGameState), field)?.GetValue(view) is Label label)
                    label.style.display = hub ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }
        catch (Exception e)
        {
            Plugin.LogError($"HubHud: {e.Message}");
        }
        RefreshPhase();
        FestivalHud.RefreshTeam();
    }

    /// <summary>Re-renders the phase label so the postfix below applies (or stops applying) now.</summary>
    public static void RefreshPhase()
    {
        try
        {
            var view = UiViews.Get<UIGameState>();
            if (view == null) return;
            AccessTools.Method(typeof(UIGameState), "SetPhase")?.Invoke(view, new object[] { GlobalStateManager.GameState });
        }
        catch (Exception e)
        {
            Plugin.LogError($"HubHud phase: {e.Message}");
        }
    }

    /// <summary>
    /// The hub server picks the team and spawns the player itself (HubMap in Suite), so the team and
    /// position screens never need to show; without this they flash up for the moment in between.
    /// </summary>
    [HarmonyPatch]
    public static class NoSelectScreensPatch
    {
        public static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.PropertyGetter(typeof(UITeamSelect), "ShouldBeVisible");
            yield return AccessTools.PropertyGetter(typeof(UIPositionSelect), "ShouldBeVisible");
        }

        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (HubMapDisplay.IsShown) __result = false;
        }
    }

    [HarmonyPatch(typeof(GameplayUtils), nameof(GameplayUtils.GetHumanizedGamePhase))]
    public static class PhaseLabelPatch
    {
        [HarmonyPostfix]
        public static void Postfix(GamePhase phase, ref string __result)
        {
            if (!HubMapDisplay.IsShown || phase != GamePhase.Warmup) return;
            __result = HubMinimap.CurrentRoom.Length > 0 ? HubMinimap.CurrentRoom : PhaseText;
        }
    }
}
