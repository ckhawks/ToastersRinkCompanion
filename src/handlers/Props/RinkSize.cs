using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// A rink of another size inside the usual one (rink_size, { plan }; no plan is the game's own rink).
/// Hides the level's boards, lines and board ads, draws them to the plan in the level's own materials,
/// and gives the ice (<see cref="RinkIceDisplay"/>), the board and ice colliders (<see cref="RinkBoards"/>)
/// and the minimap the same shape.
/// </summary>
public static class RinkSize
{
    public const string MessageType = "rink_size";

    // Where the boards' parts are, measured from the game's model: height, and how far out from the ice.
    private const float KickHeight = 0.3f;
    private const float WallHeight = 1.2f;
    private const float CapHeight = 1.23f;
    private const float GlassTop = 3.63f;
    private const float WallDepth = 0.06f;
    private const float PostHeight = 3.54f;
    private const float PostSpacing = 3.93f;
    private const float PostWidth = 0.06f;
    private const float PostFront = 0.037f;
    private const float PostBack = 0.075f;

    // Between the two sheets the game's ice is made of, where its own lines are.
    private const float LinesHeight = 0.015f;
    private const int LinesQueue = 2951;

    // Parts of the level's Rink that go.
    private static readonly string[] HiddenRinkParts =
    {
        "Barrier",
        "Board Advertisements",
    };

    [Serializable]
    public class Payload
    {
        public RinkPlan plan;
    }

    private static readonly List<Renderer> _hidden = new();
    private static readonly List<Object> _made = new();
    private static GameObject _root;
    private static RinkPlan _current;

    /// <summary>The rink in use.</summary>
    public static RinkPlan Plan => _current ?? RinkPlan.Full;

