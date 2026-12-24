using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// No puck silhouette at the hub or the festival, whatever the player's setting says. Vanilla turns the
/// "Puck Silhouette" renderer feature on and off in PostProcessing.SetPuckSilhouette (on start and on
/// every settings change); the prefix forces it off while one of those is up, and <see cref="Refresh"/>
/// runs it again whenever that changes, so leaving puts the player's setting back.
/// </summary>
public static class HubPuckSilhouette
{
    private static readonly MethodInfo SetPuckSilhouetteMethod =
        AccessTools.Method(typeof(PostProcessing), "SetPuckSilhouette");

    /// <summary>A hub hall is on screen, or the server runs the festival.</summary>
    public static bool Suppressed =>
        HubMapDisplay.IsShown || MessagingHandler.module == "festival";

    /// <summary>Puts the silhouette in line with <see cref="Suppressed"/> and the player's setting.</summary>
    public static void Refresh()
    {
        try
        {
            var postProcessing = UnityEngine.Object.FindFirstObjectByType<PostProcessing>();
            if (postProcessing == null) return;
            SetPuckSilhouetteMethod?.Invoke(postProcessing, new object[] { SettingsManager.ShowPuckSilhouette });
        }
        catch (Exception e)
        {
            Plugin.LogError($"HubPuckSilhouette: {e.Message}");
        }
    }

    [HarmonyPatch(typeof(PostProcessing), "SetPuckSilhouette")]
    public static class SetPuckSilhouettePatch
    {
        [HarmonyPrefix]
        public static void Prefix(ref bool enabled)
        {
            if (Suppressed) enabled = false;
        }
    }
}
