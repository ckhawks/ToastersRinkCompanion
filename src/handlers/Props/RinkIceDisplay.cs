using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The ice of a rink of another size (<see cref="RinkSize"/>): the level's own two sheets get the plan's
/// shape and floor, and the hangar's floor is laid round it, so nothing is left under a dip or outside the
/// boards.
///
/// The sheets stay the same objects with the same materials, so an ice texture put on them (Reskin Loader
/// does) goes along. Such a texture has the lines of the usual rink painted in it, so it is fitted to where
/// this rink's goal and blue lines are, and our own lines are left out while there is one.
/// </summary>
public static class RinkIceDisplay
{
    private const float FlatStep = 1f;
    private const float UnevenStep = 0.4f;
    private const float FloorStep = 1f;
    private const float FloorHeight = -0.01f;

    // White ice hides its own shape, so uneven ice is tinted by its height, with a line every so often.
    private const float TintHeight = 0.004f;
    private const int TintQueue = 2950;
    private const int TintPixelsPerMeter = 18;
    private const float ContourEvery = 0.2f;
    private const float ContourWidth = 0.09f;
    private static readonly Color LowTint = new(0.25f, 0.55f, 0.95f, 0.38f);
    private static readonly Color HighTint = new(1f, 0.66f, 0.22f, 0.32f);
    private static readonly Color ContourTint = new(0.10f, 0.30f, 0.60f, 0.42f);

    private static readonly string[] Sheets =
    {
        "Ice Bottom",
        "Ice Top",
    };

    private static readonly List<(MeshFilter filter, Mesh usual)> _swapped = new();
    private static readonly List<Object> _made = new();
    private static readonly List<GameObject> _switchedOff = new();
    private static Renderer _hangarFloor;
    private static GameObject _floor;
    private static GameObject _watcher;
    private static GameObject _tint;

    public static void Show(RinkPlan plan, Transform level, Transform rink, Renderer lines)
    {
        Clear();
        HalfpipeShape shape = plan.Shape();
        MeshFilter[] filters = rink.GetComponentsInChildren<MeshFilter>(true);
        foreach (string name in Sheets)
        {
            MeshFilter sheet = filters.FirstOrDefault(f => f.name == name);
            Mesh usual = sheet != null ? sheet.sharedMesh : null;
            if (usual == null || !usual.isReadable)
            {
                Plugin.LogError($"Rink size: the level's {name} can't be reshaped; it stays as it is.");
                continue;
            }
            Mesh mesh = BuildSheet(plan, shape, sheet.transform, usual);
            _made.Add(mesh);
            _swapped.Add((sheet, usual));
            sheet.sharedMesh = mesh;
        }

        if (plan.HasFloor()) TintIce(plan, shape, filters);
        LayHangarFloor(shape, level);
        SwitchOffPaint(plan, rink, lines);
    }

    public static void Clear()
    {
        foreach (var (filter, usual) in _swapped)
            if (filter != null) filter.sharedMesh = usual;
        _swapped.Clear();
        if (_watcher != null) Object.Destroy(_watcher);
        _watcher = null;
        if (_tint != null) Object.Destroy(_tint);
        _tint = null;
        if (_floor != null) Object.Destroy(_floor);
        _floor = null;
        if (_hangarFloor != null) _hangarFloor.enabled = true;
        _hangarFloor = null;
        foreach (Object made in _made)
            if (made != null) Object.Destroy(made);
        _made.Clear();
        // After the sheets: the game paints its lines onto whatever ice it finds.
        foreach (GameObject paint in _switchedOff)
            if (paint != null) paint.SetActive(true);
        _switchedOff.Clear();
    }

    private static Mesh BuildSheet(RinkPlan plan, HalfpipeShape shape, Transform sheet, Mesh usual)
    {
        Vector3[] usualVertices = usual.vertices;
        var usualAt = usualVertices.Select(v => sheet.TransformPoint(v)).ToArray();
        float height = usualAt.Length > 0 ? usualAt[0].y : 0f;
        Fit texture = Fit.Of(usualAt, usual.uv);
        Fit lightmap = Fit.Of(usualAt, usual.uv2);

        var (vertices, triangles) = RinkFloor.Grid(shape, plan.halfX, plan.halfZ, plan.HasFloor() ? UnevenStep : FlatStep, RinkFloor.Part.Ice);
        var normals = new List<Vector3>(vertices.Count);
        var tangents = new List<Vector4>(vertices.Count);
        var uvs = new List<Vector2>(vertices.Count);
        var lightmapUvs = new List<Vector2>(vertices.Count);
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector3 at = vertices[i];
            Vector3 up = plan.HasFloor() ? RinkFloor.NormalAt(shape, at.x, at.z) : Vector3.up;
            Vector3 side = sheet.InverseTransformDirection(Vector3.Cross(up, Vector3.forward).normalized);
            uvs.Add(texture.At(OnUsualRink(plan, at)));
            lightmapUvs.Add(lightmap.At(at));
            normals.Add(sheet.InverseTransformDirection(up));
            tangents.Add(new Vector4(side.x, side.y, side.z, -1f));
            vertices[i] = sheet.InverseTransformPoint(at + Vector3.up * height);
        }

