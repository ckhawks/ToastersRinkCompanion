using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The hub's own minimap: a floor plan of the hall and its rooms in place of the rink, fitted into the
/// same box, with the players drawn on it by the vanilla minimap. The room you are in replaces HUB at
/// the top of the screen.
///
/// The plan is drawn when the hall is shown, from the map itself: every upward-facing triangle of the
/// walkable colliders (COL_Ice*, the portal bays the layout cloned included) plus the practice rink,
/// whose floor is the level's ice. Each pixel is coloured by the room it falls in, with a light line
/// along the walls and where rooms meet. The fills follow the minimap background opacity setting; the
/// lines are drawn over it at full strength. Rooms are boxes round named parts of the model, checked in order, so a small room
/// inside a bigger room's box still wins (see <see cref="BuildRooms"/>).
///
/// The vanilla minimap maps a world position to content-relative pixels through its Bounds; the plan
/// widens Bounds to the plan's aspect inside the minimap's box and centres it on the hub. For the red
/// team vanilla flips every position, which is the plan turned half a turn, so the plan turns too.
/// </summary>
public static class HubMinimap
{
    private const float PixelsPerMetre = 3f;
    private const int MaxTextureSide = 512;
    private const float Padding = 2f;
    private const float RoomInterval = 0.2f;
    // How far the walls and room edges are lifted from their room's colour towards white.
    private const float LineWhiten = 0.85f;

    private class Room
    {
        public string Label;
        public Rect Area; // x and z
        public Color Fill;
    }

    private static readonly List<Room> _rooms = new();
    private static Texture2D _plan; // the room fills
    private static Texture2D _lines; // the walls and room edges over them
    private static Rect _planArea; // world x and z the textures cover

    /// <summary>The room the local player is in, upper case; empty when none.</summary>
    public static string CurrentRoom { get; private set; } = "";

    public static bool Active => _plan != null;

    // ------------------------------------------------------------------ build

    public static void Attach(GameObject hall, List<PortalLayout.Spoke> spokes)
    {
        Detach();
        try
        {
            BuildRooms(hall, spokes);
            _plan = BuildPlan(hall, out _lines);
            if (_plan == null) return;
            hall.AddComponent<RoomTracker>();
            Plugin.Log($"HubMinimap: {_plan.width}x{_plan.height} plan over x {_planArea.xMin:0}..{_planArea.xMax:0}, z {_planArea.yMin:0}..{_planArea.yMax:0}; rooms: "
                + string.Join("; ", _rooms.Select(r => $"{r.Label} x {r.Area.xMin:0}..{r.Area.xMax:0} z {r.Area.yMin:0}..{r.Area.yMax:0}")));
        }
        catch (Exception e)
        {
            Plugin.LogError($"HubMinimap: {e}");
            Detach();
        }
    }

    public static void Detach()
    {
        RestoreMinimap();
        _failed = false;
        if (_plan != null) UnityEngine.Object.Destroy(_plan);
        _plan = null;
        if (_lines != null) UnityEngine.Object.Destroy(_lines);
        _lines = null;
        _rooms.Clear();
        if (CurrentRoom.Length > 0)
        {
            CurrentRoom = "";
            HubHud.RefreshPhase();
        }
    }

