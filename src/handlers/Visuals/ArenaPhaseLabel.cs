using HarmonyLib;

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
}