        var mesh = new Mesh { name = usual.name };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTangents(tangents);
        mesh.SetUVs(0, uvs);
        if (lightmap.Known) mesh.SetUVs(1, lightmapUvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void TintIce(RinkPlan plan, HalfpipeShape shape, MeshFilter[] filters)
    {
        // Its clear sheet is the one see-through ice material there is to copy.
        Renderer clear = filters.FirstOrDefault(f => f.name == "Ice Top")?.GetComponent<Renderer>();
        if (clear == null) return;

        var (vertices, triangles) = RinkFloor.Grid(shape, plan.halfX, plan.halfZ, UnevenStep, RinkFloor.Part.Ice);
        var mesh = new Mesh { name = "Ice Tint" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, vertices.Select(v => new Vector2(0.5f + v.x / (2f * plan.halfX), 0.5f + v.z / (2f * plan.halfZ))).ToList());
        mesh.SetNormals(vertices.Select(v => RinkFloor.NormalAt(shape, v.x, v.z)).ToList());
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        _made.Add(mesh);

        Texture2D texture = PaintTint(plan, shape);
        _made.Add(texture);
        var material = new Material(clear.sharedMaterial)
        {
            name = "Ice Tint",
            color = Color.white,
            mainTexture = texture,
            mainTextureScale = Vector2.one,
            mainTextureOffset = Vector2.zero,
            renderQueue = TintQueue,
        };
        material.SetFloat("_Smoothness", 0f);
        _made.Add(material);

        _tint = new GameObject("Ice Tint");
        _tint.transform.position = Vector3.up * TintHeight;
        _tint.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = _tint.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static Texture2D PaintTint(RinkPlan plan, HalfpipeShape shape)
    {
        int width = Mathf.CeilToInt(2f * plan.halfX * TintPixelsPerMeter);
        int length = Mathf.CeilToInt(2f * plan.halfZ * TintPixelsPerMeter);
        var heights = new float[width * length];
        for (int row = 0; row < length; row++)
            for (int column = 0; column < width; column++)
                heights[row * width + column] = shape.FloorAt((column + 0.5f) / TintPixelsPerMeter - plan.halfX, (row + 0.5f) / TintPixelsPerMeter - plan.halfZ);

        var pixels = new Color[heights.Length];
        for (int row = 0; row < length; row++)
        {
            for (int column = 0; column < width; column++)
            {
                int i = row * width + column;
                float height = heights[i];
                Color tint = height > 0f ? HighTint : LowTint;
                tint.a *= Mathf.Clamp01(Mathf.Abs(height) / plan.floorHeight);

                // Lines of one width whatever the slope; none where it is as good as flat.
                float slopeX = heights[row * width + Mathf.Min(column + 1, width - 1)] - heights[row * width + Mathf.Max(column - 1, 0)];
                float slopeZ = heights[Mathf.Min(row + 1, length - 1) * width + column] - heights[Mathf.Max(row - 1, 0) * width + column];
                float slope = new Vector2(slopeX, slopeZ).magnitude * TintPixelsPerMeter / 2f;
                float fromLine = Mathf.Abs(height / ContourEvery - Mathf.Floor(height / ContourEvery) - 0.5f) * ContourEvery;
                if (slope > 0.02f) tint = Color.Lerp(tint, ContourTint, 1f - Mathf.InverseLerp(ContourWidth / 2f, ContourWidth, fromLine / slope));
                pixels[i] = tint;
            }
        }

        var texture = new Texture2D(width, length, TextureFormat.RGBA32, true)
        {
            name = "Ice Tint",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 8,
        };
        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }

    /// <summary>
    /// Where a point would be on the usual rink: as far across, and as far between center ice, the blue line,
    /// the goal line and the end.
    /// </summary>
    private static Vector3 OnUsualRink(RinkPlan plan, Vector3 at)
    {
        RinkPlan usual = RinkPlan.Full;
        float up = Mathf.Abs(at.z);
        float z;
        if (up < plan.blueLineZ) z = Mathf.Lerp(0f, usual.blueLineZ, up / plan.blueLineZ);
        else if (up < plan.goalLineZ) z = Mathf.Lerp(usual.blueLineZ, usual.goalLineZ, Mathf.InverseLerp(plan.blueLineZ, plan.goalLineZ, up));
        else z = Mathf.Lerp(usual.goalLineZ, usual.halfZ, Mathf.InverseLerp(plan.goalLineZ, plan.halfZ, up));
        return new Vector3(at.x / plan.ScaleX(), 0f, Mathf.Sign(at.z) * z);
    }

    /// <summary>The hangar's floor again, with a hole where the rink is.</summary>
    private static void LayHangarFloor(HalfpipeShape shape, Transform level)
    {
        Renderer usual = level.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name == "Floor" && r.enabled);
        if (usual == null)
        {
            Plugin.LogError("Rink size: the hangar has no floor to cut; dips in the ice may be covered by it.");
            return;
        }

        Bounds bounds = usual.bounds;
        var (vertices, triangles) = RinkFloor.Grid(shape, bounds.extents.x, bounds.extents.z, FloorStep, RinkFloor.Part.Outside);
        var filter = usual.GetComponent<MeshFilter>();
        Mesh source = filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable && !usual.isPartOfStaticBatch ? filter.sharedMesh : null;
        Vector3[] at = source != null ? source.vertices.Select(v => usual.transform.TransformPoint(v)).ToArray() : System.Array.Empty<Vector3>();
        Fit texture = Fit.Of(at, source != null ? source.uv : null);
        Fit lightmap = Fit.Of(at, source != null ? source.uv2 : null);

        var mesh = new Mesh { name = "Hangar Floor" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, vertices.Select(texture.At).ToList());
        if (lightmap.Known) mesh.SetUVs(1, vertices.Select(lightmap.At).ToList());
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        _made.Add(mesh);

        _floor = new GameObject("Hangar Floor") { layer = usual.gameObject.layer };
        _floor.transform.position = new Vector3(0f, FloorHeight, 0f);
        _floor.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = _floor.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = usual.sharedMaterials;
        renderer.shadowCastingMode = usual.shadowCastingMode;
        renderer.receiveShadows = usual.receiveShadows;
        if (lightmap.Known)
        {
            renderer.lightmapIndex = usual.lightmapIndex;
            renderer.lightmapScaleOffset = usual.lightmapScaleOffset;
        }

        _hangarFloor = usual;
        usual.enabled = false;
    }

    /// <summary>
    /// The game's own lines and logos are made for the usual ice, so they go. As objects, not renderers:
    /// Reskin Loader turns those renderers off itself while there is an ice texture, which is how we know.
    /// </summary>
    private static void SwitchOffPaint(RinkPlan plan, Transform rink, Renderer lines)
    {
        Renderer markings = null;
        foreach (MeshDecal decal in rink.GetComponentsInChildren<MeshDecal>(false))
        {
            if (decal.Target == null || !Sheets.Contains(decal.Target.name)) continue;
            if (decal.name == "Markings") markings = decal.GetComponent<Renderer>();
            decal.gameObject.SetActive(false);
            _switchedOff.Add(decal.gameObject);
        }
        if (markings == null || lines == null) return;

        _watcher = new GameObject("Rink Lines Watcher");
        var watcher = _watcher.AddComponent<LinesWatcher>();
        watcher.Markings = markings;
        watcher.Lines = lines;
    }

    /// <summary>Shows our lines only while the game's would be: a texture has its own.</summary>
    private class LinesWatcher : MonoBehaviour
    {
        public Renderer Markings;
        public Renderer Lines;

        private void Update()
        {
            if (Markings != null && Lines != null && Lines.enabled != Markings.enabled) Lines.enabled = Markings.enabled;
        }
    }

    /// <summary>How a flat mesh lays a texture on the ground, worked out from its corners.</summary>
    private readonly struct Fit
    {
        public readonly bool Known;
        private readonly Vector2 _middle;
        private readonly Vector2 _uvMiddle;
        private readonly Vector2 _perX;
        private readonly Vector2 _perZ;

        private Fit(Vector2 middle, Vector2 uvMiddle, Vector2 perX, Vector2 perZ)
        {
            Known = true;
            _middle = middle;
            _uvMiddle = uvMiddle;
            _perX = perX;
            _perZ = perZ;
        }

        public Vector2 At(Vector3 position)
        {
            // A guess, for a floor whose own layout can't be read: once a meter.
            if (!Known) return new Vector2(position.x, position.z);
            return _uvMiddle + _perX * (position.x - _middle.x) + _perZ * (position.z - _middle.y);
        }

        public static Fit Of(Vector3[] positions, Vector2[] uvs)
        {
            if (uvs == null || positions.Length < 3 || uvs.Length != positions.Length) return default;

            Vector2 middle = Vector2.zero;
            Vector2 uvMiddle = Vector2.zero;
            for (int i = 0; i < positions.Length; i++)
            {
                middle += new Vector2(positions[i].x, positions[i].z) / positions.Length;
                uvMiddle += uvs[i] / positions.Length;
            }

            // Least squares.
            float xx = 0f;
            float xz = 0f;
            float zz = 0f;
            Vector2 xUv = Vector2.zero;
            Vector2 zUv = Vector2.zero;
            for (int i = 0; i < positions.Length; i++)
            {
                float x = positions[i].x - middle.x;
                float z = positions[i].z - middle.y;
                Vector2 uv = uvs[i] - uvMiddle;
                xx += x * x;
                xz += x * z;
                zz += z * z;
                xUv += uv * x;
                zUv += uv * z;
            }
            float determinant = xx * zz - xz * xz;
            if (Mathf.Abs(determinant) < 0.001f) return default;
            return new Fit(middle, uvMiddle, (xUv * zz - zUv * xz) / determinant, (zUv * xx - xUv * xz) / determinant);
        }
    }
}
