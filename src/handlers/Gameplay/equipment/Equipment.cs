using System;
using System.Collections.Generic;
using HarmonyLib;
using ToastersRinkCompanion.compat;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// Client half of hand-held equipment (server half: Suite's equipment.Equipment). A mode that turns
/// it on lets each player swap their stick for an item they own, picked on the equipment wheel.
///
/// <list type="bullet">
/// <item>Mirrors <c>equip_state</c>: whether equipment is on, what you own, and what everyone
/// holds and whether it is switched on.</item>
/// <item>Sends <c>equip_select</c> from the wheel and <c>equip_use</c> from the use bind (the
/// gun fire bind, left click). Your own on/off shows at once and is kept until the server
/// agrees or a second passes.</item>
/// <item>The runner hides the stick of everyone holding an item and draws the item along the
/// stick's aim ray, the same way gun mode draws guns.</item>
/// </list>
///
/// Gun mode wins where both are on: a player with a gun drawn is left to the gun runner.
/// </summary>
public static class Equipment
{
    public const string SelectMessageType = "equip_select";
    public const string UseMessageType = "equip_use";
    public const string StateMessageType = "equip_state";
    public const string CuffMessageType = "equip_cuff";
    public const string ReleaseMessageType = "equip_release";

    public const string Stick = "stick";
    public const string Hands = "hands";
    public const string Flashlight = "flashlight";
    public const string Taser = "taser";
    public const string Cuffs = "cuffs";

    /// <summary>Items that never switch on and off: the taser fires on a click, the cuffs work through the use prompt.</summary>
    public static bool IsActionItem(string item)
    {
        return item == Taser || item == Cuffs;
    }

    /// <summary>How long your own on/off wins over server state that hasn't caught up yet.</summary>
    private const float PredictionSeconds = 1f;

    [Serializable]
    public class HeldPayload
    {
        public ulong c;
        public string i;
        public bool on;
    }

    [Serializable]
    public class StatePayload
    {
        public bool enabled;
        public string[] owned;
        public HeldPayload[] held;

        /// <summary>Downed players nobody is carrying: the cuffs' use prompt goes on them.</summary>
        public ulong[] cuffable;
    }

    [Serializable]
    public class CuffPayload
    {
        public ulong target;
    }

    [Serializable]
    public class SelectPayload
    {
        public string item;
    }

    [Serializable]
    public class UsePayload
    {
        public bool on;
    }

    public struct HeldItem
    {
        public string Item;
        public bool On;
    }

    public static bool FeatureEnabled { get; private set; }

    private static readonly Dictionary<ulong, HeldItem> _held = new();
    private static readonly List<string> _owned = new();

    private static bool _predicting;
    private static bool _predictedOn;
    private static float _predictedUntil;

    private static bool _useDown;

    /// <summary>The use bind went down over a menu or the wheel; ignore it until released.</summary>
    private static bool _swallowUse;

    private static GameObject _runnerObject;

    /// <summary>Items you own, the stick first, in the order the wheel shows them.</summary>
    public static IReadOnlyList<string> Owned => _owned;

    private static ulong LocalClientId =>
        NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

    public static string DisplayName(string item)
    {
        switch (item)
        {
            case Stick: return "Stick";
            case Hands: return "Empty Hands";
            case Flashlight: return "Flashlight";
            case Taser: return "Taser";
            case Cuffs: return "Cuffs";
            default: return item;
        }
    }

    // ------------------------------------------------------------------ state

    /// <summary>What a player holds, or null for their stick.</summary>
    public static HeldItem? HeldBy(ulong clientId)
    {
        if (!FeatureEnabled || !_held.TryGetValue(clientId, out var held)) return null;

        if (clientId == LocalClientId && _predicting) held.On = _predictedOn;
        return held;
    }

    /// <summary>Whether this player holds a real item: not their stick, and not empty hands.</summary>
    public static bool HoldsItem(ulong clientId)
    {
        return FeatureEnabled && _held.TryGetValue(clientId, out var held) && held.Item != Hands;
    }

    public static string LocalItem => HeldBy(LocalClientId)?.Item ?? Stick;

    private static readonly HashSet<ulong> _cuffable = new();

    /// <summary>Downed players nobody is carrying, from the server.</summary>
    public static IReadOnlyCollection<ulong> Cuffable => _cuffable;

    public static bool IsCuffable(ulong clientId) => _cuffable.Contains(clientId);

    /// <summary>Whether you are carrying someone: the server turns your cuffs on while you do.</summary>
    public static bool LocalCarrying
    {
        get
        {
            var held = HeldBy(LocalClientId);
            return held != null && held.Value.Item == Cuffs && held.Value.On;
        }
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<StatePayload>(StateMessageType, (_, payload) => ApplyState(payload));
        SecurityGearView.RegisterHandlers();
    }

