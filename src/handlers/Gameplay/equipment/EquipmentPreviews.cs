using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// Live renders of the wheel's items. Each item gets a station far below the map: a copy of the model,
/// a point light, and a camera drawing into a small texture the wheel shows. One more camera draws
/// the hovered item large for the wheel's middle.
///
/// The stick is a copy of the local player's own stick renderers with their current materials, so
/// skins, tapes and reskins come along (put away, the stick only has its renderers turned off).
/// Stations sit far apart with short camera ranges, so no camera sees another station or the map.
/// </summary>
public sealed class EquipmentPreviews : IDisposable
{
    private const float FieldOfView = 26f;
    private static readonly Vector3 Origin = new(0f, -5000f, 0f);
    private const float Spacing = 25f;
    /// <summary>Hovered items swing this far either way about the vertical, in degrees.</summary>
    private const float SwingDegrees = 26f;

    private sealed class Station
    {
        public GameObject Root;
        public Transform Pivot;
        public Vector3 Size;
        public float Zoom;
        public Camera Camera;
        public RenderTexture Texture;
    }

    private readonly List<Station> _stations = new();
    private readonly Camera _middleCamera;
    private readonly RenderTexture _middleTexture;
    private readonly Vector2Int _slotSize;
    private readonly Vector2Int _middleSize;

    public Texture MiddleTexture => _middleTexture;

    public EquipmentPreviews(IReadOnlyList<string> items, Vector2Int slotSize, Vector2Int middleSize)
    {
        _slotSize = slotSize;
        _middleSize = middleSize;
        for (int i = 0; i < items.Count; i++)
        {
            Station station = null;
            try
            {
                station = BuildStation(items[i], Origin + new Vector3(i * Spacing, 0f, 0f));
            }
            catch (Exception e)
            {
                Plugin.LogError($"Equipment preview for {items[i]} failed: {e.Message}");
            }
            _stations.Add(station);
        }

        _middleTexture = NewTexture(middleSize);
        // Stays enabled: one that starts disabled and is switched on later drew nothing on the bench.
        // With nothing hovered it points at empty space below the stations.
        _middleCamera = NewCamera("TRC_WheelPreview_Middle", _middleTexture);
        _middleCamera.transform.position = Origin + Vector3.down * 50f;
    }

    /// <summary>Slot i's texture, or null when it has no render (empty hands, or the model failed).</summary>
    public Texture SlotTexture(int i) => i >= 0 && i < _stations.Count ? _stations[i]?.Texture : null;

    public bool HasRender(int i) => SlotTexture(i) != null;

    /// <summary>Swings the hovered item and points the middle camera at it. Call every frame.</summary>
    public void Update(int hovered, float time)
    {
        float swing = Mathf.Sin(time * 2.4f) * SwingDegrees;
        for (int i = 0; i < _stations.Count; i++)
        {
            var s = _stations[i];
            if (s == null) continue;
            s.Pivot.localRotation = Quaternion.Euler(0f, i == hovered ? swing : 0f, 0f);
        }

        var target = hovered >= 0 && hovered < _stations.Count ? _stations[hovered] : null;
        if (target != null) Aim(_middleCamera, target, _middleSize);
        else _middleCamera.transform.position = Origin + Vector3.down * 50f;
    }

    public void Dispose()
    {
        foreach (var s in _stations)
        {
            if (s == null) continue;
            if (s.Root != null) Object.Destroy(s.Root);
            if (s.Texture != null) s.Texture.Release();
            if (s.Texture != null) Object.Destroy(s.Texture);
        }
        _stations.Clear();
        if (_middleCamera != null) Object.Destroy(_middleCamera.gameObject);
        if (_middleTexture != null)
        {
            _middleTexture.Release();
            Object.Destroy(_middleTexture);
        }
    }

    // ------------------------------------------------------------------ stations

    private Station BuildStation(string item, Vector3 at)
    {
        var model = BuildModel(item, out float zoom);
        if (model == null) return null;
        Strip(model);

        var root = new GameObject($"TRC_WheelPreview_{item}");
        root.transform.position = at;
        var pivot = new GameObject("Pivot").transform;
        pivot.SetParent(root.transform, false);
        var content = new GameObject("Content").transform;
        content.SetParent(pivot, false);
        model.transform.SetParent(content, false);

        content.localRotation = Pose(item, model);
        var bounds = Bounds(model);
        content.position -= bounds.center - pivot.position;
        bounds = Bounds(model);

        var station = new Station
        {
            Root = root,
            Pivot = pivot,
            Size = bounds.size,
            Zoom = zoom,
            Texture = NewTexture(_slotSize),
        };
        station.Camera = NewCamera("Camera", station.Texture);
        station.Camera.transform.SetParent(root.transform, true);
        Aim(station.Camera, station, _slotSize);

        // Up, right and in front of the item, toward the camera.
        float dist = Vector3.Distance(station.Camera.transform.position, pivot.position);
        var light = new GameObject("Light").AddComponent<Light>();
        light.transform.SetParent(root.transform, false);
        light.transform.localPosition = new Vector3(0.5f, 0.8f, -0.9f) * dist;
        light.type = LightType.Point;
        light.range = dist * 4f;
        light.intensity = 2.5f;
        light.shadows = LightShadows.None;
        return station;
    }