    public static bool Changed => _current != null;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<Payload>(MessageType, (_, payload) =>
        {
            Clear();
            if (payload.plan != null) Show(payload.plan);
            Halfpipe.OnRinkChanged();
            HubTravel.OnRinkChanged();
            PrefabSpawner.OnRinkChanged();
        });
    }

    private static void Show(RinkPlan plan)
    {
        _current = plan;
        if (!RinkBoards.Place(plan)) Plugin.LogError("Rink size: the level's board collider wasn't found.");
        RinkMinimap.Refresh();
        StandMemeBoard();

        var level = GameObject.Find("Level Default");
        var rink = level != null ? level.transform.Find("Rink") : null;
        if (rink == null)
        {
            Plugin.LogError("Rink size: no rink in the level; the new boards are invisible.");
            return;
        }

        _root = new GameObject("Resized Rink");
        Renderer[] renderers = rink.GetComponentsInChildren<Renderer>(true);
        BuildBoards(plan, renderers);
        Renderer lines = BuildLines(plan);
        RinkIceDisplay.Show(plan, level.transform, rink, lines);

        foreach (Renderer renderer in renderers)
        {
            if (!renderer.enabled || !IsHidden(renderer.transform, rink)) continue;
            renderer.enabled = false;
            _hidden.Add(renderer);
        }
    }

    private static void StandMemeBoard()
    {
        // A hub map has its own spot for it.
        if (HubMapDisplay.IsShown) return;
        Vector3 foot = RinkProps.AtSide(Plan, -1f, 0.1f, 0f, out Vector3 behindIt);
        MemePlacement.SetAtBoards(foot, -behindIt);
        MemeDisplay.ApplyPlacement();
    }

    private static bool IsHidden(Transform part, Transform rink)
    {
        for (var t = part; t != null && t != rink; t = t.parent)
            if (HiddenRinkParts.Any(p => t.name.StartsWith(p, StringComparison.Ordinal))) return true;
        return false;
    }

    public static void Clear()
    {
        _current = null;
        RinkBoards.Remove();
        RinkMinimap.Refresh();
        RinkIceDisplay.Clear();
        StandMemeBoard();
        if (_root != null) Object.Destroy(_root);
        _root = null;
        foreach (Object made in _made)
            if (made != null) Object.Destroy(made);
        _made.Clear();
        foreach (Renderer renderer in _hidden)
            if (renderer != null) renderer.enabled = true;
        _hidden.Clear();
    }

    // ------------------------------------------------------------------ boards

    private static void BuildBoards(RinkPlan plan, Renderer[] level)
    {
        HalfpipeShape shape = plan.Shape();
        foreach (var outline in shape.Outlines())
        {
            for (int i = 0; i < outline.Count; i++)
            {
                var (board, outward) = outline[i];
                board.y = shape.FloorAt(board.x, board.z);
                outline[i] = (board, outward);
            }
            BuildWall(level, outline);
            if (outline.Any(point => point.board.y > 0.01f)) AddSkirt(level, outline);
        }
    }

    private static void BuildWall(Renderer[] level, List<(Vector3 board, Vector3 outward)> outline)
    {
        // The first point again, to close the ring.
        outline.Add(outline[0]);

        // Each face of the cross-section: x is out from the ice, y is up. Going up faces the ice.
        void Ring(string part, float fromOut, float fromUp, float toOut, float toUp) =>
            AddRing(part, level, outline, new Vector2(fromOut, fromUp), new Vector2(toOut, toUp));

        Ring("Barrier Bottom", 0f, 0f, 0f, KickHeight);
        Ring("Barrier Bottom", WallDepth, KickHeight, WallDepth, 0f);
        Ring("Barrier", 0f, KickHeight, 0f, WallHeight);
        Ring("Barrier", WallDepth, WallHeight, WallDepth, KickHeight);
        Ring("Barrier Top", 0f, WallHeight, 0f, CapHeight);
        Ring("Barrier Top", 0f, CapHeight, WallDepth, CapHeight);
        Ring("Barrier Top", WallDepth, CapHeight, WallDepth, WallHeight);
        Ring("Barrier Glass", 0f, CapHeight, 0f, GlassTop);
        Ring("Barrier Glass", 0f, GlassTop, WallDepth, GlassTop);
        Ring("Barrier Glass", WallDepth, GlassTop, WallDepth, CapHeight);
        AddPosts(level, outline);
    }

    /// <summary>What boards on raised ice stand on, seen from outside. The ring is closed by now.</summary>
    private static void AddSkirt(Renderer[] level, List<(Vector3 board, Vector3 outward)> outline)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var (board, outward) in outline)
        {
            Vector3 foot = board + outward * WallDepth;
            vertices.Add(foot);
            vertices.Add(new Vector3(foot.x, Mathf.Min(board.y, 0f) - 0.02f, foot.z));
            normals.Add(outward);
            normals.Add(outward);
        }
        for (int v = 0; v + 3 < vertices.Count; v += 2) triangles.AddRange(new[] { v, v + 1, v + 2, v + 1, v + 3, v + 2 });
        AddPart("Barrier", level, vertices.ToArray(), normals.ToArray(), null, triangles);
    }

    /// <summary>One flat strip of the cross-section, all the way round.</summary>
    private static void AddRing(string part, Renderer[] level, List<(Vector3 board, Vector3 outward)> outline, Vector2 from, Vector2 to)
    {
        Vector2 along = (to - from).normalized;
        var vertices = new Vector3[outline.Count * 2];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        var triangles = new List<int>();
        float round = 0f;
        for (int i = 0; i < outline.Count; i++)
        {
            var (board, outward) = outline[i];
            if (i > 0) round += Vector3.Distance(outline[i - 1].board, board);
            int v = i * 2;
            vertices[v] = board + outward * from.x + Vector3.up * from.y;
            vertices[v + 1] = board + outward * to.x + Vector3.up * to.y;
            normals[v] = normals[v + 1] = Vector3.up * along.x - outward * along.y;
            uvs[v] = new Vector2(round, 0f);
            uvs[v + 1] = new Vector2(round, 1f);
            if (i < outline.Count - 1) triangles.AddRange(new[] { v, v + 1, v + 2, v + 1, v + 3, v + 2 });
        }
        AddPart(part, level, vertices, normals, uvs, triangles);
    }

    /// <summary>The posts between the panes of glass, evenly spaced.</summary>
    private static void AddPosts(Renderer[] level, List<(Vector3 board, Vector3 outward)> outline)
    {
        float length = 0f;
        for (int i = 1; i < outline.Count; i++) length += Vector3.Distance(outline[i - 1].board, outline[i].board);
        int posts = Mathf.RoundToInt(length / PostSpacing);

        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        int piece = 0;
        float passed = 0f;
        for (int p = 0; p < posts; p++)
        {
            float target = length * p / posts;
            float step = Vector3.Distance(outline[piece].board, outline[piece + 1].board);
            while (passed + step < target)
            {
                passed += step;
                piece++;
                step = Vector3.Distance(outline[piece].board, outline[piece + 1].board);
            }

            float share = (target - passed) / step;
            Vector3 board = Vector3.Lerp(outline[piece].board, outline[piece + 1].board, share);
            Vector3 outward = Vector3.Slerp(outline[piece].outward, outline[piece + 1].outward, share);
            Vector3 side = Vector3.Cross(Vector3.up, outward) * PostWidth / 2f;
            Vector3[] foot =
            {
                board + outward * PostFront - side,
                board + outward * PostFront + side,
                board + outward * PostBack + side,
                board + outward * PostBack - side,
            };
            Vector3 middle = board + outward * (PostFront + PostBack) / 2f;
            for (int f = 0; f < 4; f++)
            {
                Vector3 a = foot[f];
                Vector3 b = foot[(f + 1) % 4];
                Vector3 normal = Vector3.Cross(Vector3.up, b - a).normalized;
                if (Vector3.Dot(normal, (a + b) / 2f - middle) < 0f) normal = -normal;

                int v = vertices.Count;
                vertices.AddRange(new[] { a, b, b + Vector3.up * PostHeight, a + Vector3.up * PostHeight });
                for (int i = 0; i < 4; i++) normals.Add(normal);
                triangles.AddRange(new[] { v, v + 1, v + 2, v, v + 2, v + 3 });
            }
        }
        AddPart("Barrier Pillars", level, vertices.ToArray(), normals.ToArray(), null, triangles);
    }

    /// <summary>Draws a mesh the way the level draws its own part of that name.</summary>
    private static void AddPart(string name, Renderer[] level, Vector3[] vertices, Vector3[] normals, Vector2[] uvs, List<int> triangles)
    {
        Renderer like = level.FirstOrDefault(r => r.name == name);
        if (like == null)
        {
            Plugin.LogError($"Rink size: no {name} in the level to copy.");
            return;
        }

        // Turn each triangle to the side its normal is on.
        for (int t = 0; t < triangles.Count; t += 3)
        {
            Vector3 a = vertices[triangles[t]];
            Vector3 face = Vector3.Cross(vertices[triangles[t + 1]] - a, vertices[triangles[t + 2]] - a);
            if (Vector3.Dot(face, normals[triangles[t]]) < 0f)
                (triangles[t + 1], triangles[t + 2]) = (triangles[t + 2], triangles[t + 1]);
        }

        var mesh = new Mesh
        {
            name = name,
            vertices = vertices,
            normals = normals,
            uv = uvs,
            triangles = triangles.ToArray(),
        };
        mesh.RecalculateBounds();
        MeshRenderer renderer = AddRenderer(name, mesh);
        renderer.sharedMaterials = like.sharedMaterials;
        renderer.shadowCastingMode = like.shadowCastingMode;
        renderer.receiveShadows = like.receiveShadows;
        renderer.gameObject.layer = like.gameObject.layer;
    }

    private static MeshRenderer AddRenderer(string name, Mesh mesh)
    {
        _made.Add(mesh);
        var part = new GameObject(name);
        part.transform.SetParent(_root.transform, false);
        part.AddComponent<MeshFilter>().sharedMesh = mesh;
        return part.AddComponent<MeshRenderer>();
    }

    // ------------------------------------------------------------------ lines

    private static Renderer BuildLines(RinkPlan plan)
    {
        var (mesh, colors) = IceMarkings.Build(plan);
        MeshRenderer renderer = AddRenderer("Rink Lines", mesh);
        renderer.transform.position = Vector3.up * LinesHeight;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.sharedMaterials = colors.Select(LineMaterial).ToArray();
        return renderer;
    }

    private static Material LineMaterial(Color color)
    {
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            name = "Rink Line",
            color = color,
            // Under the clear top of the ice. Without depth, a line is simply over the one drawn before it.
            renderQueue = LinesQueue,
        };
        material.SetFloat("_Smoothness", 0f);
        material.SetFloat("_ZWrite", 0f);
        _made.Add(material);
        return material;
    }
}
