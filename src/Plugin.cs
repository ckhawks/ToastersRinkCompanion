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
                AIGoalieFilter.TryPatchTRLHeadColors(harmony);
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

            // Tear down the messaging lifecycle and input so nothing dangles or
            // double-registers if the plugin is re-enabled in the same session.
            try { MessagingHandler.Teardown(); } catch (Exception e) { LogError($"MessagingHandler teardown failed: {e.Message}"); }
            try { JsonMessageRouter.Shutdown(); } catch (Exception e) { LogError($"JsonMessageRouter shutdown failed: {e.Message}"); }

            try { ToastersRinkCompanion.forge.ForgeBoot.Disable(); }
            catch (Exception e) { LogError($"ForgeBoot.Disable failed: {e.Message}"); }

            try { ModEvents.UnsubscribeAll(); }
            catch (Exception e) { LogError($"ModEvents.UnsubscribeAll failed: {e.Message}"); }

            try { ModInputCapture.Disable(); }
            catch (Exception e) { LogError($"ModInputCapture.Disable failed: {e.Message}"); }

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

            Plugin.Log($"Disabled! Goodbye!");
            return true;
        }
        catch (Exception e)
        {
            Plugin.LogError($"Failed to disable: {e.Message}!");
            return false;
        }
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