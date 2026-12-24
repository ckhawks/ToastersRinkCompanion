using System;
using HarmonyLib;
using Unity.Netcode;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Client half of the experimental handedness swap bind. A press flips the game's own
/// handedness setting, exactly as the settings menu does, so the bind and the menu reach
/// the server through the same request and share its stamina cost and cooldown.
///
/// The server owns every rule. When it refuses, it sends <c>handedness_sync</c> with the
/// hand we actually have and we put the setting back, so the menu does not lie.
/// </summary>
public static class HandednessSwapInput
{
    public const string SyncMessageType = "handedness_sync";

    /// <summary>
    /// The swap is on unless the server has "disablehandednessswap" active, mirrored from
    /// the modifier state broadcast.
    /// </summary>
    private static bool _disabledByServer;

    public static void SetDisabledByServer(bool disabled)
    {
        _disabledByServer = disabled;
    }

    /// <summary>
    /// Plugin disable: forgets the server state. The handedness the bind picked is the game's
    /// own setting, changed the same way the settings menu does, so it is left as it is.
    /// </summary>
    public static void Teardown()
    {
        _disabledByServer = false;
    }

    [Serializable]
    public class HandednessSyncPayload
    {
        public bool rightHanded;
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<HandednessSyncPayload>(SyncMessageType,
            (_, payload) => ApplySync(payload));
    }

    /// <summary>
    /// Puts the local setting back to the server's value. Changing the setting fires the
    /// game's own request again, which the server sees as a no-op.
    /// </summary>
    private static void ApplySync(HandednessSyncPayload payload)
    {
        try
        {
            var actual = payload.rightHanded ? PlayerHandedness.Right : PlayerHandedness.Left;
            if (SettingsManager.Handedness == actual) return;

            EventManager.Trigger(new SettingsHandednessChangeRequested(actual));
        }
        catch (Exception e)
        {
            Plugin.LogError($"HandednessSwapInput sync failed: {e.Message}");
        }
    }

    private static void RequestSwap(Player player)
    {
        // Flip from the hand the server says we have, not from the setting, in case the
        // two have drifted apart.
        var target = player.Handedness == PlayerHandedness.Left
            ? PlayerHandedness.Right
            : PlayerHandedness.Left;

        if (SettingsManager.Handedness != target)
        {
            EventManager.Trigger(new SettingsHandednessChangeRequested(target));
            return;
        }

        // The setting already says the target hand, so changing it would fire nothing.
        // Ask the server directly instead.
        player.Client_RequestHandednessRpc(target);
    }

    [HarmonyPatch(typeof(PlayerInput), "Update")]
    public static class HandednessSwapInputUpdatePatch
    {
        [HarmonyPostfix]
        public static void Postfix(PlayerInput __instance)
        {
            try
            {
                if (NetworkManager.Singleton == null) return;
                if (__instance.OwnerClientId != NetworkManager.Singleton.LocalClientId) return;
                if (!MessagingHandler.connectedToToastersRink) return;
                if (_disabledByServer) return;
                if (Plugin.handednessSwapAction == null) return;
                if (ChatCompat.IsChatFocused) return;
                if (ToastersRinkCompanion.modifiers.ModifierPanelUI.IsVisible) return;

                if (!Plugin.handednessSwapAction.WasPressedThisFrame()) return;

                var player = __instance.Player;
                if (player == null) return;

                RequestSwap(player);
            }
            catch (Exception e)
            {
                Plugin.LogError($"HandednessSwapInput update failed: {e.Message}");
            }
        }
    }
}
