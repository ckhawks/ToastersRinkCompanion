using HarmonyLib;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// On training-flavor Toaster's Rink servers, replace the vanilla HUD phase
/// label "WARMUP" with "TRAINING". UIGameState funnels every phase repaint
/// through its private SetPhase(GameState), which writes
/// GameplayUtils.GetHumanizedGamePhase into phaseLabel, so a postfix there
/// catches all cases without us having to listen to GameState events ourselves.
public static class TrainingHudLabel
{
    /// Plugin disable: repaints the HUD so a "TRAINING" label goes back to the vanilla
    /// phase text. Run after Harmony has unpatched SetPhase.
    public static void Teardown()
    {
        try
        {
            var view = UiViews.Get<UIGameState>();
            if (view == null) return;

            var markDirty = AccessTools.Method(typeof(UIView), "MarkDirty", System.Type.EmptyTypes);
            if (markDirty != null)
            {
                markDirty.Invoke(view, null);
                return;
            }

            var label = AccessTools.Field(typeof(UIGameState), "phaseLabel")?.GetValue(view) as Label;
            if (label != null && label.text == "TRAINING") label.text = "WARMUP";
        }
        catch (System.Exception e)
        {
            Plugin.LogError($"TrainingHudLabel teardown failed: {e.Message}");
        }
    }

    [HarmonyPatch(typeof(UIGameState), "SetPhase")]
    public static class SetPhaseLabelPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Label ___phaseLabel)
        {
            if (___phaseLabel == null) return;
            if (!MessagingHandler.connectedToToastersRink) return;
            if (!string.Equals(MessagingHandler.serverFlavor, "training", System.StringComparison.OrdinalIgnoreCase)) return;
            if (___phaseLabel.text == "WARMUP") ___phaseLabel.text = "TRAINING";
        }
    }
}
