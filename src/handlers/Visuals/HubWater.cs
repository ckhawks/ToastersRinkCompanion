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

    /// <summary>A finely triangulated water mesh whose vertices rise and fall in slow waves (the garden pond).</summary>
    private class Wavy
    {
        public Mesh Mesh;
        public Vector3[] Rest;
        public Vector3[] Moved;
        /// <summary>Each vertex's world x and z, so neighbouring ponds' waves don't line up with their own axes.</summary>
        public Vector2[] World;
        public float Scale;
    }

    private static readonly List<Wavy> _wavy = new();
    /// <summary>Wave height in metres, peak to rest.</summary>
    private const float WaveHeight = 0.03f;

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
        foreach (var f in hall.GetComponentsInChildren<MeshFilter>(true))
        {
            if (f.name != "Room_Fishing_Water" || f.sharedMesh == null) continue;
            if (!f.sharedMesh.isReadable)
            {
                Plugin.Log($"Hub water: {f.name}'s mesh isn't readable; no waves.");
                continue;
            }
            // Its own copy: the bundle's mesh stays as built.
            var mesh = UnityEngine.Object.Instantiate(f.sharedMesh);
            mesh.MarkDynamic();
            f.sharedMesh = mesh;
            var rest = mesh.vertices;
            var world = new Vector2[rest.Length];
            for (int i = 0; i < rest.Length; i++)
            {
                Vector3 w = f.transform.TransformPoint(rest[i]);
                world[i] = new Vector2(w.x, w.z);
            }
            // Displacement is along world up; turn that into the mesh's own space once.
            Vector3 upLocal = f.transform.InverseTransformDirection(Vector3.up);
            _wavy.Add(new Wavy { Mesh = mesh, Rest = rest, Moved = (Vector3[])rest.Clone(), World = world, Scale = 1f / Mathf.Max(1e-4f, upLocal.magnitude) });
            _waveUp.Add(upLocal.normalized);
            Plugin.Log($"Hub water: waves on {f.name}, {rest.Length} vertices.");
        }
        if (_materials.Count == 0 && _falls.Count == 0 && _wavy.Count == 0) return;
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
        _wavy.Clear();
        _waveUp.Clear();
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

    private static readonly List<Vector3> _waveUp = new();

    /// <summary>Three slow, long waves crossing at different angles, a few centimetres high.</summary>
    private static void MoveWaves(float t)
    {
        for (int m = 0; m < _wavy.Count; m++)
        {
            var w = _wavy[m];
            if (w.Mesh == null) continue;
            Vector3 up = _waveUp[m] * (w.Scale * WaveHeight);
            for (int i = 0; i < w.Rest.Length; i++)
            {
                Vector2 p = w.World[i];
                float h = 0.5f * Mathf.Sin(p.x * 0.9f + t * 0.8f)
                    + 0.3f * Mathf.Sin(p.y * 1.3f - t * 0.65f)
                    + 0.2f * Mathf.Sin((p.x + p.y) * 2.1f + t * 1.3f);
                w.Moved[i] = w.Rest[i] + up * h;
            }
            w.Mesh.vertices = w.Moved;
            w.Mesh.RecalculateNormals();
        }
    }

    public class WaterRunner : MonoBehaviour
    {
        private void Update()
        {
            float t = Time.time;
            MoveWaves(t);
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
