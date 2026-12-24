using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The concourse's centrepiece: Toaster's toaster (the map's Spin_Toaster, which MapMotion turns and
/// bobs) dressed as a hologram on its display plinth:
/// - the toaster itself stays a plain steel toaster; a bright white scan band sweeps up through it
///   every few seconds (a shell of its own mesh, a touch larger, whose UVs run up its height);
/// - a faint white projector beam from the plinth's disc (FEAT_toaster_beam) up to the toaster;
/// - three thin rings of light orbiting it on different tilts;
/// - the slots' toasting glow pulsing gently.
/// Everything is additive and unlit (the game's URP particle shader), built at runtime, so the map
/// bundle needs no custom shader.
/// </summary>
public class HoloToaster : MonoBehaviour
{
    private static readonly Color Holo = new(0.92f, 0.96f, 1f);
    private const float ScanPeriod = 4.5f;
    private const float ScanSweep = 1.8f;

    private Transform _toaster;
    private Material _shellMat;
    private Material _beamMat;
    private readonly List<Transform> _rings = new();
    private readonly List<Vector3> _ringAxes = new();
    private readonly List<Material> _glowMats = new();
    private Vector3 _centre;

    public static void Attach(GameObject map)
    {
        Transform toaster = null;
        Transform beam = null;
        foreach (var t in map.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Spin_Toaster") toaster = t;
            else if (t.name == "FEAT_toaster_beam") beam = t;
        }
        if (toaster == null) return;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
        {
            Plugin.LogError("HoloToaster: no URP particle shader; the toaster stays plain.");
            return;
        }
        var holo = map.AddComponent<HoloToaster>();
        holo.Build(toaster, beam, shader);
    }

    private void Build(Transform toaster, Transform beam, Shader shader)
    {
        _toaster = toaster;
        var renderer = toaster.GetComponent<Renderer>();
        _centre = renderer != null ? renderer.bounds.center : toaster.position;
        float size = renderer != null ? renderer.bounds.extents.magnitude : 3f;

        // Scan shell: the toaster's own mesh again, a little larger, its UVs replaced by height up the
        // toaster (as it stands now), drawn additively with a single bright band that sweeps up it.
        var filter = toaster.GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null)
        {
            _shellMat = Additive(shader, ScanBand(), Color.black);
            var shell = new GameObject("HoloShell");
            shell.transform.SetParent(toaster, false);
            shell.transform.localScale = Vector3.one * 1.02f;
            shell.AddComponent<MeshFilter>().sharedMesh = HeightUVs(filter.sharedMesh, toaster);
            var mr = shell.AddComponent<MeshRenderer>();
            var mats = new Material[filter.sharedMesh.subMeshCount];
            for (int i = 0; i < mats.Length; i++) mats[i] = _shellMat;
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // The slots' and lever's glow, to pulse.
        if (renderer != null)
        {
            foreach (var m in renderer.materials)
            {
                if (m.name.Contains("Toaster_Slot")) _glowMats.Add(m);
            }
        }

        // Projector beam: an open cone from the plinth's disc to just under the toaster.
        if (beam != null)
        {
            _beamMat = Additive(shader, BeamGradient(), Holo * 0.12f);
            var cone = new GameObject("HoloBeam");
            cone.transform.SetParent(transform, true);
            cone.transform.position = beam.position;
            float height = Mathf.Max(1f, _centre.y - beam.position.y - size * 0.25f);
            cone.AddComponent<MeshFilter>().sharedMesh = Cone(2.2f, 1.2f, height, 40);
            var mr = cone.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _beamMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // Orbiting rings.
        var ringMat = Additive(shader, null, Holo * 0.45f);
        float[] radii = { size * 1.05f, size * 1.2f, size * 1.35f };
        Vector3[] tilts = { new(18f, 0f, 0f), new(-25f, 40f, 10f), new(8f, -70f, -30f) };
        Vector3[] axes = { Vector3.up, new Vector3(0.3f, 1f, 0.1f).normalized, new Vector3(-0.2f, 1f, 0.35f).normalized };
        for (int i = 0; i < 3; i++)
        {
            var pivot = new GameObject("HoloRing_" + i).transform;
            pivot.SetParent(transform, true);
            pivot.position = _centre;
            pivot.rotation = Quaternion.Euler(tilts[i]);
            var line = pivot.gameObject.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = 72;
            for (int k = 0; k < 72; k++)
            {
                float a = Mathf.PI * 2f * k / 72;
                // A broken ring: short gaps make the turning visible.
                float r = radii[i] * (k % 12 == 0 ? 0.985f : 1f);
                line.SetPosition(k, new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            }
            line.widthMultiplier = 0.03f + 0.01f * i;
            line.sharedMaterial = ringMat;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _rings.Add(pivot);
            _ringAxes.Add(axes[i]);
        }
    }

    private void Update()
    {
        float t = Time.time;
        if (_shellMat != null)
        {
            // The band's centre sits at v 0.5 of its texture; carry it from below the toaster to above.
            float u = (t % ScanPeriod) / ScanSweep;
            float pos = Mathf.Lerp(-0.15f, 1.15f, Mathf.Clamp01(u));
            _shellMat.SetTextureOffset("_BaseMap", new Vector2(0f, 0.5f - pos));
            _shellMat.SetColor("_BaseColor", u <= 1f ? Holo * 1.6f : Color.black);
        }
        if (_beamMat != null)
        {
            _beamMat.SetTextureOffset("_BaseMap", new Vector2(t * 0.05f, -t * 0.6f));
            _beamMat.SetColor("_BaseColor", Holo * (0.11f + 0.03f * Mathf.Sin(t * 2.3f)));
        }
        for (int i = 0; i < _rings.Count; i++)
        {
            if (_rings[i] == null) continue;
            if (_toaster != null) _rings[i].position = _toaster.position;
            _rings[i].Rotate(_ringAxes[i], (i % 2 == 0 ? 1f : -1f) * (20f + 12f * i) * Time.deltaTime, Space.World);
        }
        foreach (var m in _glowMats)
        {
            if (m == null || !m.HasProperty("_EmissionColor")) continue;
            m.SetColor("_EmissionColor", new Color(1f, 0.42f, 0.1f) * (1.1f + 0.5f * Mathf.Sin(t * 1.7f)));
        }
    }

    private static Material Additive(Shader shader, Texture2D tex, Color color)
    {
        var m = new Material(shader) { name = "HoloAdditive" };
        if (tex != null) m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 2f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Cull", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3000;
        return m;
    }

    /// <summary>One scan band centred at v 0.5: a sharp bright leading edge, a soft trail below it with
    /// a few faint lines, black (nothing, additively) everywhere else. Clamped, so it never repeats.</summary>
    private static Texture2D ScanBand()
    {
        const int h = 256;
        var tex = new Texture2D(4, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < h; y++)
        {
            float d = (y - h * 0.5f) / h;
            float v;
            if (d >= 0f) v = Mathf.Exp(-d * d / 0.00004f);
            else v = Mathf.Max(Mathf.Exp(-d * d / 0.00004f), 0.35f * Mathf.Exp(d / 0.06f) * (y % 6 < 2 ? 1f : 0.4f));
            if (y < 2 || y > h - 3) v = 0f;
            for (int x = 0; x < 4; x++) tex.SetPixel(x, y, new Color(v, v, v, v));
        }
        tex.Apply();
        return tex;
    }

    /// <summary>A copy of the toaster's mesh with UV0 running 0 to 1 up its world height as it stands at
    /// build time, so the scan band climbs it (and leans and turns with it after).</summary>
    private static Mesh HeightUVs(Mesh src, Transform t)
    {
        var mesh = Object.Instantiate(src);
        mesh.name = "HoloShell";
        var verts = mesh.vertices;
        var up = t.InverseTransformDirection(Vector3.up).normalized;
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var v in verts)
        {
            float h = Vector3.Dot(Vector3.Scale(v, t.lossyScale), up);
            lo = Mathf.Min(lo, h);
            hi = Mathf.Max(hi, h);
        }
        var uvs = new Vector2[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            float h = Vector3.Dot(Vector3.Scale(verts[i], t.lossyScale), up);
            uvs[i] = new Vector2(0.5f, (h - lo) / Mathf.Max(hi - lo, 0.001f));
        }
        mesh.uv = uvs;
        return mesh;
    }

    /// <summary>The beam: bright at the projector, fading up, with streaks that scroll.</summary>
    private static Texture2D BeamGradient()
    {
        const int w = 64, h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
        var rnd = new System.Random(5);
        var streak = new float[w];
        for (int x = 0; x < w; x++) streak[x] = 0.5f + 0.5f * (float)rnd.NextDouble();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float v = streak[x] * (0.6f + 0.4f * Mathf.Sin(y / (float)h * Mathf.PI * 4f));
                tex.SetPixel(x, y, new Color(v, v, v, v));
            }
        }
        tex.Apply();
        return tex;
    }

    /// <summary>An open cone, base radius r0 at the origin, top radius r1 at `height`, UVs round and up;
    /// fading toward the top through vertex colours.</summary>
    private static Mesh Cone(float r0, float r1, float height, int seg)
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var cols = new List<Color>();
        var tris = new List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float a = Mathf.PI * 2f * i / seg;
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            verts.Add(new Vector3(c * r0, 0f, s * r0));
            verts.Add(new Vector3(c * r1, height, s * r1));
            uvs.Add(new Vector2(i / (float)seg * 4f, 0f));
            uvs.Add(new Vector2(i / (float)seg * 4f, 1f));
            cols.Add(Color.white);
            cols.Add(new Color(0f, 0f, 0f, 0f));
        }
        for (int i = 0; i < seg; i++)
        {
            int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
            tris.AddRange(new[] { a, b, c, b, d, c });
        }
        var mesh = new Mesh { name = "HoloBeam" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
