using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Gives the level's own board and ice colliders another rink's shape. They stay the same objects, so
/// everything that looks them up by name, layer or tag, or measures them (<see cref="HalfpipeShape"/>),
/// finds the rink in use.
///
/// The same file is in Suite and Companion, apart from the namespace. Change both together.
/// </summary>
public static class RinkBoards
{
    // As deep and as tall as the game's.
    private const float Thickness = 6f;
    private const float Bottom = -6f;
    private const float Top = 24f;
    // The ice's own collider is this far above the level's floor.
    private const float IceTop = 0.03f;
    private const float IceStep = 0.5f;

    private static MeshCollider _boards;
    private static Mesh _usual;
    private static Mesh _mesh;
    private static HalfpipeShape _shape;
    private static MeshCollider _ice;
    private static Mesh _usualIce;
    private static bool _usualConvex;
    private static Mesh _iceMesh;
    private static Level _level;
    private static Bounds _usualBounds;

    /// <summary>False if the level has no boards to change.</summary>
    public static bool Place(RinkPlan plan)
    {
        Remove();

        if (HalfpipeShape.FindBoards() is not MeshCollider boards) return false;
        _boards = boards;
        _usual = boards.sharedMesh;
        _shape = plan.Shape();
        _mesh = Build(_shape, boards.transform);
        boards.sharedMesh = _mesh;
        if (plan.HasFloor()) PlaceIce(plan);

        _level = Object.FindFirstObjectByType<Level>();
        if (_level != null)
        {
            _usualBounds = _level.Bounds;
            _level.Bounds = new Bounds(_usualBounds.center, new Vector3(2f * plan.halfX, _usualBounds.size.y, 2f * plan.halfZ));
        }
        Physics.SyncTransforms();
        return true;
    }

    private static void PlaceIce(RinkPlan plan)
    {
        _ice = FindIce();
        if (_ice == null) return;
        _usualIce = _ice.sharedMesh;
        _usualConvex = _ice.convex;
        var (vertices, triangles) = RinkFloor.Grid(_shape, plan.halfX + IceStep, plan.halfZ + IceStep, IceStep, RinkFloor.Part.IceAndMore);
        for (int i = 0; i < vertices.Count; i++) vertices[i] = _ice.transform.InverseTransformPoint(vertices[i] + Vector3.up * IceTop);
        _iceMesh = new Mesh { name = "Rink Ice" };
        _iceMesh.SetVertices(vertices);
        _iceMesh.SetTriangles(triangles, 0);
        _iceMesh.RecalculateBounds();
        // The game's is a convex block, and the hull of a bowl is flat.
        _ice.convex = false;
        _ice.sharedMesh = _iceMesh;
    }

    /// <summary>The level's ice, or null.</summary>
    public static MeshCollider FindIce()
    {
        foreach (var collider in Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None))
            if (collider.gameObject.name == "Bottom Collider") return collider;
        return null;
    }

    /// <summary>The shape given to these boards, or null if they are the game's own.</summary>
    public static HalfpipeShape ShapeOf(Collider boards) => _boards != null && _boards == boards ? _shape : null;

    /// <summary>Puts the game's rink back. Safe to call when nothing is placed.</summary>
    public static void Remove()
    {
        if (_boards != null) _boards.sharedMesh = _usual;
        if (_ice != null)
        {
            _ice.sharedMesh = _usualIce;
            _ice.convex = _usualConvex;
        }
        if (_iceMesh != null) Object.Destroy(_iceMesh);
        _ice = null;
        _usualIce = null;
        _iceMesh = null;
        if (_level != null) _level.Bounds = _usualBounds;
        if (_mesh != null) Object.Destroy(_mesh);
        _boards = null;
        _usual = null;
        _mesh = null;
        _shape = null;
        _level = null;
    }

    private static Mesh Build(HalfpipeShape shape, Transform space)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        List<List<(Vector3 board, Vector3 outward)>> outlines = shape.Outlines();
        for (int i = 0; i < outlines.Count; i++)
        {
            // Out from a post's boards is toward its middle, so its wall can't be as deep.
            float thickness = i == 0 ? Thickness : Mathf.Min(Thickness, shape.PostRadius(i) * 0.8f);
            AddWall(outlines[i], thickness, space, vertices, triangles);
        }

        var mesh = new Mesh
        {
            name = "Rink Boards",
            vertices = vertices.ToArray(),
            triangles = triangles.ToArray(),
        };
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>A closed wall: the face toward the ice, the back, and the top and bottom between them.</summary>
    private static void AddWall(
        List<(Vector3 board, Vector3 outward)> outline,
        float thickness,
        Transform space,
        List<Vector3> vertices,
        List<int> triangles)
    {
        int first = vertices.Count;
        int count = outline.Count;
        foreach (var (board, outward) in outline)
        {
            Vector3 back = board + outward * thickness;
            vertices.Add(space.InverseTransformPoint(board + Vector3.up * Bottom));
            vertices.Add(space.InverseTransformPoint(board + Vector3.up * Top));
            vertices.Add(space.InverseTransformPoint(back + Vector3.up * Top));
            vertices.Add(space.InverseTransformPoint(back + Vector3.up * Bottom));
        }

        var faces = new List<int>(count * 24);
        for (int i = 0; i < count; i++)
        {
            int here = first + i * 4;
            int next = first + (i + 1) % count * 4;
            for (int side = 0; side < 4; side++)
            {
                int other = (side + 1) % 4;
                faces.AddRange(new[] { here + side, next + side, here + other, next + side, next + other, here + other });
            }
        }

        // The first face is on the side toward the ice; turn everything over if it faces away.
        Vector3 a = vertices[faces[0]];
        Vector3 face = Vector3.Cross(vertices[faces[1]] - a, vertices[faces[2]] - a);
        if (Vector3.Dot(face, space.InverseTransformDirection(outline[0].outward)) > 0f) faces.Reverse();
        triangles.AddRange(faces);
    }
}
