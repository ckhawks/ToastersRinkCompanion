using System.Reflection;
using HarmonyLib;
using ToastersRinkCompanion.collectibles;
using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ToastersRinkCompanion.handlers;

public static class SpawnPuckKeybind
{
    private static float pressCooldown = 0.25f;

    /// <summary>
    /// Prevents the game from opening/closing the pause menu when our panel
    /// is visible or was closed on this same frame (same Escape press).
    /// b1494 moved the pause handler from UIManager to UINavigator.
    /// </summary>
    [HarmonyPatch(typeof(UINavigator), "OnPauseActionPerformed")]
    public static class BlockPauseWhilePanelOpen
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            return !ModifierPanelUI.ShouldBlockPauseAction()
                   && !MatchEndPanel.ShouldBlockPauseAction()
                   && !guns.GunMenu.ShouldBlockPauseAction()
                   && !HubCasino.ShouldBlockPauseAction()
                   && !TravelPrompt.ShouldBlockPauseAction();
        }
    }

    [HarmonyPatch(typeof(PlayerInput), "Update")]
    public static class PlayerInputUpdatePatch
    {
        private static float lastPressTimeSpawnPuck = 0f;
        private static float lastPressTimeVote = 0f;
        private static float lastPressTimeDrill = 0f;
        private static float lastPressTimeOpenCase = 0f;

        [HarmonyPostfix]
        public static void Postfix(PlayerInput __instance)
        {
            // Only process for local player — with multiple players, Update runs for each PlayerInput
            if (__instance.OwnerClientId != Unity.Netcode.NetworkManager.Singleton.LocalClientId) return;
            if (!MessagingHandler.connectedToToastersRink) return;

            bool keysTaken = ChatCompat.KeysTaken;

            // Escape closes the match-end panel even when chat is focused or the panel is open.
            // Handle it first so it always takes priority.
            if (MatchEndPanel.IsVisible && Keyboard.current != null &&
                Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                MatchEndPanel.Hide();
                return;
            }

            // When the panel is open or something else has the keys, only process panel toggle/ESC
            if (keysTaken || ModifierPanelUI.IsVisible || MatchEndPanel.IsVisible)
            {
                if (Keyboard.current != null)
                {
                    // Keybind listening mode — capture the next key press
                    if (SettingsTab.IsListening)
                    {
                        if (Keyboard.current.escapeKey.wasPressedThisFrame)
                        {
                            SettingsTab.CancelListening();
                        }
                        else if (Keyboard.current.anyKey.wasPressedThisFrame)
                        {
                            foreach (var key in Keyboard.current.allKeys)
                            {
                                if (key.wasPressedThisFrame)
                                {
                                    SettingsTab.ApplyListening($"<keyboard>/{key.name}");
                                    break;
                                }
                            }
                        }
                        return;
                    }

                    // Confirmation dialog intercepts Esc/Enter before the panel does.
                    if (ConfirmationDialog.IsOpen)
                    {
                        if (Keyboard.current.escapeKey.wasPressedThisFrame)
                        {
                            ConfirmationDialog.Hide();
                            return;
                        }
                        if (Keyboard.current.enterKey.wasPressedThisFrame ||
                            Keyboard.current.numpadEnterKey.wasPressedThisFrame)
                        {
                            ConfirmationDialog.Confirm();
                            return;
                        }
                    }

                    if (Plugin.panelAction.WasPressedThisFrame())
                        ModifierPanelUI.Toggle();
                    if (Keyboard.current.escapeKey.wasPressedThisFrame && ModifierPanelUI.IsVisible)
                        ModifierPanelUI.Hide();
                }
                return;
            }

            // The game's own Respawn Puck bind. Vanilla only acts on it in Practice mode, so on
            // Toaster's Rink it is ours. While you hold a gun, a press of the reload bind belongs
            // to the gun, even when both share a key (R by default).
            bool reloadClaimsPress = guns.GunMode.LocalArmed
                                     && Plugin.reloadAction != null
                                     && Plugin.reloadAction.WasPressedThisFrame();
            if (InputManager.RespawnPuckAction.WasPerformedThisFrame() && !reloadClaimsPress && MessagingHandler.HasHockeyKits)
            {
                if (Time.time - lastPressTimeSpawnPuck > pressCooldown){
                    lastPressTimeSpawnPuck = Time.time;
                    ChatCompat.Send("/s");
                }
            }

            if (Plugin.drillSaveAction != null && Plugin.drillSaveAction.WasPressedThisFrame())
            {
                if (Time.time - lastPressTimeDrill > pressCooldown)
                {
                    lastPressTimeDrill = Time.time;
                    ChatCompat.Send("/drill save");
                }
            }

            if (Plugin.drillLoadAction != null && Plugin.drillLoadAction.WasPressedThisFrame())
            {
                if (Time.time - lastPressTimeDrill > pressCooldown)
                {
                    lastPressTimeDrill = Time.time;
                    ChatCompat.Send("/drill load");
                }
            }

            // Open the player's previous case (CaseOpening enforces its own cooldown).
            // Debounce the key to 1s so mashing O doesn't spam the cooldown message.
            if (Plugin.openCaseAction != null && Plugin.openCaseAction.WasPressedThisFrame())
            {
                if (Time.time - lastPressTimeOpenCase > 1f)
                {
                    lastPressTimeOpenCase = Time.time;
                    CaseOpening.OpenPreviousFromHotkey();
                }
            }

            // Configurable keybinds
            {
                // The game's own Vote Yes / Vote No binds. Vanilla only casts when one of its
                // own votes is pending, so a modifier vote does not cast a vanilla one too.
                bool voteYes = InputManager.VoteYesAction.WasPerformedThisFrame();
                bool voteNo = InputManager.VoteNoAction.WasPerformedThisFrame();
                if (voteYes || voteNo)
                {
                    if (ModifierRegistry.CurrentVote != null && Time.time - lastPressTimeVote > pressCooldown)
                    {
                        lastPressTimeVote = Time.time;
                        ModifierMessaging.SendCastVote(voteYes);
                    }
                    else if (PollMessaging.IsLive && Time.time - lastPressTimeVote > pressCooldown)
                    {
                        // In a poll the same keys pick options 1 and 2.
                        lastPressTimeVote = Time.time;
                        PollMessaging.SendPick(voteYes ? 0 : 1);
                    }
                }

                // Panel toggle
                if (Plugin.panelAction.WasPressedThisFrame())
                {
                    ModifierPanelUI.Toggle();
                }

                // ESC — close modifier panel if open
                if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && ModifierPanelUI.IsVisible)
                {
                    ModifierPanelUI.Hide();
                }
            }
        }
    }
}