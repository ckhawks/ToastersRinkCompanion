using System;
using HarmonyLib;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The arena has no periods: during a match the top of the screen says MATCH instead of PERIOD 1,
/// and RESULTS instead of GAME OVER after it.
/// </summary>
[HarmonyPatch(typeof(GameplayUtils), nameof(GameplayUtils.GetHumanizedGamePhase))]
public static class ArenaPhaseLabel
{
    [HarmonyPostfix]
    public static void Postfix(GamePhase phase, ref string __result)
    {
        if (MessagingHandler.module != "arena") return;

        if (phase == GamePhase.Play) __result = "MATCH";
        else if (phase == GamePhase.GameOver) __result = "RESULTS";
    }

    /// <summary>
    /// Plugin disable: the label keeps our text until the next phase change, so have the
    /// view re-render it. Call after Harmony is unpatched, or the postfix renames it again.
    /// </summary>
    public static void Teardown()
    {
        try
        {
            var view = UiViews.Get<UIGameState>();
            if (view == null) return;

            var label = AccessTools.Field(typeof(UIGameState), "phaseLabel")?.GetValue(view) as Label;
            if (label == null) return;
            if (label.text != "MATCH" && label.text != "RESULTS") return;

            AccessTools.Method(typeof(UIGameState), "SetPhase")
                ?.Invoke(view, new object[] { GlobalStateManager.GameState });
        }
        catch (Exception e)
        {
            Plugin.LogError($"ArenaPhaseLabel teardown: {e.Message}");
        }
    }
}
