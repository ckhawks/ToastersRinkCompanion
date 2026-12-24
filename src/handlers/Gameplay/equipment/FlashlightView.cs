using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// One held flashlight: the model, a spot light at the lens and a visible beam.
///
/// The beam is three nested additive cones in one mesh, brightest in the narrow core and fading
/// with distance from the lens, cut short where the light hits something so it doesn't shine
/// through walls. Each frame its vertex colours fade it toward the cone's outline as seen from the
/// camera (the outline is where a real shaft of lit air is thinnest), so it has no hard edges.
/// It reads as light in the air whether or not a fog volume is running, and costs one draw call.
///
/// The spot light is the expensive part, so the runner decides which flashlights get one
/// (<see cref="LightEnabled"/>); the beam always shows.
/// </summary>
public sealed class FlashlightView
{
    private const float SpotAngle = 40f;
    private const float InnerSpotAngle = 16f;
    private const float Range = 40f;
    private const float Intensity = 16f;
    private static readonly Color LightColor = new(1f, 0.94f, 0.82f);

    /// <summary>Longest the beam is drawn; its brightness fades to nothing over this distance.</summary>
    private const float BeamLength = 14f;
    private const int BeamSegments = 32;

    /// <summary>Lens radius at the beam start, so the cones begin at the bezel rather than a point.</summary>
    private const float LensRadius = 0.022f;

    /// <summary>Brightness of the beam's brightest layer, the narrow core.</summary>
    private const float BeamBrightness = 0.35f;

    /// <summary>How sharply the beam fades toward its outline; higher is a softer, thinner-looking edge.</summary>
    private const float EdgeSoftness = 1.5f;

    /// <summary>
    /// Each beam layer: fraction of the spot angle it fills, and its brightness relative to the
    /// core. Each layer reads its own column of the fade texture, so this needs no vertex colours.
    /// </summary>
    private static readonly (float Spread, float Brightness)[] BeamLayers =
    {
        (0.35f, 1f),
        (0.65f, 0.6f),
        (1.00f, 0.35f),
    };

    private static Material _beamMaterial;
    private static Texture2D _beamFade;
    private static int _beamMask;

    public readonly GameObject Root;

    private readonly Renderer _lens;
    private readonly Material _lensMaterial;
    private readonly Light _light;
    private readonly GameObject _beam;
    private readonly Mesh _beamMesh;
    private readonly Transform _beamStart;
    private readonly Vector3[] _beamVertices;
    private readonly Vector3[] _beamNormals;
    private readonly Color[] _beamColours;

    private bool _on;
    private float _beamDrawnLength = -1f;

    public bool On => _on;

    /// <summary>Whether this flashlight's spot light may switch on; the runner caps how many do.</summary>
    public bool LightEnabled { get; set; }

    public bool CastShadows { get; set; }

    public Vector3 LensPosition => _beamStart.position;

    private FlashlightView(GameObject root, Renderer lens, Vector3 beamOrigin)
    {
        Root = root;
        _lens = lens;

        if (_lens != null)
        {
            // Our own copy, so lighting this lens leaves everyone else's alone.
            _lensMaterial = _lens.material;
        }

        _beamStart = new GameObject("BeamStart").transform;
        _beamStart.SetParent(root.transform, false);
        _beamStart.localPosition = beamOrigin;

        _light = _beamStart.gameObject.AddComponent<Light>();
        _light.type = LightType.Spot;
        _light.spotAngle = SpotAngle;
        _light.innerSpotAngle = InnerSpotAngle;
        _light.range = Range;
        _light.intensity = Intensity;
        _light.color = LightColor;
        _light.shadows = LightShadows.None;
        _light.renderMode = LightRenderMode.ForcePixel;
        _light.enabled = false;

        _beam = new GameObject("Beam");
        _beam.transform.SetParent(_beamStart, false);
        _beamMesh = new Mesh { name = "FlashlightBeam" };
        _beamMesh.MarkDynamic();
        _beamVertices = BuildBeam(_beamMesh);
        _beamNormals = new Vector3[_beamVertices.Length];
        _beamColours = new Color[_beamVertices.Length];
        _beam.AddComponent<MeshFilter>().sharedMesh = _beamMesh;
        var renderer = _beam.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = BeamMaterial();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        _beam.SetActive(false);

        SetOn(false);
    }

