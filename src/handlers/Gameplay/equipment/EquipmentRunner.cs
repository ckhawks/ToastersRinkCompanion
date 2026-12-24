using System.Collections.Generic;
using HarmonyLib;
using ToastersRinkCompanion.handlers.guns;
using Unity.Netcode;
using UnityEngine;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// Per-frame driver while equipment is on: hides the stick of everyone holding an item, poses the
/// item along that stick's aim ray, and picks which flashlights get a real light. Destroying it puts
/// every stick back.
/// </summary>
public sealed class EquipmentRunner : MonoBehaviour
{
    /// <summary>Distance from the stick's raycast origin (out at the stick hand) to the grip, along the aim.</summary>
    private const float HoldDistance = 0.15f;

    /// <summary>How far the item is pulled from the stick hand toward the body's centre line.</summary>
    private const float CentrePull = 0.3f;

    /// <summary>
    /// Spot lights are costly and URP lights each object with only a few, so only this many
    /// flashlights, nearest the camera, light the world. Yours always does; the rest still show a beam.
    /// </summary>
    private const int MaxLights = 6;

    private static readonly AccessTools.FieldRef<StickPositioner, GameObject> RaycastOriginRef =
        AccessTools.FieldRefAccess<StickPositioner, GameObject>("raycastOrigin");

    private class Held
    {
        public string Item;
        public bool Local;

        /// <summary>Set for the flashlight and the taser; the cuffs are a plain model.</summary>
        public FlashlightView Flashlight;
        public SecurityGearView.Taser Taser;

        public GameObject Root;

        public void Destroy()
        {
            if (Flashlight != null) Flashlight.Destroy();
            else if (Taser != null) Taser.Destroy();
            else if (Root != null) Object.Destroy(Root);
        }
    }

    private readonly Dictionary<ulong, Held> _held = new();
    private readonly HashSet<ulong> _seen = new();
    private readonly List<ulong> _stale = new();
    private readonly Dictionary<Stick, (Renderer[] Renderers, bool[] WasEnabled)> _hiddenSticks = new();
    private readonly List<Stick> _deadSticks = new();
    private readonly List<FlashlightView> _lit = new();

    private void LateUpdate()
    {
        Equipment.Tick();
        SecurityGearView.Tick();
        CuffsInteraction.Tick();

        _seen.Clear();
        ulong localId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

        Player local = null;
        foreach (var player in PlayerRegistry.GetPlayers(true))
        {
            if (player != null && player.OwnerClientId == localId && !player.IsReplay) local = player;
            if (player == null || player.Stick == null || player.StickPositioner == null) continue;

            // A drawn gun belongs to the gun runner.
            if (GunMode.IsArmed(player.OwnerClientId)) continue;

            var item = Equipment.HeldBy(player.OwnerClientId);
            if (item == null)
            {
                ShowStick(player.Stick);
                continue;
            }

            HideStick(player.Stick);

            // Empty hands: the stick is put away and nothing is drawn. Leaving the key out of
            // _seen drops a flashlight they held before.
            if (item.Value.Item == Equipment.Hands) continue;

            // Replay clones share the real player's client id; key them apart.
            ulong key = player.IsReplay ? player.OwnerClientId | (1UL << 63) : player.OwnerClientId;
            _seen.Add(key);

            bool isLocal = player.OwnerClientId == localId && !player.IsReplay;
            var held = Ensure(key, item.Value.Item, isLocal);
            if (held == null) continue;

            if (!Pose(player, held.Root, isLocal)) continue;
            held.Flashlight?.SetOnIfChanged(item.Value.On);
            if (held.Taser != null)
            {
                held.Taser.Tick();
                if (!player.IsReplay) SecurityGearView.Tasers[player.OwnerClientId] = held.Taser;
            }
        }

        _stale.Clear();
        foreach (var kvp in _held)
            if (!_seen.Contains(kvp.Key)) _stale.Add(kvp.Key);
        foreach (var key in _stale)
        {
            _held[key].Destroy();
            _held.Remove(key);
            SecurityGearView.Tasers.Remove(key);
        }

        // Sticks that despawned leave dead keys behind.
        _deadSticks.Clear();
        foreach (var kvp in _hiddenSticks)
            if (kvp.Key == null) _deadSticks.Add(kvp.Key);
        foreach (var stick in _deadSticks) _hiddenSticks.Remove(stick);

        BudgetLights();
        EquipmentZoom.Tick(local);
    }