    /// <summary>
    /// The model's rooms, most specific first. Each is the box round one named part (or, for a portal
    /// hall, round its spoke's colliders, which grow with the server list).
    /// </summary>
    private static void BuildRooms(GameObject hall, List<PortalLayout.Spoke> spokes)
    {
        var renderers = hall.GetComponentsInChildren<Renderer>(true);

        void Named(string label, Color fill, params string[] parts)
        {
            bool any = false;
            var box = new Rect();
            foreach (var renderer in renderers)
            {
                // A part ending in * is a prefix (the garden's meshes come in numbered bands).
                string n = renderer.gameObject.name;
                bool match = parts.Any(p => p.EndsWith("*") ? n.StartsWith(p.Substring(0, p.Length - 1), StringComparison.Ordinal) : p == n);
                if (!match || IsEmpty(renderer.bounds)) continue;
                var r = XZ(renderer.bounds);
                box = any ? Union(box, r) : r;
                any = true;
            }
            if (any) _rooms.Add(new Room { Label = label, Area = box, Fill = fill });
            else Plugin.Log($"HubMinimap: no {string.Join("/", parts)} in the map; no {label} room.");
        }

        Named("TOASTER'S OFFICE", new Color(0.86f, 0.74f, 0.72f), "Room_Office");
        Named("LISTENING ROOM", new Color(0.74f, 0.76f, 0.86f), "Room_Listening_Shell");
        // The hall before the portal halls, so a portal hall's box can never take it over.
        Named("PRACTICE RINK", new Color(0.95f, 0.97f, 1f), "Practice_Rink");
        Named("MAIN HALL", new Color(0.80f, 0.80f, 0.82f), "Wall_Corners");

        if (spokes != null)
        {
            foreach (var spoke in spokes)
            {
                if (spoke.Root == null) continue;
                // Only the hall's own mouth, bay and end colliders (COL_*Portal*, the cloned bays
                // included): something else under the spoke sits at the world origin, in the main hall,
                // and stretched every portal hall's box over it.
                bool any = false;
                var box = new Rect();
                foreach (var collider in spoke.Root.GetComponentsInChildren<Collider>(false))
                {
                    string name = collider.gameObject.name;
                    if (!name.StartsWith("COL_", StringComparison.Ordinal) || name.IndexOf("Portal", StringComparison.Ordinal) < 0) continue;
                    if (IsEmpty(collider.bounds)) continue;
                    var r = XZ(collider.bounds);
                    box = any ? Union(box, r) : r;
                    any = true;
                }
                if (!any) continue;
                var tint = Color.Lerp(PortalDecor.HallColor(spoke.Hall), Color.white, 0.35f);
                _rooms.Add(new Room { Label = HallLabel(spoke), Area = box, Fill = tint });
            }
        }

        Named("PORTAL HUB", new Color(0.76f, 0.86f, 0.80f), "Room_Portal_Atrium", "Room_Portal_Vestibule");
        Named("FISHING GARDEN", new Color(0.70f, 0.84f, 0.86f), "Room_Fishing_Ground_*");
        Named("CASINO", new Color(0.88f, 0.72f, 0.70f), "Room_Casino_Shell");
        // Before the concourse: the concourse's box (its west gallery) reaches back alongside the promenade.
        Named("PROMENADE", new Color(0.82f, 0.80f, 0.76f), "Room_Promenade");
        Named("CONCOURSE", new Color(0.84f, 0.80f, 0.74f), "Room_Concourse");
    }

    private static string HallLabel(PortalLayout.Spoke spoke)
    {
        switch (spoke.Hall)
        {
            case "NA": return "PORTALS: NORTH AMERICA";
            case "EU": return "PORTALS: EUROPE";
            case "INTL": return "PORTALS: INTERNATIONAL";
            default: return "PORTALS";
        }
    }

