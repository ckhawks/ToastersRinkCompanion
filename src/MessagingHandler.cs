// MessagingHandler.cs
//
// Owns the client's connection lifecycle to a Toaster's Rink server and the
// handful of core envelopes (greetings, showVersion, Chat debug, openLink) that
// don't have an obvious feature owner. Everything else is delegated to feature
// modules that self-register via their own RegisterHandlers() static method
// from SetupHandlers() below.

using System;
using HarmonyLib;
using ToastersRinkCompanion.collectibles;
using ToastersRinkCompanion.handlers;
using Unity.Netcode;
using UnityEngine;

namespace ToastersRinkCompanion;

public static class MessagingHandler
{
    private static bool _handlersRegistered = false;

    public static bool connectedToToastersRink = false;
    public static string serverVersion = "";
    public static string serverFlavor = "";

    /// <summary>The server's mode ("hockey", "arena", "festival", "hub"). Empty before the greeting.</summary>
    public static string module = "";

    /// <summary>Hockey, or a server too old to say which mode it runs.</summary>
    public static bool IsHockey => string.IsNullOrEmpty(module) || module == "hockey";

    /// <summary>Hockey or the hub: the modes with the economy, the training and warmup actions and the meme board.</summary>
    public static bool HasHockeyKits => IsHockey || module == "hub";
    public static bool serverCompTweaksEnabled = false;
    public static bool serverIsNoob = false;