    public static FlashlightView Create()
    {
        var root = FlashlightModel.Build(out var lens, out var beamOrigin);
        if (root == null)
        {
            // No model: a plain dark rod, so the light still has something to come out of.
            root = new GameObject("Flashlight");
            var rod = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(rod.GetComponent<Collider>());
            rod.transform.SetParent(root.transform, false);
            rod.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            rod.transform.localScale = new Vector3(0.04f, 0.19f, 0.04f);
            rod.GetComponent<MeshRenderer>().material.color = new Color(0.03f, 0.03f, 0.03f);
            beamOrigin = new Vector3(0f, 0f, 0.19f);
        }

        return new FlashlightView(root, lens, beamOrigin);
    }

    public void SetOnIfChanged(bool on)
    {
        if (on != _on) SetOn(on);
    }

    public void SetOn(bool on)
    {
        _on = on;
        _beam.SetActive(on);

        if (_lensMaterial != null)
        {
            if (on)
            {
                _lensMaterial.EnableKeyword("_EMISSION");
                _lensMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                if (_lensMaterial.HasProperty("_EmissionColor")) _lensMaterial.SetColor("_EmissionColor", LightColor * 6f);
            }
            else
            {
                if (_lensMaterial.HasProperty("_EmissionColor")) _lensMaterial.SetColor("_EmissionColor", Color.black);
                _lensMaterial.DisableKeyword("_EMISSION");
            }
        }
    }

    /// <summary>Per frame, after the root is posed: light budget and where the beam stops.</summary>
    public void Tick()
    {
        bool lit = _on && LightEnabled;
        if (_light.enabled != lit) _light.enabled = lit;
        var shadows = CastShadows ? LightShadows.Soft : LightShadows.None;
        if (_light.shadows != shadows) _light.shadows = shadows;

        if (!_on) return;

        float length = BeamLength;
        if (Physics.Raycast(_beamStart.position, _beamStart.forward, out var hit, BeamLength, BeamMask(),
                QueryTriggerInteraction.Ignore))
            length = Mathf.Max(0.05f, hit.distance);

        if (Mathf.Abs(length - _beamDrawnLength) > 0.02f) ResizeBeam(length);
        ShadeBeam();
    }

    /// <summary>
    /// Fades each cone toward its outline as the camera sees it: full where the surface faces the
    /// camera, nothing where it is seen edge on. Additive, front and back faces together, this
    /// follows how much lit air a view ray passes through.
    /// </summary>
    private void ShadeBeam()
    {
        var camera = Camera.main;
        if (camera == null) return;

        Vector3 eye = _beam.transform.InverseTransformPoint(camera.transform.position);
        for (int i = 0; i < _beamVertices.Length; i++)
        {
            Vector3 view = eye - _beamVertices[i];
            float facing = Mathf.Abs(Vector3.Dot(_beamNormals[i], view.normalized));
            float f = Mathf.Pow(facing, EdgeSoftness);
            _beamColours[i] = new Color(f, f, f, f);
        }

        _beamMesh.colors = _beamColours;
    }

    public void Destroy()
    {
        if (_lensMaterial != null) Object.Destroy(_lensMaterial);
        if (_beamMesh != null) Object.Destroy(_beamMesh);
        if (Root != null) Object.Destroy(Root);
    }

    // ------------------------------------------------------------------ beam

    /// <summary>
    /// The beam ignores sticks (the hidden stick lies right along the aim), players and pucks, so it
    /// stops on the world: floors, walls, props.
    /// </summary>
    private static int BeamMask()
    {
        if (_beamMask != 0) return _beamMask;

        int ignored = 0;
        foreach (var name in new[] { "Stick", "Player", "Player Mesh", "Puck", "Puck Trigger" })
        {
            int layer = LayerMask.NameToLayer(name);
            if (layer >= 0) ignored |= 1 << layer;
        }

        _beamMask = ~ignored;
        return _beamMask;
    }

    /// <summary>Two rings per layer, at the lens and at the far end; UV v is distance over the full beam length.</summary>
    private static Vector3[] BuildBeam(Mesh mesh)
    {
        int ring = BeamSegments + 1;
        int perLayer = ring * 2;
        var vertices = new Vector3[perLayer * BeamLayers.Length];
        var uvs = new Vector2[vertices.Length];
        var indices = new List<int>();

        for (int l = 0; l < BeamLayers.Length; l++)
        {
            int start = l * perLayer;
            float u = LayerColumn(l);

            for (int s = 0; s < ring; s++)
            {
                uvs[start + s] = new Vector2(u, 0f);
                uvs[start + ring + s] = new Vector2(u, 1f);
            }

            for (int s = 0; s < BeamSegments; s++)
            {
                int a = start + s;
                int b = start + s + 1;
                int c = start + ring + s;
                int d = start + ring + s + 1;
                indices.Add(a);
                indices.Add(c);
                indices.Add(b);
                indices.Add(b);
                indices.Add(c);
                indices.Add(d);
            }
        }

        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.SetIndices(indices.ToArray(), MeshTopology.Triangles, 0);
        return vertices;
    }