    private static GameObject BuildModel(string item, out float zoom)
    {
        zoom = 1f;
        switch (item)
        {
            case Equipment.Stick:
                zoom = 1.3f;
                return CloneLocalStick();
            case Equipment.Flashlight:
                return FlashlightModel.Build(out _, out _);
            case Equipment.Taser:
                return SecurityGearModels.Build(SecurityGearModels.TaserFile, "Taser");
            case Equipment.Cuffs:
                return SecurityGearModels.Build(SecurityGearModels.CuffsFile, "Cuffs");
            default:
                return null;
        }
    }

    /// <summary>A copy of the local player's stick mesh renderers, keeping their materials.</summary>
    private static GameObject CloneLocalStick()
    {
        var stick = PlayerRegistry.LocalPlayer != null ? PlayerRegistry.LocalPlayer.Stick : null;
        var mesh = stick != null ? stick.StickMesh : null;
        if (mesh == null) return null;

        var root = new GameObject("Stick");
        var toLocal = mesh.transform.worldToLocalMatrix;
        int copied = 0;
        foreach (var source in mesh.GetComponentsInChildren<MeshRenderer>(true))
        {
            var filter = source.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            var part = new GameObject(source.name);
            part.transform.SetParent(root.transform, false);
            var m = toLocal * source.transform.localToWorldMatrix;
            part.transform.localPosition = m.GetColumn(3);
            part.transform.localRotation = m.rotation;
            part.transform.localScale = m.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var r = part.AddComponent<MeshRenderer>();
            r.sharedMaterials = source.sharedMaterials;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            copied++;
        }
        if (copied > 0) return root;
        Object.Destroy(root);
        return null;
    }

    /// <summary>Drops everything but meshes and renderers from a copy: no colliders, lights or scripts.</summary>
    private static void Strip(GameObject model)
    {
        foreach (var c in model.GetComponentsInChildren<Component>(true))
        {
            if (c == null || c is Transform || c is MeshFilter || c is Renderer) continue;
            Object.Destroy(c);
        }
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            r.enabled = true;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        model.SetActive(true);
    }

    /// <summary>
    /// The turn that shows an item well, for a camera looking down +Z. Gear faces +Z, so it is turned
    /// side-on with the front to the right. The stick is laid out like the usual stick icon: shaft
    /// leaning up and left, blade at the bottom pointing right. Anything else lies along its longest axis.
    /// </summary>
    private static Quaternion Pose(string item, GameObject model)
    {
        switch (item)
        {
            case Equipment.Flashlight:
                return Quaternion.AngleAxis(18f, Vector3.forward) * Quaternion.Euler(0f, 90f, 0f);
            case Equipment.Taser:
                return Quaternion.AngleAxis(3f, Vector3.forward) * Quaternion.Euler(0f, 90f, 0f);
            case Equipment.Stick:
                return StickPose(model);
            default:
                return LongestAlongX(model);
        }
    }

    private static Quaternion StickPose(GameObject model)
    {
        var b = PartBounds(model, out var smallParts);
        // Readable meshes give every vertex. Shipped meshes usually aren't readable; then the tapes'
        // boxes stand in: the blade tape sits wide across the blade end, the shaft tape thin on the shaft.
        var points = Vertices(model);
        if (points.Count < 8) points = smallParts;
        if (points.Count < 8) return Quaternion.identity;

        int along = Longest(b.size);
        float lo = b.min[along], len = b.size[along];
        // The blade end spreads wider across the shaft than the handle end.
        var low = new List<Vector3>();
        var high = new List<Vector3>();
        foreach (var p in points)
        {
            float t = (p[along] - lo) / Mathf.Max(len, 1e-5f);
            if (t < 0.15f) low.Add(p);
            else if (t > 0.85f) high.Add(p);
        }
        bool bladeLow = Spread(low, along) >= Spread(high, along);
        var bladeEnd = bladeLow ? low : high;
        var handleEnd = bladeLow ? high : low;

        var shaft = Vector3.zero;
        shaft[along] = bladeLow ? 1f : -1f;

        int across = -1;
        float best = -1f;
        for (int a = 0; a < 3; a++)
        {
            if (a == along) continue;
            float s = Extent(bladeEnd, a);
            if (s > best)
            {
                best = s;
                across = a;
            }
        }
        var blade = Vector3.zero;
        blade[across] = Mean(bladeEnd, across) >= Mean(handleEnd, across) ? 1f : -1f;

        const float lean = 35f * Mathf.Deg2Rad;
        var up = new Vector3(-Mathf.Sin(lean), Mathf.Cos(lean), 0f);
        var right = new Vector3(Mathf.Cos(lean), Mathf.Sin(lean), 0f);
        var from = Quaternion.LookRotation(Vector3.Cross(shaft, blade), shaft);
        var to = Quaternion.LookRotation(Vector3.Cross(up, right), up);
        return to * Quaternion.Inverse(from);
    }