    private static void ApplyState(StatePayload payload)
    {
        FeatureEnabled = payload.enabled;

        _owned.Clear();
        _owned.Add(Stick);
        if (payload.owned != null)
            foreach (var item in payload.owned)
                if (item != null && !_owned.Contains(item)) _owned.Add(item);

        _held.Clear();
        if (payload.held != null)
            foreach (var held in payload.held)
                if (held?.i != null && held.i != Stick) _held[held.c] = new HeldItem { Item = held.i, On = held.on };

        _cuffable.Clear();
        if (payload.cuffable != null)
            foreach (var id in payload.cuffable) _cuffable.Add(id);

        if (_predicting && _held.TryGetValue(LocalClientId, out var local) && local.On == _predictedOn)
            _predicting = false;

        if (FeatureEnabled && _runnerObject == null)
        {
            _runnerObject = new GameObject("TRC_Equipment");
            Object.DontDestroyOnLoad(_runnerObject);
            _runnerObject.AddComponent<EquipmentRunner>();
        }
        else if (!FeatureEnabled && _runnerObject != null)
        {
            // The runner puts the sticks back in OnDestroy.
            Object.Destroy(_runnerObject);
            _runnerObject = null;
            EquipmentWheel.Hide();
        }

        // Holding an item raises that player's stick aim limits on the server; ours must match
        // or the compressed aim angle decodes wrong on one side.
        StickModifiers.Reapply();
    }

    // ------------------------------------------------------------------ requests

    public static void Request(string item)
    {
        Send(SelectMessageType, new SelectPayload { item = item });
    }

    internal static void SendCuff(ulong target)
    {
        Send(CuffMessageType, new CuffPayload { target = target });
    }

    internal static void SendRelease()
    {
        Send(ReleaseMessageType, new { });
    }

    private static void SetLocalOn(bool on)
    {
        _predicting = true;
        _predictedOn = on;
        _predictedUntil = Time.unscaledTime + PredictionSeconds;
        Send(UseMessageType, new UsePayload { on = on });
    }

    private static void Send(string type, object payload)
    {
        try
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsConnectedClient) return;
            JsonMessageRouter.SendMessage(type, NetworkManager.ServerClientId, payload);
        }
        catch (Exception e)
        {
            Plugin.LogError($"Equipment send ({type}) failed: {e.Message}");
        }
    }

    /// <summary>Called every frame by the runner: the wheel, the use bind and the prediction timeout.</summary>
    public static void Tick()
    {
        if (_predicting && Time.unscaledTime > _predictedUntil) _predicting = false;

        // A click that picks on the wheel closes it; that click must not also switch the item.
        bool wheelWasOpen = EquipmentWheel.IsVisible;
        EquipmentWheel.Tick();
        TickUse(wheelWasOpen);
    }

    private static void TickUse(bool wheelWasOpen)
    {
        var action = Plugin.fireAction;
        if (action == null) return;

        bool pressed = action.IsPressed();
        bool edge = pressed && !_useDown;
        _useDown = pressed;

        var held = HeldBy(LocalClientId);
        if (held == null || held.Value.Item == Hands) return;

        var ui = GlobalStateManager.UIState;
        bool uiOpen = ChatCompat.IsChatFocused
                      || modifiers.ModifierPanelUI.IsVisible
                      || wheelWasOpen
                      || EquipmentWheel.IsVisible
                      || ui.IsMouseRequired
                      || ui.IsGameInputBlocked;
        if (uiOpen)
        {
            _swallowUse = pressed;
            return;
        }

        if (_swallowUse)
        {
            if (pressed) return;
            _swallowUse = false;
        }

        if (!edge) return;

        // The taser fires and the server says what came of it. The cuffs work through the use prompt
        // (CuffsInteraction), so a click with them does nothing.
        if (held.Value.Item == Taser) Send(UseMessageType, new UsePayload { on = true });
        else if (!IsActionItem(held.Value.Item)) SetLocalOn(!held.Value.On);
    }

    // ------------------------------------------------------------------ lifecycle

    /// <summary>Drops all equipment state and puts every stick back. Called on disconnect.</summary>
    public static void Clear()
    {
        FeatureEnabled = false;
        _held.Clear();
        _owned.Clear();
        _cuffable.Clear();
        _predicting = false;
        _useDown = false;
        _swallowUse = false;

        if (_runnerObject != null) Object.Destroy(_runnerObject);
        _runnerObject = null;

        EquipmentWheel.Hide();
        StickModifiers.Reapply();
    }

    /// <summary>
    /// Plugin disable: closes the wheel (releasing its input capture), destroys the runner at once
    /// (which puts every stick back), and frees the loaded flashlight model.
    /// </summary>
    public static void Teardown()
    {
        EquipmentWheel.Teardown();

        if (_runnerObject != null)
        {
            // Deactivated first so its LateUpdate cannot run again this frame; OnDestroy still runs.
            _runnerObject.SetActive(false);
            Object.Destroy(_runnerObject);
            _runnerObject = null;
        }

        FeatureEnabled = false;
        _held.Clear();
        _owned.Clear();
        _predicting = false;

        FlashlightModel.Teardown();
        FlashlightView.TeardownShared();
        SecurityGearView.Teardown();
    }

    /// <summary>
    /// Left click is the game's Track bind, which swings the camera onto the puck. While you hold
    /// an item, the same button switches it, so Track is held off.
    /// </summary>
    [HarmonyPatch(typeof(PlayerInput), "UpdateInputs")]
    public static class SuppressTrackPatch
    {
        [HarmonyPostfix]
        public static void Postfix(PlayerInput __instance)
        {
            if (!FeatureEnabled) return;
            if (Plugin.fireAction == null || !Plugin.fireAction.IsPressed()) return;
            if (NetworkManager.Singleton == null) return;
            if (__instance.OwnerClientId != NetworkManager.Singleton.LocalClientId) return;
            if (!HoldsItem(__instance.OwnerClientId)) return;

            __instance.TrackInput.ClientValue = false;
        }
    }
}
