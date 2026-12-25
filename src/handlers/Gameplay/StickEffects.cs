using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// What Suite's stick modifiers look like: the glow of Hot Stick (hot_sticks) and the sizes of Stick
/// Lottery (stick_sizes, since the game syncs where a stick is but not how big). Players are named by
/// client id. Runs only while there is something to show.
/// </summary>
public class StickEffects : MonoBehaviour
{
    // How fast a glow follows the heat the server last sent, per second.
    private const float GlowSpeed = 2f;
    private const float MinGlow = 0.02f;
    private const float LightFrom = 0.35f;
    private const float LightRange = 2.6f;
    private const float LightIntensity = 2.2f;
    // From this heat the blade flickers: shoot now or lose it.
    private const float FlickerFrom = 0.75f;
    private const float FlickersPerSecond = 9f;
    // The glow is whole over the blade and gone this far from it.
    private const float BladeReach = 0.32f;
    private const float GlowReach = 0.75f;
    private const float GlowThickness = 0.004f;

    private static readonly Color Warm = new(1f, 0.16f, 0.02f);
    private static readonly Color Hot = new(1f, 0.85f, 0.35f);
    private static readonly Color Burnt = new(0.07f, 0.03f, 0.03f);

    private static readonly AccessTools.FieldRef<Stick, StickMesh> MeshRef =
        AccessTools.FieldRefAccess<Stick, StickMesh>("stickMesh");

    private static readonly AccessTools.FieldRef<StickMesh, MeshRenderer> RendererRef =
        AccessTools.FieldRefAccess<StickMesh, MeshRenderer>("stickMeshRenderer");

    [Serializable]
    public class HeatPayload
    {
        public bool reset;
        public HeatEntry[] sticks;
    }

    [Serializable]
    public class HeatEntry
    {
        public ulong clientId;
        public float heat;
        public bool burnt;
    }

    [Serializable]
    public class SizesPayload
    {
        public SizeEntry[] sticks;
    }

    [Serializable]
    public class SizeEntry
    {
        public ulong clientId;
        public float scale;
    }

    private class Glow
    {
        public float Heat;
        public bool IsBurnt;
        public float Shown;
        public Light Light;
        /// <summary>The skin of light over the blade, and the stick mesh it was made from.</summary>
        public GameObject Skin;
        public Mesh SkinMesh;
        public Mesh From;
        public Material Material;
    }

    private static StickEffects _runner;
    private static readonly Dictionary<ulong, Glow> _glows = new();
    private static readonly Dictionary<ulong, float> _sizes = new();
    private static readonly List<ulong> _done = new();

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<HeatPayload>("hot_sticks", (_, payload) =>
        {
            if (payload.reset)
                foreach (Glow glow in _glows.Values) glow.Heat = 0f;
            foreach (HeatEntry entry in payload.sticks ?? Array.Empty<HeatEntry>())
            {
                if (!_glows.TryGetValue(entry.clientId, out Glow glow)) _glows.Add(entry.clientId, glow = new Glow());
                glow.Heat = entry.heat;
                glow.IsBurnt = entry.burnt;
            }
            Run();
        });

