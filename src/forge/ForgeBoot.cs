using HarmonyLib;
using PuckForge;
using Unity.Netcode;
using UnityEngine;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Starts and stops the client half of Forge.
///
/// The mirror of TRS's ForgeBoot, and between them they are what the prototype's
/// Plugin.OnEnable used to be. Everything here is client-only: the server half never runs a
/// line of it.
///
/// The one rule that governs all of this: NEVER SPEAK FIRST. A player runs Companion on every
/// server they join, and an earlier version sent named messages to all of them, spamming
/// warnings into other operators' logs on every middle-click. Registering a receive handler
/// is free; sending is not. ForgeSession keeps the client inert until the server greets it,
/// so starting these systems here costs nothing on a server that has no Forge.
/// </summary>
public static class ForgeBoot
{
    /// <summary>
    /// Forge is not ready for players yet. While false, none of it boots: no prefabs, fly camera
    /// or editor, its Harmony patches are skipped (Plugin), and the F3 inventory hides Drop.
    /// TRS has a matching flag. Flip both together.
    /// </summary>
    public static readonly bool Released = false;

    private static GameObject _fly;
    private static GameObject _edit;

    public static void Enable()
    {
        if (!Released)
        {
            Plugin.Log("Forge: not released, skipping.");
            return;
        }

        // Shared source logs through this rather than naming either mod's Plugin.
        ForgeLog.Info = Plugin.Log;
        ForgeLog.Warn = Plugin.LogWarning;
        ForgeLog.Error = Plugin.LogError;

        // Client-side seams the shared half calls into.
        ForgeHooks.LocalFlyPose = ForgeFly.TryGetPose;
        ForgeHooks.PieceAppeared = PieceHighlight.Register;
        ForgeHooks.PieceRemoved = PieceHighlight.Unregister;
        ForgeHooks.LabelPiece = ForgeNameplate.Apply;

        // Both sides must know how to instantiate a piece from its hash, and this has to
        // happen before NetworkManager starts.
        PieceManager.RegisterPrefab();

        // Materials for the picker. After prefab registration, so the bundles already opened
        // for pieces are counted rather than reopened.
        BundlePiece.HarvestMaterials();

        PieceGrabClient.Initialize();
        PieceSync.ClientInitialize();
        PieceHighlight.Initialize();
        PieceInteractClient.Initialize();
        GhostAvatar.ClientInitialize();
        ForgeBeam.ClientInitialize();

        // Free-fly camera. Entering asks the server for a ghost so other players can see
        // where you went.
        _fly = new GameObject("ForgeFly");
        _fly.AddComponent<ForgeFly>();
        Object.DontDestroyOnLoad(_fly);

        // The editing half: pick, drag, resize, delete, spawn. Inert unless the fly camera
        // is active and the server said this player may edit.
        _edit = new GameObject("ForgeEdit");
        _edit.AddComponent<ForgeEdit>();
        Object.DontDestroyOnLoad(_edit);
    }

    public static void Disable()
    {
        if (!Released) return;

        if (_edit != null) Object.Destroy(_edit);
        if (_fly != null) Object.Destroy(_fly);
        _edit = null;
        _fly = null;

        PieceGrabClient.Shutdown();
        PieceHighlight.Shutdown();
        PieceInteractClient.Shutdown();
        ForgeBeam.ClientShutdown();
        GhostAvatar.ClientShutdown();
        PieceSync.ClientShutdown();
        PieceLayers.Shutdown();
        PieceManager.Cleanup();

        ForgeHooks.LocalFlyPose = null;
        ForgeHooks.PieceAppeared = null;
        ForgeHooks.PieceRemoved = null;
        ForgeHooks.LabelPiece = null;
    }

    /// <summary>
    /// Finish prefab registration just before the client connects, and re-apply the message
    /// cap just after — NetworkManager.Initialize resets NonFragmentedMessageMaxSize to NGO's
    /// default and would clobber an earlier write.
    ///
    /// Both ends have to agree on that cap or clients desync, which is why the target value
    /// is a contract constant rather than a per-mod setting.
    /// </summary>
    [HarmonyPatch(typeof(NetworkManager), "StartClient")]
    class NetworkManagerStartClientPatch
    {
        [HarmonyPrefix]
        static void Prefix() => PieceManager.TryCompleteDeferredRegistration();

        [HarmonyPostfix]
        static void Postfix() => TransportTuning.ApplyMessageCap();
    }
}
