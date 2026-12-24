using System;
using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Moving water for the hub's ponds, rills and basins: every hall material with "Water" in its name
/// (Pond_Water, Fish_Water, Prom_Water, Gdn_Water...) gets a ripple normal map drawn once here, in two
/// layers (URP Lit's main and detail normal maps) drifting different ways, plus a deeper colour and a
/// glossy surface, so the sky and lights glint off it. The map's water meshes have UVs in metres.
/// </summary>
public static class HubWater
{
    private const int Size = 256;

    private static Texture2D _ripples;
    private static readonly List<Material> _materials = new();
    /// <summary>Waterfall sheets ("Falls" in the material's name): their streak texture scrolls down.</summary>
    private static readonly List<Material> _falls = new();
    private static WaterRunner _runner;

    public static void Attach(GameObject hall)
    {
        Detach();
        if (hall == null) return;
        var seen = new HashSet<Material>();
        foreach (var r in hall.GetComponentsInChildren<Renderer>(true))
        {
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || !seen.Add(m)) continue;
                if (m.name.IndexOf("Falls", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _falls.Add(m);
                    continue;
                }
                if (m.name.IndexOf("Water", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Setup(m);
                _materials.Add(m);
            }
        }
        if (_materials.Count == 0 && _falls.Count == 0) return;
        if (_runner == null)
        {
            _runner = new GameObject("HubWaterRunner").AddComponent<WaterRunner>();
            UnityEngine.Object.DontDestroyOnLoad(_runner.gameObject);
        }
        Plugin.Log($"Hub water: {_materials.Count} water materials, {_falls.Count} falls.");
    }

    public static void Detach()
    {
        _materials.Clear();
        _falls.Clear();
        if (_runner != null) UnityEngine.Object.Destroy(_runner.gameObject);
        _runner = null;
    }

    private static void Setup(Material m)
    {
        var tex = Ripples();
        // The game's own Lit, as FixMaterials does for opaque materials: the bundle's copy may lack the
        // normal-map variants. Switching shader keeps the material's transparent settings and keywords.
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit != null && m.shader != lit)
        {
            int queue = m.renderQueue;
            m.shader = lit;
            m.renderQueue = queue;
        }
        // Deep, a little green, mostly see-through at the bottom of the alpha the map gave it.
        Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
        // Clear enough to see the koi: in game 0.55-0.85 alpha with strong ripples read as dark chrome.
        var deep = new Color(c.r * 0.85f, c.g * 0.95f, c.b * 0.9f, Mathf.Clamp(c.a - 0.05f, 0.35f, 0.6f));
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", deep);
        m.color = deep;
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.82f);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
        m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
        m.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 1f);
        if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 1f);

        if (m.HasProperty("_BumpMap"))
        {
            m.SetTexture("_BumpMap", tex);
            m.SetFloat("_BumpScale", 0.2f);
            m.EnableKeyword("_NORMALMAP");
            m.SetTextureScale("_BaseMap", Vector2.one * 0.35f);
        }
        if (m.HasProperty("_DetailNormalMap"))
        {
            m.SetTexture("_DetailNormalMap", tex);
            m.SetFloat("_DetailNormalMapScale", 0.15f);
            if (m.HasProperty("_DetailAlbedoMapScale")) m.SetFloat("_DetailAlbedoMapScale", 0f);
            m.EnableKeyword("_DETAIL_MULX2");
            m.SetTextureScale("_DetailAlbedoMap", Vector2.one * 0.9f);
        }
    }

    /// <summary>
    /// A tiling ripple normal map: a sum of sine waves with whole-number frequencies across the tile (so
    /// it wraps), turned into normals. Packed so URP reads it either way it unpacks normals: x in A and R
    /// forced to 1, y in G.
    /// </summary>
    private static Texture2D Ripples()
    {
        if (_ripples != null) return _ripples;
        var rng = new System.Random(7);
        var waves = new List<(int fx, int fy, float amp, float phase)>();
        for (int i = 0; i < 14; i++)
        {
            int fx = rng.Next(-6, 7);
            int fy = rng.Next(-6, 7);
            if (fx == 0 && fy == 0) fy = 1;
            float amp = 1f / Mathf.Sqrt(fx * fx + fy * fy);
            waves.Add((fx, fy, amp, (float)(rng.NextDouble() * Math.PI * 2)));
        }
        var h = new float[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float u = x / (float)Size * Mathf.PI * 2f;
                float v = y / (float)Size * Mathf.PI * 2f;
                float s = 0f;
                foreach (var w in waves) s += w.amp * Mathf.Sin(w.fx * u + w.fy * v + w.phase);
                h[y * Size + x] = s;
            }

        var px = new Color32[Size * Size];
        const float strength = 6f;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float hl = h[y * Size + (x + Size - 1) % Size];
                float hr = h[y * Size + (x + 1) % Size];
                float hd = h[((y + Size - 1) % Size) * Size + x];
                float hu = h[((y + 1) % Size) * Size + x];
                var n = new Vector3((hl - hr) * strength / 2f, (hd - hu) * strength / 2f, 1f).normalized;
                byte nx = (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255);
                byte ny = (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255);
                byte nz = (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255);
                px[y * Size + x] = new Color32(255, ny, nz, nx);
            }
        _ripples = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true)
        {
            name = "HubWaterRipples",
            wrapMode = TextureWrapMode.Repeat,
            anisoLevel = 4,
        };
        _ripples.SetPixels32(px);
        _ripples.Apply(true);
        return _ripples;
    }

    public class WaterRunner : MonoBehaviour
    {
        private void Update()
        {
            float t = Time.time;
            var main = new Vector2(t * 0.021f, t * 0.013f);
            var detail = new Vector2(-t * 0.017f, t * 0.024f);
            foreach (var m in _materials)
            {
                if (m == null) continue;
                m.SetTextureOffset("_BaseMap", main);
                m.SetTextureOffset("_DetailAlbedoMap", detail);
            }
            // The falls' streaks run down the sheet (its V).
            var fall = new Vector2(0f, t * 0.9f);
            foreach (var m in _falls)
            {
                if (m == null) continue;
                m.SetTextureOffset("_BaseMap", fall);
                m.mainTextureOffset = fall;
            }
        }
    }
}