        JsonMessageRouter.RegisterTypedHandler<SizesPayload>("stick_sizes", (_, payload) =>
        {
            ResetSizes();
            foreach (SizeEntry entry in payload.sticks ?? Array.Empty<SizeEntry>()) _sizes[entry.clientId] = entry.scale;
            Run();
        });
    }

    public static void Clear()
    {
        ResetSizes();
        foreach (Glow glow in _glows.Values) Cool(glow);
        _glows.Clear();
        if (_runner != null) Object.Destroy(_runner.gameObject);
        _runner = null;
    }

    private static void Run()
    {
        if (_runner != null || (_glows.Count == 0 && _sizes.Count == 0)) return;
        _runner = new GameObject("Stick Effects").AddComponent<StickEffects>();
    }

    private void LateUpdate()
    {
        // Every frame, so a stick that has just spawned gets its size and glow too.
        foreach (Player player in PlayerRegistry.GetPlayers(false))
        {
            if (player == null || player.Stick == null) continue;
            if (_sizes.TryGetValue(player.OwnerClientId, out float scale))
                player.Stick.transform.localScale = Vector3.one * scale;
            if (_glows.TryGetValue(player.OwnerClientId, out Glow glow)) Show(player.Stick, glow);
        }

        _done.Clear();
        foreach (var pair in _glows)
            if (pair.Value.Heat <= 0f && pair.Value.Shown <= MinGlow) _done.Add(pair.Key);
        foreach (ulong clientId in _done)
        {
            Cool(_glows[clientId]);
            _glows.Remove(clientId);
        }

        if (_glows.Count > 0 || _sizes.Count > 0) return;
        _runner = null;
        Object.Destroy(gameObject);
    }

    private static void ResetSizes()
    {
        foreach (Player player in PlayerRegistry.GetPlayers(false))
            if (player != null && player.Stick != null && _sizes.ContainsKey(player.OwnerClientId))
                player.Stick.transform.localScale = Vector3.one;
        _sizes.Clear();
    }

    // ------------------------------------------------------------------ glow

    private void Show(Stick stick, Glow glow)
    {
        glow.Shown = Mathf.MoveTowards(glow.Shown, glow.Heat, GlowSpeed * Time.deltaTime);
        StickMesh mesh = MeshRef(stick);
        MeshRenderer renderer = mesh != null ? RendererRef(mesh) : null;
        if (renderer == null) return;

        // A reskin or a respawn gives the stick another mesh.
        var filter = renderer.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null) return;
        if (glow.Skin == null || glow.From != filter.sharedMesh || glow.Skin.transform.parent != renderer.transform)
        {
            ClearSkin(glow);
            AddSkin(stick, filter, glow);
        }

        Color color = glow.IsBurnt ? Burnt : Color.Lerp(Warm, Hot, glow.Shown);
        float strength = Mathf.Sqrt(glow.Shown);
        if (!glow.IsBurnt && glow.Shown > FlickerFrom)
            strength *= 0.65f + 0.35f * Mathf.Cos(Time.time * FlickersPerSecond * 2f * Mathf.PI);
        color.a = strength;
        if (glow.Material != null) glow.Material.color = color;

        bool lit = !glow.IsBurnt && glow.Shown > LightFrom;
        if (glow.Light == null && lit)
        {
            glow.Light = new GameObject("Hot Stick Light").AddComponent<Light>();
            glow.Light.transform.SetParent(transform, false);
            glow.Light.type = LightType.Point;
            glow.Light.range = LightRange;
            glow.Light.shadows = LightShadows.None;
        }
        if (glow.Light == null) return;

        glow.Light.enabled = lit;
        glow.Light.transform.position = stick.BladeHandlePosition + Vector3.up * 0.25f;
        glow.Light.color = color;
        glow.Light.intensity = Mathf.InverseLerp(LightFrom, 1f, glow.Shown) * LightIntensity * strength;
    }

    /// <summary>
    /// A copy of the stick a hair bigger, see-through except over the blade. The stick's own material
    /// can't glow, and tinting it colors the whole stick.
    /// </summary>
    private static void AddSkin(Stick stick, MeshFilter filter, Glow glow)
    {
        glow.From = filter.sharedMesh;
        glow.Skin = new GameObject("Blade Glow");
        glow.Skin.transform.SetParent(filter.transform, false);
        if (!glow.From.isReadable) return;

        Vector3[] vertices = glow.From.vertices;
        Vector3[] normals = glow.From.normals;
        var colors = new Color[vertices.Length];
        Vector3 blade = filter.transform.InverseTransformPoint(stick.BladeHandlePosition);
        for (int i = 0; i < vertices.Length; i++)
        {
            float away = Vector3.Distance(vertices[i], blade);
            colors[i] = new Color(1f, 1f, 1f, Mathf.InverseLerp(GlowReach, BladeReach, away));
            if (normals.Length == vertices.Length) vertices[i] += normals[i] * GlowThickness;
        }

        glow.SkinMesh = new Mesh
        {
            name = "Blade Glow",
            indexFormat = glow.From.indexFormat,
            vertices = vertices,
            colors = colors,
            triangles = glow.From.triangles,
        };
        // Unlit, see-through and colored by the vertices.
        glow.Material = new Material(Shader.Find("Sprites/Default"));
        // After the stick, which is itself drawn as see-through.
        int stickQueue = filter.GetComponent<MeshRenderer>().sharedMaterial.renderQueue;
        glow.Material.renderQueue = Mathf.Max(stickQueue, 3000) + 50;
        glow.Skin.AddComponent<MeshFilter>().sharedMesh = glow.SkinMesh;
        var renderer = glow.Skin.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = glow.Material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static void Cool(Glow glow)
    {
        ClearSkin(glow);
        if (glow.Light != null) Object.Destroy(glow.Light.gameObject);
    }

    private static void ClearSkin(Glow glow)
    {
        if (glow.Skin != null) Object.Destroy(glow.Skin);
        if (glow.SkinMesh != null) Object.Destroy(glow.SkinMesh);
        if (glow.Material != null) Object.Destroy(glow.Material);
        glow.Skin = null;
        glow.SkinMesh = null;
        glow.Material = null;
        glow.From = null;
    }
}
