using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Client half of the relieve bind. Sends one message per key edge; the server owns
/// every rule about whether the stream is actually allowed, and how much is left.
///
/// Edge-triggered on purpose -- there is no per-frame traffic while held.
/// </summary>
public static class PissInput
{
    public const string InputMessageType = "piss_input";

    private static bool _isDown;

    /// <summary>
    /// Whether the server currently has pissing switched on, mirrored from the state
    /// broadcast. Without this the bind fires on every server: the message goes
    /// nowhere, but it still costs a send per press.
    /// </summary>
    private static bool _featureEnabled;

    public static void SetFeatureEnabled(bool enabled)
    {
        if (_featureEnabled == enabled) return;

        _featureEnabled = enabled;

        // Switched off mid-stream: drop the hold so neither side is left thinking we
        // are still going.
        if (!enabled) ForceRelease();
    }

    public static void RegisterHandlers()
    {
        // Disconnecting mid-hold would otherwise leave _isDown stuck true, and the next
        // press after reconnecting would look like no edge at all.
        ModEvents.Subscribe<ClientDisconnected>(OnClientDisconnected);
    }

    private static void OnClientDisconnected(ClientDisconnected message)
    {
        _isDown = false;
        _featureEnabled = false;
    }

    /// <summary>
    /// Plugin disable: lets go of a held bind (telling the server, so the stream stops) and
    /// forgets the server state. Run while the message router is still up.
    /// </summary>
    public static void Teardown()
    {
        ForceRelease();
        _isDown = false;
        _featureEnabled = false;
    }

    [Serializable]
    public class PissInputPayload
    {
        public bool down;
    }

    /// <summary>
    /// Releases the bind without waiting for a key-up. Used when the window loses input
    /// focus or the feature is switched off, so a dropped release cannot leave a player
    /// streaming forever.
    /// </summary>
    public static void ForceRelease()
    {
        if (!_isDown) return;

        SetDown(false);
    }

    private static void SetDown(bool down)
    {
        _isDown = down;
        Send(down);
    }

    private static void Send(bool down)
    {
        try
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsConnectedClient) return;

            JsonMessageRouter.SendMessage(
                InputMessageType,
                NetworkManager.ServerClientId,
                new PissInputPayload { down = down });
        }
        catch (Exception e)
        {
            Plugin.LogError($"PissInput send failed: {e.Message}");
        }
    }

    [HarmonyPatch(typeof(PlayerInput), "Update")]
    public static class PissInputUpdatePatch
    {
        [HarmonyPostfix]
        public static void Postfix(PlayerInput __instance)
        {
            try
            {
                if (NetworkManager.Singleton == null) return;
                if (__instance.OwnerClientId != NetworkManager.Singleton.LocalClientId) return;
                if (!MessagingHandler.connectedToToastersRink) return;
                if (!_featureEnabled) return;
                if (Plugin.pissAction == null) return;

                // Typing in chat must not hold the bind down.
                bool chatFocused = ChatCompat.IsChatFocused;

                if (chatFocused || ToastersRinkCompanion.modifiers.ModifierPanelUI.IsVisible)
                {
                    ForceRelease();
                    return;
                }

                bool pressed = Plugin.pissAction.IsPressed();

                if (pressed == _isDown) return;

                SetDown(pressed);
            }
            catch (Exception e)
            {
                Plugin.LogError($"PissInput update failed: {e.Message}");
            }
        }
    }
}
