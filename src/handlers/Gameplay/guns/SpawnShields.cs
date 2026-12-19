using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// A see-through bubble in team colour around every other skater who is still spawn protected,
/// so you know your shots won't land. It flickers in its last half second. Your own protection is
/// shown on the HUD instead, since a bubble around the camera would tint the whole screen.
/// </summary>
public static class SpawnShields
{
    public static readonly Color HudColor = new(0.55f, 0.85f, 1f);

    private static readonly Color RedTint = new(1f, 0.35f, 0.3f, 1f);
    private static readonly Color BlueTint = new(0.3f, 0.6f, 1f, 1f);

    private const float Alpha = 0.22f;
    private const float FlickerTime = 0.5f;

    private class Shield
    {
        public GameObject Root;
        public Material Material;
    }

    private static readonly Dictionary<ulong, Shield> _shields = new();
    private static readonly HashSet<ulong> _seen = new();
    private static readonly List<ulong> _stale = new();
    private static Mesh _sphere;

    public static void Tick(ulong localId, Shader unlit)
    {
        _seen.Clear();
        float now = Time.time;

        foreach (var player in PlayerRegistry.GetPlayers(true))
        {
            if (player == null || player.IsReplay || player.PlayerBody == null) continue;
            if (player.OwnerClientId == localId) continue;

            float left = GunMode.ProtectionLeft(player.OwnerClientId);
            if (left <= 0f) continue;

            var shield = Ensure(player.OwnerClientId, unlit);
            if (shield == null) continue;
            _seen.Add(player.OwnerClientId);

            if (!BodyBounds(player.PlayerBody, out Bounds bounds)) continue;

            shield.Root.transform.position = bounds.center;
            float size = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z) * 1.15f;
            shield.Root.transform.localScale = Vector3.one * size;

            bool flickerOff = left < FlickerTime && Mathf.Repeat(now * 12f, 1f) < 0.5f;
            var tint = player.Team == PlayerTeam.Red ? RedTint : BlueTint;
            float pulse = 0.85f + 0.15f * Mathf.Sin(now * 6f);
            tint.a = flickerOff ? 0f : Alpha * pulse;
            SetColor(shield.Material, tint);
        }

        _stale.Clear();
        foreach (var kvp in _shields)
            if (!_seen.Contains(kvp.Key)) _stale.Add(kvp.Key);

        foreach (var id in _stale) Remove(id);
    }

    public static void Clear()
    {
        _stale.Clear();
        _stale.AddRange(_shields.Keys);
        foreach (var id in _stale) Remove(id);
    }

    private static Shield Ensure(ulong clientId, Shader unlit)
    {
        if (_shields.TryGetValue(clientId, out var shield) && shield.Root != null) return shield;
        if (unlit == null) return null;

        if (_sphere == null)
        {
            var probe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _sphere = probe.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(probe);
        }

        var root = new GameObject($"TRC_SpawnShield_{clientId}");
        root.AddComponent<MeshFilter>().sharedMesh = _sphere;
        var renderer = root.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var material = GunAssets.AlphaBlended(unlit, Texture2D.whiteTexture, Color.clear);
        renderer.sharedMaterial = material;

        shield = new Shield
        {
            Root = root,
            Material = material,
        };
        _shields[clientId] = shield;
        return shield;
    }

    private static void Remove(ulong clientId)
    {
        if (!_shields.TryGetValue(clientId, out var shield)) return;

        if (shield.Root != null) Object.Destroy(shield.Root);
        if (shield.Material != null) Object.Destroy(shield.Material);
        _shields.Remove(clientId);
    }

    private static void SetColor(Material material, Color color)
    {
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
    }

    /// <summary>The skater's colliders together: body, head and legs.</summary>
    private static bool BodyBounds(PlayerBody body, out Bounds bounds)
    {
        bounds = default;
        bool any = false;

        foreach (var collider in body.GetComponentsInChildren<Collider>())
        {
            if (collider == null || !collider.enabled || collider.isTrigger) continue;

            if (any) bounds.Encapsulate(collider.bounds);
            else bounds = collider.bounds;
            any = true;
        }

        return any;
    }
}