    private static Texture2D BuildPlan(GameObject hall, out Texture2D lines)
    {
        lines = null;
        var triangles = new List<(Vector2 a, Vector2 b, Vector2 c)>();
        foreach (var collider in hall.GetComponentsInChildren<MeshCollider>(false))
        {
            if (!collider.enabled || !collider.gameObject.name.StartsWith("COL_Ice", StringComparison.OrdinalIgnoreCase)) continue;
            var mesh = collider.sharedMesh;
            if (mesh == null) continue;
            if (!mesh.isReadable)
            {
                Plugin.Log($"HubMinimap: {collider.gameObject.name}'s mesh is not readable; left off the plan.");
                continue;
            }
            var matrix = collider.transform.localToWorldMatrix;
            var vertices = mesh.vertices;
            var indices = mesh.triangles;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector3 a = matrix.MultiplyPoint3x4(vertices[indices[i]]);
                Vector3 b = matrix.MultiplyPoint3x4(vertices[indices[i + 1]]);
                Vector3 c = matrix.MultiplyPoint3x4(vertices[indices[i + 2]]);
                var normal = Vector3.Cross(b - a, c - a);
                if (normal.sqrMagnitude < 1e-8f || Mathf.Abs(normal.normalized.y) < 0.5f) continue;
                triangles.Add((new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z)));
            }
        }

        // Box floors: PortalLayout merges each portal hall's bay floors into one BoxCollider and turns the
        // bays' mesh colliders off, so the halls only show through these.
        foreach (var box in hall.GetComponentsInChildren<BoxCollider>(false))
        {
            if (!box.enabled || !box.gameObject.name.StartsWith("COL_Ice", StringComparison.OrdinalIgnoreCase)) continue;
            var r = XZ(box.bounds);
            if (r.width < 0.01f || r.height < 0.01f) continue;
            triangles.Add((new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax)));
            triangles.Add((new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax)));
        }

        // The practice rink's floor is the level's ice, not a hub collider.
        var rink = _rooms.FirstOrDefault(r => r.Label == "PRACTICE RINK");
        if (rink != null)
        {
            var r = rink.Area;
            triangles.Add((new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax)));
            triangles.Add((new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax)));
        }

        if (triangles.Count == 0)
        {
            Plugin.Log("HubMinimap: no walkable floor in the map; keeping the rink minimap.");
            return null;
        }

        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var (a, b, c) in triangles)
        {
            foreach (var p in new[] { a, b, c })
            {
                minX = Mathf.Min(minX, p.x);
                maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.y);
                maxZ = Mathf.Max(maxZ, p.y);
            }
        }
        _planArea = Rect.MinMaxRect(minX - Padding, minZ - Padding, maxX + Padding, maxZ + Padding);

        float ppm = Mathf.Min(PixelsPerMetre, MaxTextureSide / Mathf.Max(_planArea.width, _planArea.height));
        int w = Mathf.Max(1, Mathf.CeilToInt(_planArea.width * ppm));
        int h = Mathf.Max(1, Mathf.CeilToInt(_planArea.height * ppm));

        // Texture column 0 is world +x's far end and row 0 (the bottom) is world +z's, which matches how
        // the vanilla minimap places the blue team's view: +x to the left, +z down.
        Vector2 ToPixel(Vector2 world) => new((_planArea.xMax - world.x) * ppm, (_planArea.yMax - world.y) * ppm);

        var floor = new bool[w * h];
        foreach (var (wa, wb, wc) in triangles)
        {
            Vector2 a = ToPixel(wa), b = ToPixel(wb), c = ToPixel(wc);
            float area = Edge(a, b, c);
            if (Mathf.Abs(area) < 1e-6f) continue;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
            int x1 = Mathf.Min(w - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
            int y1 = Mathf.Min(h - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    float e0 = Edge(b, c, p), e1 = Edge(c, a, p), e2 = Edge(a, b, p);
                    bool inside = area > 0 ? e0 >= 0 && e1 >= 0 && e2 >= 0 : e0 <= 0 && e1 <= 0 && e2 <= 0;
                    if (inside) floor[y * w + x] = true;
                }
            }
        }

        // Room per pixel: -1 off the floor, _rooms.Count for floor outside every room.
        var room = new int[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (!floor[i])
                {
                    room[i] = -1;
                    continue;
                }
                var world = new Vector2(_planArea.xMax - (x + 0.5f) / ppm, _planArea.yMax - (y + 0.5f) / ppm);
                int index = RoomIndexAt(world);
                room[i] = index < 0 ? _rooms.Count : index;
            }
        }

        // Two layers: the fills go under the background opacity setting like the rink art, the lines go
        // over it at full strength, so the plan stays readable however faint the player keeps the fill.
        var other = new Color(0.70f, 0.70f, 0.72f);
        var pixels = new Color32[w * h];
        var linePixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                int id = room[i];
                if (id < 0) continue;
                var fill = id < _rooms.Count ? _rooms[id].Fill : other;
                pixels[i] = fill;
                bool edge = Differs(room, w, h, x + 1, y, id) || Differs(room, w, h, x - 1, y, id)
                    || Differs(room, w, h, x, y + 1, id) || Differs(room, w, h, x, y - 1, id);
                if (edge) linePixels[i] = Color.Lerp(fill, Color.white, LineWhiten);
            }
        }

        lines = MakeTexture("HubMinimapLines", w, h, linePixels);
        return MakeTexture("HubMinimapPlan", w, h, pixels);
    }

    private static Texture2D MakeTexture(string name, int w, int h, Color32[] pixels)
    {
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = name,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

    private static bool Differs(int[] room, int w, int h, int x, int y, int id)
    {
        if (x < 0 || y < 0 || x >= w || y >= h) return true;
        return room[y * w + x] != id;
    }

    private static bool IsEmpty(Bounds b) => b.size.x < 0.01f && b.size.z < 0.01f;

    private static Rect XZ(Bounds b) => Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z);

    private static Rect Union(Rect a, Rect b) =>
        Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

    private static int RoomIndexAt(Vector2 xz)
    {
        for (int i = 0; i < _rooms.Count; i++)
            if (_rooms[i].Area.Contains(xz)) return i;
        return -1;
    }

    // ------------------------------------------------------------------ room label

    /// <summary>Which room the local player stands in, a few times a second; the label follows.</summary>
    private class RoomTracker : MonoBehaviour
    {
        private float _next;

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + RoomInterval;

            var player = PlayerRegistry.LocalPlayer;
            if (!player || !player.PlayerBody) return;
            var p = player.PlayerBody.transform.position;
            int index = RoomIndexAt(new Vector2(p.x, p.z));
            // Between rooms (outside every box), keep the last name rather than flicker.
            if (index < 0) return;
            string label = _rooms[index].Label;
            if (label == CurrentRoom) return;
            CurrentRoom = label;
            HubHud.RefreshPhase();
        }
    }

    // ------------------------------------------------------------------ minimap

    private static readonly FieldInfo BackgroundField = AccessTools.Field(typeof(UIMinimap), "background");
    private static readonly FieldInfo ForegroundField = AccessTools.Field(typeof(UIMinimap), "foreground");
    private static readonly FieldInfo ContentField = AccessTools.Field(typeof(UIMinimap), "content");

    private class Saved
    {
        public UIMinimap Minimap;
        public Bounds Bounds;
        public VisualElement Background;
        public StyleBackground BackgroundImage;
        public StyleColor BackgroundColor;
        public VisualElement Foreground;
        public StyleBackground ForegroundImage;
        public StyleColor ForegroundColor;
        public readonly List<(VisualElement element, StyleEnum<DisplayStyle> display)> Hidden = new();
        public VisualElement Plan;
        public VisualElement Lines;
    }

    private static Saved _saved;
    // Set when the swap throws, so a broken minimap is left vanilla rather than retried every frame.
    private static bool _failed;

    /// <summary>Swaps the rink art for the plan, the first time the minimap updates while it's needed.</summary>
    private static void ApplyMinimap(UIMinimap minimap)
    {
        RestoreMinimap();
        var background = BackgroundField?.GetValue(minimap) as VisualElement;
        var foreground = ForegroundField?.GetValue(minimap) as VisualElement;
        if (background == null) return;

        var saved = new Saved
        {
            Minimap = minimap,
            Bounds = minimap.Bounds,
            Background = background,
            BackgroundImage = background.style.backgroundImage,
            BackgroundColor = background.style.backgroundColor,
            Foreground = foreground,
        };

        // The fills go inside the background, so the background opacity setting dims them as it does the
        // rink art, and the lines inside the foreground (where the rink's lines were), which that setting
        // leaves alone. Anything that turns the minimap's layers (TRL's rotation) carries both. The rink
        // art itself goes.
        ClearLayer(background, saved);
        saved.Plan = AddImage(background, "HubMinimapPlan", _plan);
        if (foreground != null)
        {
            saved.ForegroundImage = foreground.style.backgroundImage;
            saved.ForegroundColor = foreground.style.backgroundColor;
            ClearLayer(foreground, saved);
        }
        saved.Lines = AddImage(foreground ?? background, "HubMinimapLines", _lines);

        _saved = saved;
    }

    private static void ClearLayer(VisualElement layer, Saved saved)
    {
        layer.style.backgroundImage = new StyleBackground(StyleKeyword.None);
        layer.style.backgroundColor = new StyleColor(Color.clear);
        foreach (var child in layer.Children().ToList())
        {
            saved.Hidden.Add((child, child.style.display));
            child.style.display = DisplayStyle.None;
        }
    }

    private static VisualElement AddImage(VisualElement layer, string name, Texture2D texture)
    {
        var image = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
        image.style.position = Position.Absolute;
        image.style.backgroundImage = new StyleBackground(texture);
        layer.Add(image);
        return image;
    }

    private static void RestoreMinimap()
    {
        var saved = _saved;
        _saved = null;
        if (saved == null) return;
        try
        {
            saved.Plan?.RemoveFromHierarchy();
            saved.Lines?.RemoveFromHierarchy();
            if (saved.Background != null)
            {
                saved.Background.style.backgroundImage = saved.BackgroundImage;
                saved.Background.style.backgroundColor = saved.BackgroundColor;
            }
            if (saved.Foreground != null)
            {
                saved.Foreground.style.backgroundImage = saved.ForegroundImage;
                saved.Foreground.style.backgroundColor = saved.ForegroundColor;
            }
            foreach (var (element, display) in saved.Hidden)
                if (element != null) element.style.display = display;
            if (saved.Minimap != null) saved.Minimap.Bounds = saved.Bounds;
        }
        catch (Exception e)
        {
            Plugin.LogError($"HubMinimap restore: {e.Message}");
        }
    }

    /// <summary>
    /// Fits the plan into the content box: one scale for both axes, so the plan keeps its shape, and the
    /// vanilla Bounds widened to match so the players land on it.
    /// </summary>
    private static void Fit(UIMinimap minimap)
    {
        var content = ContentField?.GetValue(minimap) as VisualElement;
        var saved = _saved;
        if (content == null || saved?.Plan == null) return;

        float cw = content.resolvedStyle.width;
        float ch = content.resolvedStyle.height;
        if (float.IsNaN(cw) || float.IsNaN(ch) || cw <= 0f || ch <= 0f) return;

        float scale = Mathf.Min(cw / _planArea.width, ch / _planArea.height);
        var centre = _planArea.center;
        var team = PlayerRegistry.LocalPlayer ? PlayerRegistry.LocalPlayer.Team : PlayerTeam.None;
        bool blue = team == PlayerTeam.Blue;

        // Vanilla: offset = size * (position + Bounds.center) / Bounds.size, the position negated for
        // anyone not on blue. Centring the hub means Bounds.center is minus its centre for blue, plus it
        // otherwise.
        var c = blue ? new Vector3(-centre.x, 0f, -centre.y) : new Vector3(centre.x, 0f, centre.y);
        minimap.Bounds = new Bounds(c, new Vector3(cw / scale, saved.Bounds.size.y, ch / scale));

        float pw = _planArea.width * scale;
        float ph = _planArea.height * scale;
        Place(saved.Plan, content, cw, ch, pw, ph, blue);
        Place(saved.Lines, content, cw, ch, pw, ph, blue);
    }

    /// <summary>Centres a plan layer on the content box, in the space of the layer it sits in.</summary>
    private static void Place(VisualElement image, VisualElement content, float cw, float ch, float pw, float ph, bool blue)
    {
        if (image?.parent == null) return;
        // Content's corner, in the layer's space. The layers are normally siblings of one size.
        var layer = image.parent;
        Vector2 offset = Vector2.zero;
        if (content.parent == layer) offset = content.layout.position;
        else if (content.parent == layer.parent) offset = content.layout.position - layer.layout.position;

        image.style.left = offset.x + (cw - pw) / 2f;
        image.style.top = offset.y + (ch - ph) / 2f;
        image.style.width = pw;
        image.style.height = ph;
        image.style.rotate = new Rotate(blue ? 0f : 180f);
    }

    [HarmonyPatch(typeof(UIMinimap), "Update")]
    public static class UpdatePatch
    {
        [HarmonyPrefix]
        public static void Prefix(UIMinimap __instance)
        {
            try
            {
                if (Active && !_failed)
                {
                    if (_saved == null || _saved.Minimap != __instance) ApplyMinimap(__instance);
                    Fit(__instance);
                }
                else if (_saved != null)
                {
                    RestoreMinimap();
                }
            }
            catch (Exception e)
            {
                Plugin.LogError($"HubMinimap: {e.Message}");
                _failed = true;
                RestoreMinimap();
            }
        }
    }
}