    private void ResizeBeam(float length)
    {
        _beamDrawnLength = length;
        int ring = BeamSegments + 1;
        int perLayer = ring * 2;
        float halfAngle = SpotAngle * 0.5f * Mathf.Deg2Rad;

        for (int l = 0; l < BeamLayers.Length; l++)
        {
            int start = l * perLayer;
            float spread = BeamLayers[l].Spread;
            float nearRadius = LensRadius * Mathf.Lerp(0.6f, 1f, spread);
            float farRadius = nearRadius + length * Mathf.Tan(halfAngle * spread);

            for (int s = 0; s < ring; s++)
            {
                float angle = (float)s / BeamSegments * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                _beamVertices[start + s] = dir * nearRadius;
                _beamVertices[start + ring + s] = dir * farRadius + new Vector3(0f, 0f, length);

                // Square to the cone's surface: out from the axis, tipped back by the cone's slope.
                Vector3 normal = (dir * length - new Vector3(0f, 0f, farRadius - nearRadius)).normalized;
                _beamNormals[start + s] = normal;
                _beamNormals[start + ring + s] = normal;
            }
        }

        // The far ring's v is how far along the full-length fade it sits, so a beam cut short by a
        // wall ends at the brightness it has there instead of fading out early.
        var uvs = _beamMesh.uv;
        float v = length / BeamLength;
        for (int l = 0; l < BeamLayers.Length; l++)
        {
            int start = l * perLayer;
            for (int s = 0; s < ring; s++) uvs[start + ring + s] = new Vector2(uvs[start + ring + s].x, v);
        }

        _beamMesh.vertices = _beamVertices;
        _beamMesh.uv = uvs;
        _beamMesh.RecalculateBounds();
    }

    private static Material BeamMaterial()
    {
        if (_beamMaterial != null) return _beamMaterial;

        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                     ?? Shader.Find("Universal Render Pipeline/Unlit");
        var material = new Material(shader) { name = "FlashlightBeam" };
        material.SetTexture("_BaseMap", BeamFade());
        var tint = LightColor * BeamBrightness;
        tint.a = 1f;
        material.SetColor("_BaseColor", tint);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 2f);
        material.SetFloat("_SrcBlend", (float)BlendMode.One);
        material.SetFloat("_DstBlend", (float)BlendMode.One);
        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_Cull", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = 3000;
        _beamMaterial = material;
        return material;
    }

    /// <summary>The middle of layer l's column in the fade texture, where bilinear filtering reads it exactly.</summary>
    private static float LayerColumn(int l)
    {
        return (l + 0.5f) / BeamLayers.Length;
    }

    /// <summary>
    /// Brightness along the beam, one column per layer: full at the lens, falling off smoothly to
    /// nothing at the far end, scaled by the layer's brightness.
    /// </summary>
    private static Texture2D BeamFade()
    {
        if (_beamFade != null) return _beamFade;

        const int height = 128;
        var texture = new Texture2D(BeamLayers.Length, height, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            name = "FlashlightBeamFade",
        };
        for (int y = 0; y < height; y++)
        {
            float t = (float)y / (height - 1);
            // A short ramp in from the lens hides the cone's narrow start; then a long falloff.
            float rampIn = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.03f));
            float falloff = Mathf.Pow(1f - t, 2.2f);
            for (int x = 0; x < BeamLayers.Length; x++)
            {
                float value = rampIn * falloff * BeamLayers[x].Brightness;
                texture.SetPixel(x, y, new Color(value, value, value, value));
            }
        }

        texture.Apply();
        _beamFade = texture;
        return texture;
    }

    /// <summary>Plugin disable: frees the shared beam material and texture.</summary>
    public static void TeardownShared()
    {
        if (_beamMaterial != null) Object.Destroy(_beamMaterial);
        if (_beamFade != null) Object.Destroy(_beamFade);
        _beamMaterial = null;
        _beamFade = null;
        _beamMask = 0;
    }
}