    private static Quaternion LongestAlongX(GameObject model)
    {
        var size = Bounds(model).size;
        int longest = Longest(size);
        int shortest = 0;
        for (int a = 1; a < 3; a++)
            if (size[a] < size[shortest]) shortest = a;
        int middle = 3 - longest - shortest;
        var depth = Vector3.zero;
        depth[shortest] = 1f;
        var upAxis = Vector3.zero;
        upAxis[middle] = 1f;
        return Quaternion.Inverse(Quaternion.LookRotation(depth, upAxis));
    }

    // ------------------------------------------------------------------ cameras

    private static RenderTexture NewTexture(Vector2Int size)
    {
        var rt = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32)
        {
            antiAliasing = 4,
            name = "TRC_WheelPreview",
        };
        rt.Create();
        return rt;
    }

    private static Camera NewCamera(string name, RenderTexture target)
    {
        var cam = new GameObject(name).AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        cam.fieldOfView = FieldOfView;
        cam.nearClipPlane = 0.01f;
        cam.allowHDR = false;
        cam.allowMSAA = true;
        cam.targetTexture = target;
        cam.depth = -50;
        return cam;
    }

    /// <summary>Puts cam in front of the station so the item fills the frame.</summary>
    private static void Aim(Camera cam, Station s, Vector2Int frame)
    {
        float aspect = frame.x / (float)frame.y;
        float half = Mathf.Max(s.Size.y, s.Size.x / aspect) * 0.5f * 1.12f / s.Zoom;
        float dist = half / Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad) + s.Size.z * 0.5f;
        cam.transform.position = s.Pivot.position - Vector3.forward * dist;
        cam.transform.rotation = Quaternion.identity;
        cam.farClipPlane = dist + s.Size.magnitude + 1f;
    }

    // ------------------------------------------------------------------ geometry

    private static Bounds Bounds(GameObject model)
    {
        var renderers = model.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return new Bounds(model.transform.position, Vector3.one * 0.1f);
        var b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
        return b;
    }

    /// <summary>
    /// The model's box in its root's space from the meshes' own bounds (readable or not), and the
    /// corners and centres of every part but the biggest.
    /// </summary>
    private static Bounds PartBounds(GameObject model, out List<Vector3> smallParts)
    {
        smallParts = new List<Vector3>();
        var toRoot = model.transform.worldToLocalMatrix;
        var boxes = new List<(Vector3[] Corners, float Volume)>();
        var all = new Bounds();
        bool any = false;
        foreach (var f in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (f.sharedMesh == null) continue;
            var m = toRoot * f.transform.localToWorldMatrix;
            var lb = f.sharedMesh.bounds;
            var corners = new Vector3[9];
            int k = 0;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
                corners[k++] = m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, new Vector3(x, y, z)));
            corners[8] = m.MultiplyPoint3x4(lb.center);
            var box = new Bounds(corners[0], Vector3.zero);
            foreach (var c in corners)
            {
                box.Encapsulate(c);
                if (!any)
                {
                    all = new Bounds(c, Vector3.zero);
                    any = true;
                }
                all.Encapsulate(c);
            }
            boxes.Add((corners, box.size.x * box.size.y * box.size.z));
        }
        int biggest = 0;
        for (int i = 1; i < boxes.Count; i++)
            if (boxes[i].Volume > boxes[biggest].Volume) biggest = i;
        for (int i = 0; i < boxes.Count; i++)
            if (i != biggest) smallParts.AddRange(boxes[i].Corners);
        return all;
    }

    /// <summary>Every vertex of the model, in the model root's own space.</summary>
    private static List<Vector3> Vertices(GameObject model)
    {
        var list = new List<Vector3>();
        var toRoot = model.transform.worldToLocalMatrix;
        foreach (var f in model.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = f.sharedMesh;
            if (mesh == null || !mesh.isReadable) continue;
            var m = toRoot * f.transform.localToWorldMatrix;
            foreach (var v in mesh.vertices) list.Add(m.MultiplyPoint3x4(v));
        }
        return list;
    }

    private static int Longest(Vector3 size)
    {
        int a = 0;
        for (int i = 1; i < 3; i++)
            if (size[i] > size[a]) a = i;
        return a;
    }

    private static float Spread(List<Vector3> points, int skipAxis)
    {
        float total = 0f;
        for (int a = 0; a < 3; a++)
            if (a != skipAxis) total += Extent(points, a);
        return total;
    }

    private static float Extent(List<Vector3> points, int axis)
    {
        if (points.Count == 0) return 0f;
        float min = float.MaxValue, max = float.MinValue;
        foreach (var p in points)
        {
            min = Mathf.Min(min, p[axis]);
            max = Mathf.Max(max, p[axis]);
        }
        return max - min;
    }

    private static float Mean(List<Vector3> points, int axis)
    {
        if (points.Count == 0) return 0f;
        float sum = 0f;
        foreach (var p in points) sum += p[axis];
        return sum / points.Count;
    }
}
