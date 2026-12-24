using System;
using System.Collections.Generic;
using HarmonyLib;
using ToastersRinkCompanion.collectibles;
using ToastersRinkCompanion.extras;
using ToastersRinkCompanion.handlers;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ToastersRinkCompanion;

public static class ClientChat
{
    public static SpectatorCamera SpectatorCamera;
    public static PlayerCamera PlayerCamera;

    /// <summary>Drop the cached camera references. Called on plugin disable.</summary>
    public static void Teardown()
    {
        SpectatorCamera = null;
        PlayerCamera = null;
    }
    
    // Private since b1494; still the single funnel for typed chat (ChatMessageSendRequested).
    [HarmonyPatch(typeof(ChatManager), "Client_SendChatMessage")]
    public class UIChatPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(ChatManager __instance, string content, bool isQuickChat, bool isTeamChat)
        {
            // Plugin.Log($"UIChatPatch");
            string[] args = content.Split(' ');
            // Plugin.Log($"setkeybindpre");
            if (content.ToLower().StartsWith("/setkeybind"))
            {
                Plugin.AddLocalChatMessage("Spawn puck now uses the game's Respawn Puck bind. Change it in Settings > Controls.");
                return false;
            }

            // Plugin.Log($"Message: {message}");
            if (content.ToLower().StartsWith("/watchpucksof"))
            {
                Plugin.Log($"args length {args.Length}");

                // if they already had a target, turn it off no matter what they entered.
                if (WatchPucksOf.target != null)
                {
                    Plugin.AddLocalChatMessage($"<size=18><color=green><b>WATCH PUCKS OF</b></color>  Disabled.");
                    WatchPucksOf.target = null;
                    return false;
                }

                // if they entered short thing, and there is no target already, provide help info
                if (args.Length <= 1 && WatchPucksOf.target == null)
                {
                    Plugin.AddLocalChatMessage($"<s>-></s> <size=16><color=red>Please write who you want to watch the pucks of. Usage: /watchpucksof <name/number></color></size>");
                    return false;
                }
                
                // try to search by the player number
                int playerNumber = -1;
                Player targetPlayer = null;
                if (int.TryParse(args[1], out playerNumber))
                {
                    targetPlayer = PlayerLookup.GetPlayerByNumber(playerNumber);
                    
                    // if we found one player, let's make sure there isn't another one
                    if (targetPlayer != null)
                    {
                        IReadOnlyList<Player> players = PlayerRegistry.GetPlayers();
                        bool foundPlayer = false;
                        foreach (Player player in players)
                        {
                            if (player.Number == playerNumber)
                            {
                                if (foundPlayer)
                                {
                                    Plugin.AddLocalChatMessage(
                                        $"<s>-></s> <size=16><color=red>There were multiple users found with the <b>number {playerNumber}</b>.</color></size>");
                                    return false;
                                }
                                foundPlayer = true;
                            }
                        }
                    }
                }

                // try to search by the name
                string nameArg = "";
                if (targetPlayer == null)
                {
                    nameArg = string.Join(" ", args[new Range(1, args.Length)]);
                    targetPlayer = PlayerRegistry.GetPlayerByUsername(nameArg);
                }
                
                // if no player found
                if (targetPlayer == null)
                {
                    Plugin.AddLocalChatMessage(
                        $"<s>-></s> <size=16><color=red>Could not find a user to watch pucks of for <b>{nameArg}</b>.</color></size>");
                    return false;
                }

                WatchPucksOf.target = targetPlayer;
                Plugin.AddLocalChatMessage($"<size=18><color=green><b>WATCH PUCKS OF</b></color>  Watching pucks for <b>{targetPlayer.Username.ToString()}</b>...");
                return false;
            }

            else if (content.ToLower().StartsWith("/logcamera"))
            {
                if (PlayerCamera != null)
                {
                    
                    Camera playerCamComponent = PlayerCamera.GetComponent<Camera>();
                    Plugin.Log($"Playercamera {playerCamComponent.cullingMatrix}");
                }
                else
                {
                    Plugin.Log($"playerCamera is null");
                }

                if (SpectatorCamera != null)
                {
                    Camera specCamComponent = SpectatorCamera.GetComponent<Camera>();
                    Plugin.Log($"Speccam {specCamComponent.cullingMatrix}");
                }
                else
                {
                    Plugin.Log("SpectatorCamera is null");
                }
                
            }