    private Held Ensure(ulong key, string item, bool isLocal)
    {
        if (_held.TryGetValue(key, out var held) && held.Item == item) return held;

        if (held != null)
        {
            held.Destroy();
            _held.Remove(key);
            SecurityGearView.Tasers.Remove(key);
        }

        held = new Held
        {
            Item = item,
            Local = isLocal,
        };

        if (item == Equipment.Taser)
        {
            held.Taser = SecurityGearView.BuildTaser();
            held.Root = held.Taser.Root;
        }
        else if (item == Equipment.Cuffs)
        {
            held.Root = SecurityGearView.BuildCuffs();
        }
        else
        {
            // Anything unknown is drawn as a flashlight, so a newer server never leaves a player
            // holding nothing.
            held.Flashlight = FlashlightView.Create();
            held.Root = held.Flashlight.Root;
        }

        held.Root.transform.SetParent(transform, false);
        _held[key] = held;
        return held;
    }

    /// <summary>
    /// Points the item down the stick's aim ray. Your own follows your raw input, with no network
    /// delay; everyone else's points from their raycast origin to their replicated blade handle,
    /// which the server placed along the same ray (b1676 stopped relaying the aim itself).
    /// </summary>
    private static bool Pose(Player player, GameObject root, bool isLocal)
    {
        GameObject origin = RaycastOriginRef(player.StickPositioner);
        var input = player.PlayerInput;
        if (origin == null || origin.transform.parent == null || input == null)
        {
            if (root.activeSelf) root.SetActive(false);
            return false;
        }

        if (!root.activeSelf) root.SetActive(true);

        Vector3 rayOrigin = origin.transform.position;
        Transform parent = origin.transform.parent;
        Vector3 aim;
        if (isLocal || player.Stick == null)
        {
            aim = parent.rotation * Quaternion.Euler(input.StickRaycastOriginAngleInput.ClientValue) * Vector3.forward;
        }
        else
        {
            Vector3 toBlade = player.Stick.BladeHandlePosition - rayOrigin;
            aim = toBlade.sqrMagnitude > 0.0001f ? toBlade.normalized : parent.forward;
        }

        Vector3 position = rayOrigin + aim * HoldDistance;
        var body = player.PlayerBody;
        if (body != null)
        {
            Vector3 right = body.transform.right;
            position += right * (Vector3.Dot(body.transform.position - rayOrigin, right) * CentrePull);
        }

        root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(aim, parent.up));
        return true;
    }

    /// <summary>Gives real lights to your own flashlight and the others nearest the camera, up to <see cref="MaxLights"/>.</summary>
    private void BudgetLights()
    {
        _lit.Clear();
        FlashlightView local = null;
        foreach (var held in _held.Values)
        {
            var flashlight = held.Flashlight;
            if (flashlight == null) continue;
            flashlight.LightEnabled = false;
            flashlight.CastShadows = false;
            if (!flashlight.On || !flashlight.Root.activeSelf) continue;
            if (held.Local) local = flashlight;
            else _lit.Add(flashlight);
        }

        int budget = MaxLights;
        if (local != null)
        {
            local.LightEnabled = true;
            local.CastShadows = true;
            budget--;
        }

        var camera = Camera.main;
        if (camera != null && _lit.Count > budget)
        {
            Vector3 eye = camera.transform.position;
            _lit.Sort((a, b) => (a.LensPosition - eye).sqrMagnitude.CompareTo((b.LensPosition - eye).sqrMagnitude));
        }

        for (int i = 0; i < _lit.Count && i < budget; i++) _lit[i].LightEnabled = true;

        foreach (var held in _held.Values) held.Flashlight?.Tick();
    }

    private void HideStick(Stick stick)
    {
        if (_hiddenSticks.ContainsKey(stick)) return;

        var renderers = stick.GetComponentsInChildren<Renderer>(true);
        var wasEnabled = new bool[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            wasEnabled[i] = renderers[i].enabled;
            renderers[i].enabled = false;
        }

        _hiddenSticks[stick] = (renderers, wasEnabled);
    }

    private void ShowStick(Stick stick)
    {
        if (!_hiddenSticks.TryGetValue(stick, out var entry)) return;

        for (int i = 0; i < entry.Renderers.Length; i++)
            if (entry.Renderers[i] != null) entry.Renderers[i].enabled = entry.WasEnabled[i];

        _hiddenSticks.Remove(stick);
    }

    private void OnDestroy()
    {
        EquipmentZoom.Teardown();

        foreach (var kvp in _hiddenSticks)
        {
            if (kvp.Key == null) continue;
            for (int i = 0; i < kvp.Value.Renderers.Length; i++)
                if (kvp.Value.Renderers[i] != null) kvp.Value.Renderers[i].enabled = kvp.Value.WasEnabled[i];
        }

        _hiddenSticks.Clear();

        foreach (var held in _held.Values) held.Destroy();
        _held.Clear();
        SecurityGearView.ClearFx();
        CuffsInteraction.Teardown();
    }
}
