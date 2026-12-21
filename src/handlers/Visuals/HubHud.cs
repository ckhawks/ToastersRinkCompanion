using System;
using HarmonyLib;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The hub never plays a match (the server keeps it in warmup), so the top of the screen says HUB
/// instead of WARMUP and the score and clock are hidden while a hub hall is shown.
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
            // Re-render the phase label so the postfix below applies (or stops applying) now.
            AccessTools.Method(typeof(UIGameState), "SetPhase")?.Invoke(view, new object[] { GlobalStateManager.GameState });
        }
        catch (Exception e)
        {
            Plugin.LogError($"HubHud: {e.Message}");
        }
    }

    [HarmonyPatch(typeof(GameplayUtils), nameof(GameplayUtils.GetHumanizedGamePhase))]
    public static class PhaseLabelPatch
    {
        [HarmonyPostfix]
        public static void Postfix(GamePhase phase, ref string __result)
        {
            if (HubMapDisplay.IsShown && phase == GamePhase.Warmup) __result = PhaseText;
        }
    }
}