            return true;
        }
    }

    // Filters/transforms chat messages as they're added: suppresses juggle
    // notifications when disabled, and replaces server-sent placeholders with
    // the client's keybind display names.
    [HarmonyPatch(typeof(ChatManager), nameof(ChatManager.AddChatMessage))]
    public class AddChatMessagePatch
    {
        [HarmonyPrefix]
        public static bool Prefix(ChatMessage chatMessage)
        {
            // Suppress juggle messages when the setting is off
            if (!Plugin.modSettings.showJuggleNotifications
                && chatMessage.Content.Length > 0
                && chatMessage.Content.ToString().Contains("<b>JUGGLE</b>"))
                return false;

            if (chatMessage.IsSystem && chatMessage.Content.Length > 0)
            {
                string content = chatMessage.Content.ToString();
                string replaced = ReplacePlaceholders(content);
                if (replaced != content)
                    chatMessage.Content = replaced;
            }

            return true;
        }

        private static string ReplacePlaceholders(string content)
        {
            if (content.Contains("%modifierMenuKeybind%"))
            {
                string displayName = GetKeyDisplayName(Plugin.modSettings.panelKeybind);
                content = content.Replace("%modifierMenuKeybind%", displayName);
            }
            if (content.Contains("%spawnPuckKeybind%"))
            {
                string displayName = InputManager.GetKeyBindDisplayString(InputManager.RespawnPuckAction);
                content = content.Replace("%spawnPuckKeybind%", displayName);
            }
            if (content.Contains("%positionSelectKeybind%"))
            {
                string displayName = InputManager.GetKeyBindDisplayString(InputManager.PositionSelectAction);
                content = content.Replace("%positionSelectKeybind%", displayName);
            }
            if (content.Contains("%useKeybind%"))
            {
                string displayName = InputManager.GetKeyBindDisplayString(InputManager.UseAction);
                content = content.Replace("%useKeybind%", displayName);
            }
            if (content.Contains("%lookKeybind%"))
            {
                string displayName = InputManager.GetKeyBindDisplayString(InputManager.LookAction);
                content = content.Replace("%lookKeybind%", displayName);
            }
            if (content.Contains("%pissKeybind%"))
            {
                string displayName = GetKeyDisplayName(Plugin.modSettings.pissKeybind);
                content = content.Replace("%pissKeybind%", displayName);
            }
            if (content.Contains("%fireKeybind%"))
            {
                string displayName = GetKeyDisplayName(Plugin.modSettings.fireKeybind);
                content = content.Replace("%fireKeybind%", displayName);
            }
            if (content.Contains("%reloadKeybind%"))
            {
                string displayName = GetKeyDisplayName(Plugin.modSettings.reloadKeybind);
                content = content.Replace("%reloadKeybind%", displayName);
            }
            if (content.Contains("%gunMenuKeybind%"))
            {
                string displayName = GetKeyDisplayName(Plugin.modSettings.gunMenuKeybind);
                content = content.Replace("%gunMenuKeybind%", displayName);
            }
            return content;
        }

        private static string GetKeyDisplayName(string keybind)
        {
            // Handle InputSystem paths like "<keyboard>/g"
            if (keybind.Contains("/"))
            {
                string key = keybind.Substring(keybind.LastIndexOf('/') + 1);
                if (key == "leftButton") return "LEFT CLICK";
                if (key == "rightButton") return "RIGHT CLICK";
                if (key == "middleButton") return "MIDDLE CLICK";
                return key.ToUpper();
            }
            // Handle simple names like "f3"
            return keybind.ToUpper();
        }
    }

    [HarmonyPatch(typeof(SpectatorCamera), "OnNetworkPostSpawn")]
    public class SpectatorCameraPatch
    {
        [HarmonyPostfix]
        public static void Postfix(SpectatorCamera __instance)
        {
            SpectatorCamera = __instance;
        }
    }
    
    [HarmonyPatch(typeof(PlayerCamera), "OnNetworkPostSpawn")]
    public class PlayerCameraPatch
    {
        [HarmonyPostfix]
        public static void Postfix(PlayerCamera __instance)
        {
            PlayerCamera = __instance;
        }
    }
}