    // Only run for clients
    public static void Setup()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null)
        {
            Plugin.LogError("NetworkManager is null during setup");
            return;
        }

        // Handle initial connection and disconnect cleanup. Unsubscribe first so a
        // repeated Setup() (e.g. plugin re-enable) doesn't stack duplicate handlers.
        nm.OnClientConnectedCallback -= OnClientConnected;
        nm.OnClientConnectedCallback += OnClientConnected;
        nm.OnClientDisconnectCallback -= OnClientDisconnected;
        nm.OnClientDisconnectCallback += OnClientDisconnected;

        // If already connected, set up immediately
        if (nm.IsConnectedClient || nm.IsServer)
            SetupHandlers();
    }

    // Unsubscribe the NetworkManager lifecycle callbacks. Called on plugin disable.
    public static void Teardown()
    {
        var nm = NetworkManager.Singleton;
        if (nm != null)
        {
            nm.OnClientConnectedCallback -= OnClientConnected;
            nm.OnClientDisconnectCallback -= OnClientDisconnected;
        }
        _handlersRegistered = false;
    }

    private static void OnClientConnected(ulong clientId)
    {
        Plugin.Log($"Client {clientId} connected, setting up handlers...");
        SetupHandlers();
    }

    private static void OnClientDisconnected(ulong clientId)
    {
        Plugin.Log($"Client {clientId} disconnected");
        if (clientId != NetworkManager.Singleton.LocalClientId) return;

        ResetSessionState();
        Plugin.Log("Local client disconnected, handlers will be re-registered on reconnect");
    }

    /// <summary>
    /// Drop everything tied to the current server session: per-server flags, spawned props,
    /// HUD elements and stores. Runs on local disconnect and on plugin disable.
    /// </summary>
    public static void ResetSessionState()
    {
        _handlersRegistered = false;
        connectedToToastersRink = false;
        serverFlavor = "";
        module = "";
        serverCompTweaksEnabled = false;
        serverIsNoob = false;

        PuckScale.currentPuckScale = 1;
        ArenaAnnouncer.Hide();
        ArenaMapDisplay.Clear();
        HubMapDisplay.Clear();
        Balls.currentBallsEnabled = false;
        Cubes.currentCubesEnabled = false;
        Cones.ClearCones();
        Portals.ClearPortals();
        Ramps.ClearRamps();
        Warehouse.Clear();
        Halfpipe.Clear();
        RinkSize.Clear();
        DriftingNets.Clear();
        StickEffects.Clear();
        Jail.ClearAllJails();
        Sign.DestroySign();
        MemeDisplay.Cleanup();
        TeamLogoDisplay.Cleanup();
        UpdatableChat.Clear();
        ChatFormatting.Clear();
        JuggleRallyTimer.Clear();
        FuckGoals.CleanupAllCustomFrames();
        RockEventUI.Hide();
        MinimapObjects.Clear();
        ScoreboardStats.ResetHeaders();
        MatchEndPanel.Hide();
        StarPlayerGlow.Cleanup();
        HubJerseyDisplay.Cleanup();
        PissVisuals.Clear();
        PissHUD.Clear();
        handlers.guns.GunMode.Clear();
        handlers.equipment.Equipment.Clear();

        ToastersRinkCompanion.modifiers.ModifierRegistry.Clear();
        ToastersRinkCompanion.modifiers.ServerState.Clear();
        ToastersRinkCompanion.modifiers.ActiveModifiersHUD.Clear();
        ToastersRinkCompanion.modifiers.VotePopupUI.Hide();
        ToastersRinkCompanion.modifiers.ModifierPanelUI.Hide();
        ToastersRinkCompanion.modifiers.PlayerModStore.Clear();
        ToastersRinkCompanion.modifiers.PlayerStatsStore.Clear();
        ToastersRinkCompanion.modifiers.MatchStarsStore.Clear();
        ToastersRinkCompanion.modifiers.FeedbackTab.Clear();

        MOTDUI.Hide();
        CollectiblesStore.Clear();
        FestivalHud.Refresh();
    }

    private static void SetupHandlers()
    {
        if (_handlersRegistered) return;

        try
        {
            JsonMessageRouter.ForceReinitialize(); // handle reconnections

            // ----- Modules that own their own registration -----
            // Chat / display
            UpdatableChat.RegisterHandlers();
            JuggleRallyTimer.RegisterHandlers();
            ChatFormatting.RegisterHandlers();
            MemeDisplay.RegisterHandlers();
            TeamLogoDisplay.RegisterHandlers();
            UIPopup.RegisterHandlers();

            // Modifier system
            ToastersRinkCompanion.modifiers.ModifierMessaging.RegisterHandlers();
            ToastersRinkCompanion.modifiers.PollMessaging.RegisterHandlers();
            ToastersRinkCompanion.modifiers.PlayerModStore.RegisterHandlers();
            ToastersRinkCompanion.modifiers.PlayerStatsStore.RegisterHandlers();
            ToastersRinkCompanion.modifiers.MatchStarsStore.RegisterHandlers();
            ToastersRinkCompanion.modifiers.FeedbackTab.RegisterHandlers();

            // Collectibles
            CollectiblesMessaging.RegisterHandlers();
            Opening.RegisterHandlers();
            CollectibleRenderer.RegisterHandlers();

            // Match flow / visuals
            MatchEndPanel.RegisterEvents();
            StarPlayerGlow.RegisterEvents();
            SuppressCameraOverlay.RegisterHandlers();
            RockEvent.RegisterHandlers();
            PuckBlockOutline.RegisterHandlers();
            PuckBlockInput.RegisterHandlers();
            PuckBlockIndicator.RegisterHandlers();
            PissVisuals.RegisterHandlers();
            PissInput.RegisterHandlers();
            PissHUD.RegisterHandlers();
            HandednessSwapInput.RegisterHandlers();
            handlers.guns.GunMode.RegisterHandlers();
            handlers.equipment.Equipment.RegisterHandlers();
            ArenaAnnouncer.RegisterHandlers();
            ArenaMapDisplay.RegisterHandlers();
            HubMapDisplay.RegisterHandlers();
            HubSeats.RegisterHandlers();
            HubToys.RegisterHandlers();
            HubCasino.RegisterHandlers();
            HubFishing.RegisterHandlers();
            HubJerseyDisplay.RegisterHandlers();
            HubTravel.RegisterHandlers();

            // Prop toggles
            Cones.RegisterHandlers();
            Ramps.RegisterHandlers();
            Warehouse.RegisterHandlers();
            Halfpipe.RegisterHandlers();
            RinkSize.RegisterHandlers();
            DriftingNets.RegisterHandlers();
            StickEffects.RegisterHandlers();
            Pillars.RegisterHandlers();
            BigWalls.RegisterHandlers();
            CenterWall.RegisterHandlers();
            GoalRamps.RegisterHandlers();
            Tarps.RegisterHandlers();
            DummyX2.RegisterHandlers();
            SpeedBumps.RegisterHandlers();
            PuckScale.RegisterHandlers();
            Balls.RegisterHandlers();
            Cubes.RegisterHandlers();
            Portals.RegisterHandlers();
            Jail.RegisterHandlers();

            // Goal position syncing (keybind/Harmony setup)
            FuckGoals.Initialize();

            // ----- Core envelopes that don't have a natural module home -----
            RegisterCoreHandlers();

            _handlersRegistered = true;
            Plugin.Log("Setup is complete - handlers registered.");
        }
        catch (Exception e)
        {
            Plugin.LogError($"Failed to setup handlers: {e}");
        }
    }

    private static void RegisterCoreHandlers()
    {
        // `greetings` — initial handshake from the server. Without
        // requireConnected, because it's literally what flips us to connected.
        JsonMessageRouter.RegisterTypedHandler<GreetingsPayload>(
            "greetings",
            (_, greetingsPayload) =>
            {
                if (greetingsPayload.companionTargetVersion == null) return;

                connectedToToastersRink = true;
                AIGoalieFilter.RemoveExistingAIGoalies();
                serverVersion = greetingsPayload.toastersRinkSuiteVersion ?? "";
                serverFlavor = greetingsPayload.serverFlavor ?? "";

                // The F3 panel's tabs depend on the module; rebuild it on next open if it changed.
                string newModule = greetingsPayload.module ?? "";
                if (newModule != module) ToastersRinkCompanion.modifiers.ModifierPanelUI.Destroy();
                module = newModule;
                HubPuckSilhouette.Refresh();
                FestivalHud.Refresh();
                serverCompTweaksEnabled = greetingsPayload.compTweaksEnabled;
                serverIsNoob = greetingsPayload.noobServer;

                string outdatedNote = greetingsPayload.companionTargetVersion == Plugin.MOD_VERSION
                    ? ""
                    : $" <br><color=red>Companion is out of date (server expecting {greetingsPayload.companionTargetVersion}, client on {Plugin.MOD_VERSION})! Type <b>/outdated</b> for info.</color>";
                Plugin.AddLocalChatMessage(
                    $"<size=14><i>Toaster's Rink Companion version {Plugin.MOD_VERSION} connected.</i>{outdatedNote}</size>");

                Plugin.Log($"Received `Greetings` message from Toaster's Rink {greetingsPayload.companionTargetVersion}, we're connected!");
                Sign.SpawnSign();
                CollectiblePrefabs.Setup();
                // No MOTD at the hub or the festival. The hub's hall arrives in hub_map just after this
                // greeting, so HubMapDisplay hides it then.
                // TODO: a hub/festival MOTD of its own in place of none.
                if (module != "festival") MOTDUI.Show();

                // Tell the server we have the companion installed.
                JsonMessageRouter.SendMessage("companion_hello", 0, new { version = Plugin.MOD_VERSION });
            },
            requireConnected: false);

        // `showVersion` — server-pinged version line printed to local chat.
        JsonMessageRouter.RegisterTypedHandler<EnabledPayload>(
            "showVersion",
            (_, _) => Plugin.AddLocalChatMessage(
                $"Toaster's Rink Companion {Plugin.MOD_VERSION} connected."));

        // `Chat` — debug passthrough that logs any chat relayed by the server.
        JsonMessageRouter.RegisterTypedHandler<ChatPayload>(
            "Chat",
            (sender, chatPayload) =>
            {
                string prefix = NetworkManager.Singleton.IsServer ? "SVR" : "CLT";
                Plugin.Log($"[{prefix}] Got chat from {sender}: {chatPayload.text}");
                Plugin.AddLocalChatMessage($"[{prefix}] Got chat from {sender}: {chatPayload.text}");
            });

        // `openLink` — open a URL in the player's browser.
        JsonMessageRouter.RegisterTypedHandler<OpenLinkInBrowserPayload>(
            "openLink",
            (_, payload) => Application.OpenURL(payload.link));

        // `migrate_server` — server is draining; connect to the destination immediately.
        JsonMessageRouter.RegisterTypedHandler<MigrateServerPayload>(
            "migrate_server",
            (_, payload) => ServerMigration.Handle(payload));
    }

    // ---------------------------------------------------------------
    // Core envelope DTOs
    // ---------------------------------------------------------------

    [Serializable]
    public class MigrateServerPayload
    {
        public string ip;
        public int port;
        public string serverName;
    }

    [Serializable]
    public class GreetingsPayload
    {
        public string companionTargetVersion;
        public string toastersRinkSuiteVersion;
        public string serverFlavor;
        public string module;
        public bool compTweaksEnabled;
        public bool noobServer;
    }

    [Serializable]
    public class ChatPayload
    {
        public ulong from;
        public string text;
    }

    [Serializable]
    public class OpenLinkInBrowserPayload
    {
        public string link;

        public OpenLinkInBrowserPayload(string linkValue)
        {
            this.link = linkValue;
        }
    }
}
