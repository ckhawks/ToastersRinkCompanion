using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// The cuffs go through the game's own use prompt, the way hub seats do. While you hold the cuffs and
/// carry nobody, every downed player the server says is free to cuff gets an Interactable box that
/// follows their body: hold free look, aim at them, press use, and the server is asked to take hold
/// (equip_cuff). The hub-style hint ([look] + [use] CUFF) floats over them as you come close.
///
/// While you carry someone, a prompt at the bottom of the screen shows the use key: press it (not
/// aimed at anything else usable) to put them down (equip_release).
/// </summary>
public static class CuffsInteraction
{
    private const string CuffLabel = "Cuff";

    /// <summary>The box round a body, in the body's own frame: it lies along the body's up when they are down.</summary>
    private static readonly Vector3 BoxCentre = new(0f, 0.9f, 0f);
    private static readonly Vector3 BoxSize = new(1f, 2f, 1f);

    /// <summary>Where the hint floats, over the body's middle.</summary>
    private static readonly Vector3 HintOffset = new(0f, 0.6f, 0f);

    private class Target
    {
        public PlayerBody Body;
        public GameObject Box;
    }

    private static readonly Dictionary<ulong, Target> _targets = new();
    private static readonly List<ulong> _stale = new();

    private static VisualElement _release;
    private static HudKeys.Keycap _releaseKey;
    private static float _nextBind;

    /// <summary>Called every frame by the equipment runner.</summary>
    public static void Tick()
    {
        var local = PlayerRegistry.LocalPlayer;
        bool holdingCuffs = local != null && Equipment.LocalItem == Equipment.Cuffs;
        bool carrying = holdingCuffs && Equipment.LocalCarrying;

        TickTargets(holdingCuffs && !carrying, local);
        TickRelease(carrying);
    }

    private static void TickTargets(bool offer, Player local)
    {
        _stale.Clear();
        foreach (var id in _targets.Keys)
            if (!offer || !Equipment.IsCuffable(id)) _stale.Add(id);
        foreach (var id in _stale) Remove(id);

        if (!offer) return;

        int layer = LayerMask.NameToLayer("Interactable");
        if (layer < 0) return;

        foreach (var id in Equipment.Cuffable)
        {
            if (id == local.OwnerClientId) continue;

            var player = PlayerRegistry.GetPlayerByClientId(id);
            var body = player != null ? player.PlayerBody : null;
            if (_targets.TryGetValue(id, out var target) && target.Body != body)
            {
                Remove(id);
                target = null;
            }

            if (body == null) continue;
            if (target == null) target = Add(id, body, layer);

            // A box of its own that follows the body, not a child of it: a collider under the body's
            // rigidbody would become part of the body.
            target.Box.transform.SetPositionAndRotation(body.transform.position, body.transform.rotation);
        }
    }

    private static Target Add(ulong id, PlayerBody body, int layer)
    {
        var box = new GameObject("TRC_CuffInteract") { layer = layer };
        box.transform.SetPositionAndRotation(body.transform.position, body.transform.rotation);
        var collider = box.AddComponent<BoxCollider>();
        collider.center = BoxCentre;
        collider.size = BoxSize;

        // Added after the box is sized: Interactable works out its centre in Awake.
        var interactable = box.AddComponent<Interactable>();
        interactable.SetLabel(CuffLabel);
        interactable.UseRequested += _ => Equipment.SendCuff(id);

        HubPrompts.Add(body.transform, HintOffset, "cuff");

        var target = new Target
        {
            Body = body,
            Box = box,
        };
        _targets[id] = target;
        return target;
    }

    private static void Remove(ulong id)
    {
        if (!_targets.TryGetValue(id, out var target)) return;
        _targets.Remove(id);

        if (target.Box != null) Object.Destroy(target.Box);
        if (target.Body != null) HubPrompts.Clear(target.Body.transform);
    }

    // ------------------------------------------------------------------ release

    private static void TickRelease(bool carrying)
    {
        if (!carrying)
        {
            if (_release != null) _release.style.display = DisplayStyle.None;
            return;
        }

        ShowRelease();

        var use = InputManager.UseAction;
        if (use == null || !use.WasPressedThisFrame()) return;
        if (!InputUtils.IsGameplayInputAllowed()) return;
        if (GlobalStateManager.InteractionTarget.HasInteractable) return;

        Equipment.SendRelease();
    }

    private static void ShowRelease()
    {
        var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (ui == null) return;

        if (_release == null)
        {
            _release = new VisualElement { name = "TRC_CuffsRelease", pickingMode = PickingMode.Ignore };
            _release.style.position = Position.Absolute;
            _release.style.left = 0;
            _release.style.right = 0;
            _release.style.bottom = 120;
            _release.style.alignItems = Align.Center;

            var panel = HudKeys.Panel();
            _releaseKey = new HudKeys.Keycap(22);
            panel.Add(_releaseKey.Root);
            panel.Add(HudKeys.Gap(8));
            panel.Add(HudKeys.Text("RELEASE", 15));
            _release.Add(panel);
        }

        if (_release.parent == null) ui.Add(_release);
        if (Time.unscaledTime >= _nextBind)
        {
            _nextBind = Time.unscaledTime + 1f;
            _releaseKey.Bind(InputManager.UseAction, "E");
        }

        _release.style.display = DisplayStyle.Flex;
    }

    /// <summary>The runner went away: every box, hint and prompt goes with it.</summary>
    public static void Teardown()
    {
        _stale.Clear();
        _stale.AddRange(_targets.Keys);
        foreach (var id in _stale) Remove(id);

        _release?.RemoveFromHierarchy();
        _release = null;
        _releaseKey = null;
    }
}
