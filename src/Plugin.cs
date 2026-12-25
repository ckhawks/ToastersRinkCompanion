// Plugin.cs

using System;
using System.Linq;
using HarmonyLib;
using ToastersRinkCompanion.handlers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace ToastersRinkCompanion;

public class Plugin : IPuckPlugin
{
    public static string MOD_NAME = "ToastersRinkCompanion";
    public static string MOD_VERSION = "2.0.6";
    public static string MOD_GUID = "pw.stellaric.toaster.rinkcompanion";

    static readonly Harmony harmony = new Harmony(MOD_GUID);
    
    public static InputAction panelAction;
    public static InputAction drillSaveAction;
    public static InputAction drillLoadAction;
    public static InputAction openCaseAction;
    public static InputAction puckBlockAction;
    public static InputAction pissAction;
    public static InputAction handednessSwapAction;
    public static InputAction fireAction;
    public static InputAction reloadAction;
    public static InputAction gunMenuAction;
    public static InputAction equipWheelAction;
    public static ModSettings modSettings;

    public bool OnEnable()
    {
        Plugin.Log($"Enabling...");
        try
        {
            if (IsDedicatedServer())
            {
                Plugin.Log("Environment: dedicated server.");
                Plugin.Log($"This is only meant to be used on clients!");
            }
            else
            {
                Plugin.Log("Environment: client.");
                Plugin.Log("Patching methods...");
                int patchedCount = 0;
                int failedCount = 0;
                foreach (var type in typeof(Plugin).Assembly.GetTypes())
                {
                    if (!forge.ForgeBoot.Released && (type.Namespace ?? "").StartsWith("ToastersRinkCompanion.forge"))
                        continue;

                    if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0 ||
                        type.GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                            .Any(t => t.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0))
                    {
                        try
                        {
                            harmony.PatchAll(type);
                            patchedCount++;
                        }
                        catch (Exception e)
                        {
                            failedCount++;
                            LogError($"Failed to patch {type.FullName}: {e.Message}");
                        }
                    }
                }
                Plugin.Log($"Patching complete: {patchedCount} succeeded, {failedCount} failed.");
                AIGoalieFilter.Setup();
                GoalieShapes.Setup();
                AIGoalieFilter.TryPatchTRLHeadColors(harmony);
                HubJerseyDisplay.TryPatchTRLJerseys(harmony);
                Plugin.Log($"Patched methods:");
                LogAllPatchedMethods();
                MessagingHandler.Setup();
                ModInputCapture.Enable();

                // Preload collectibles asset bundle + case/particle/text prefabs at boot so
                // the first case-open broadcast doesn't pay ~4.7 MB of synchronous asset loads
                // on the main thread mid-game. Per-item prefabs (LoadPrefab(itemName)) still
                // load lazily since the full item list isn't known here.
                try { ToastersRinkCompanion.collectibles.CollectiblePrefabs.Setup(); }
                catch (Exception e) { Plugin.LogError($"CollectiblePrefabs.Setup failed: {e.Message}"); }

                modSettings = ModSettings.Load();
                modSettings.Save(); // So that it writes any missing config values immediately

                RecreateAction(ref panelAction,     modSettings.panelKeybind);
                RecreateAction(ref drillSaveAction, modSettings.drillSaveKeybind);
                RecreateAction(ref drillLoadAction, modSettings.drillLoadKeybind);
                RecreateAction(ref openCaseAction,  modSettings.openCaseKeybind);
                RecreateAction(ref puckBlockAction, modSettings.puckBlockKeybind);
                RecreateAction(ref pissAction,      modSettings.pissKeybind);
                RecreateAction(ref handednessSwapAction, modSettings.handednessSwapKeybind);
                RecreateAction(ref fireAction,      modSettings.fireKeybind);
                RecreateAction(ref reloadAction,    modSettings.reloadKeybind);
                RecreateAction(ref gunMenuAction,   modSettings.gunMenuKeybind);
                RecreateAction(ref equipWheelAction, modSettings.equipWheelKeybind);

                // Forge: piece prefabs, the grab, the fly camera and the editor. Inert until
                // a server running TRS greets this client.
                try { ToastersRinkCompanion.forge.ForgeBoot.Enable(); }
                catch (Exception e) { Plugin.LogError($"ForgeBoot.Enable failed: {e.Message}"); }

                Plugin.Log($"Fully setup!");
            }
            
            Plugin.Log($"Enabled!");
            return true;
        }
        catch (Exception e)
        {
            Plugin.LogError($"Failed to Enable: {e.Message}!");
            return false;
        }
    }

    public bool OnDisable()
    {
        try
        {
            Plugin.Log($"Disabling...");
            harmony.UnpatchSelf();

            // OnEnable sets nothing up on a dedicated server, and teardown would write vanilla
            // stick limits over the server mod's.
            if (IsDedicatedServer())
            {
                Plugin.Log($"Disabled! Goodbye!");
                return true;
            }

            // Order matters; see the notes on each group. Every step is isolated so one failure
            // doesn't leave the rest of the game modded.

            // Anything that tells the server a held input was released, while the router is up.
            Teardown("GunMode", handlers.guns.GunMode.Teardown);
            Teardown("Equipment", handlers.equipment.Equipment.Teardown);
            Teardown("PuckBlockInput", PuckBlockInput.Teardown);
            Teardown("PissInput", PissInput.Teardown);
            Teardown("HandednessSwapInput", HandednessSwapInput.Teardown);
            Teardown("FestivalFreeLook", FestivalFreeLook.Teardown);
            Teardown("LookHints", LookHints.Teardown);

            // Needs its tracked chat lines, which the session reset forgets.
            Teardown("JuggleRallyTimer", JuggleRallyTimer.Teardown);
            Teardown("MatchEndPanel", MatchEndPanel.Teardown);

            // Same reset a disconnect runs, then stop listening to the network.
            Teardown("Session state", MessagingHandler.ResetSessionState);
            Teardown("MessagingHandler", MessagingHandler.Teardown);
            Teardown("JsonMessageRouter", JsonMessageRouter.Shutdown);

            // Gameplay. StickModifiers after GunMode and Equipment so no one still counts as armed.
            Teardown("StickModifiers", StickModifiers.Teardown);
            Teardown("FuckGoals", FuckGoals.Teardown);
            Teardown("AIGoalieFilter", AIGoalieFilter.Teardown);
            Teardown("TrainingHudLabel", TrainingHudLabel.Teardown);
            Teardown("SingleGoalieTag", SingleGoalieTag.Teardown);

            // Match UI, props and visuals.
            Teardown("PositionSelectButtons", PositionSelectButtons.Teardown);
            Teardown("ArenaPhaseLabel", ArenaPhaseLabel.Teardown);
            Teardown("FestivalHud", FestivalHud.Teardown);
            Teardown("MinimapFog", MinimapFog.Teardown);
            Teardown("ArenaMinimap", ArenaMinimap.Teardown);
            Teardown("ServerNameAnimation", ServerNameAnimation.Teardown);
            Teardown("PuckScale", PuckScale.Teardown);
            Teardown("Balls", Balls.Teardown);
            Teardown("Cubes", Cubes.Teardown);
            Teardown("ArenaMapDisplay", ArenaMapDisplay.Teardown);
            Teardown("HubMapDisplay", HubMapDisplay.Teardown);
            Teardown("HubVolumetrics", HubVolumetrics.Teardown);
            Teardown("PrefabSpawner", PrefabSpawner.TeardownAll);
            Teardown("Cones", Cones.Teardown);
            Teardown("Jail", Jail.Teardown);
            Teardown("Sign", Sign.Teardown);
            Teardown("RockEvent", RockEvent.Teardown);
            Teardown("RockEventUI", RockEventUI.Teardown);
            Teardown("MemeDisplay", MemeDisplay.Teardown);
            Teardown("TeamLogoDisplay", TeamLogoDisplay.Teardown);
            Teardown("StarPlayerGlow", StarPlayerGlow.Teardown);
            Teardown("PissVisuals", PissVisuals.Teardown);
            Teardown("PuckBlockOutline", PuckBlockOutline.Teardown);
            Teardown("PuckBlockIndicator", PuckBlockIndicator.Teardown);

            // F3 panel and modifier HUD. EISTeamData after TeamLogoDisplay, which shows its textures.
            Teardown("ModifierPanelUI", modifiers.ModifierPanelUI.Teardown);
            Teardown("VotePopupUI", modifiers.VotePopupUI.Teardown);
            Teardown("PollMessaging", modifiers.PollMessaging.Teardown);
            Teardown("ActiveModifiersHUD", modifiers.ActiveModifiersHUD.Teardown);
            Teardown("EISTeamData", modifiers.EISTeamData.Teardown);

            // Collectibles and core UI.
            Teardown("Opening", collectibles.Opening.Teardown);
            Teardown("CollectibleRenderer", collectibles.CollectibleRenderer.Teardown);
            Teardown("CollectiblesTab", collectibles.CollectiblesTab.Teardown);
            Teardown("ChatFormatting", ChatFormatting.Teardown);
            Teardown("UIPopup", UIPopup.Teardown);
            Teardown("ServerMigration", ServerMigration.Teardown);
            Teardown("HubTravel", handlers.HubTravel.Teardown);
            Teardown("WatchPucksOf", extras.WatchPucksOf.Teardown);
            Teardown("ClientChat", ClientChat.Teardown);

            Teardown("ForgeBoot", forge.ForgeBoot.Disable);

            // Unloads the bundle that case openings, item shows and Forge nameplates draw from.
            Teardown("CollectiblePrefabs", collectibles.CollectiblePrefabs.Teardown);

            Teardown("ModEvents", ModEvents.UnsubscribeAll);
            Teardown("ModInputCapture", ModInputCapture.Disable);

            DisposeAction(ref panelAction);
            DisposeAction(ref drillSaveAction);
            DisposeAction(ref drillLoadAction);
            DisposeAction(ref openCaseAction);
            DisposeAction(ref puckBlockAction);
            DisposeAction(ref pissAction);
            DisposeAction(ref handednessSwapAction);
            DisposeAction(ref fireAction);
            DisposeAction(ref reloadAction);
            DisposeAction(ref gunMenuAction);
            DisposeAction(ref equipWheelAction);

            // Last: anything above may still read team colors or look up views.
            Teardown("TeamColorAccess", TeamColorAccess.Teardown);
            Teardown("UiViews", UiViews.Clear);

            Plugin.Log($"Disabled! Goodbye!");
            return true;
        }
        catch (Exception e)
        {
            Plugin.LogError($"Failed to disable: {e.Message}!");
            return false;
        }
    }

    private static void Teardown(string name, Action step)
    {
        try { step(); }
        catch (Exception e) { LogError($"{name} teardown failed: {e}"); }
    }

    public static bool IsDedicatedServer()
    {
        return SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;
    }

    public static void LogAllPatchedMethods()
    {
        var allPatchedMethods = harmony.GetPatchedMethods();
        var pluginId  = harmony.Id;

        var mine = allPatchedMethods
            .Select(m => new { method = m, info = Harmony.GetPatchInfo(m) })
            .Where(x =>
                // could be prefix, postfix, transpiler or finalizer
                x.info.Prefixes.  Any(p => p.owner == pluginId) ||
                x.info.Postfixes. Any(p => p.owner == pluginId) ||
                x.info.Transpilers.Any(p => p.owner == pluginId) ||
                x.info.Finalizers.Any(p => p.owner == pluginId)
            )
            .Select(x => x.method);

        foreach (var m in mine)
            Plugin.Log($" - {m.DeclaringType.FullName}.{m.Name}");
    }
    
    public static void RecreateAction(ref InputAction action, string binding)
    {
        action?.Disable();
        action = new InputAction(binding: binding);
        action.Enable();
    }

    public static void DisposeAction(ref InputAction action)
    {
        action?.Disable();
        action?.Dispose();
        action = null;
    }

    public static void Log(string message)
    {
        Debug.Log($"[{MOD_NAME}] {message}");
    }

    public static void LogError(string message)
    {
        Debug.LogError($"[{MOD_NAME}] {message}");
    }
    
    public static void LogWarning(string message)
    {
        Debug.LogWarning($"[{MOD_NAME}] {message}");
    }

    public static void AddLocalChatMessage(string content)
    {
        ChatCompat.AddSystemMessage(content);
    }
}