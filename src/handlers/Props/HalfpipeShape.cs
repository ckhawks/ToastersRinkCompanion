using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The shape of the puck halfpipe: a quarter circle all the way round the rink, flat on the ice at its
/// foot and straight up where it meets the boards. The boards are treated as a rounded rectangle whose
/// size is measured from the level's own collider.
///
/// Suite's copy (src/modifiers/map/HalfpipeShape.cs) must stay identical apart from the namespace.
/// </summary>
public class HalfpipeShape
{
    public const float Radius = 1.8f;

    private const int ArcSteps = 14;
    private const int CornerSteps = 16;
    private const float StraightStep = 2f;
    // Where the diagonal probe for the corner starts, in from both boards. More than any corner radius.
    private const float CornerProbe = 16f;

    /// <summary>Half the rink's width and length between the boards, and its corner radius.</summary>
    public readonly float HalfX;
    public readonly float HalfZ;
    public readonly float Corner;

    private HalfpipeShape(float halfX, float halfZ, float corner)
    {
        HalfX = halfX;
        HalfZ = halfZ;
        Corner = corner;
    }

    /// <summary>The level's boards, or null.</summary>
    public static Collider FindBoards()
    {
        foreach (var collider in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            if (collider.gameObject.name == "Barrier Collider") return collider;
        return null;
    }

    /// <summary>Measures the rink inside these boards. Null if they aren't where a rink's would be.</summary>
    public static HalfpipeShape Measure(Collider boards)
    {
        if (!Probe(boards, Vector3.zero, Vector3.right, out float halfX)) return null;
        if (!Probe(boards, Vector3.zero, Vector3.forward, out float halfZ)) return null;

        var from = new Vector3(halfX - CornerProbe, 0f, halfZ - CornerProbe);
        if (!Probe(boards, from, new Vector3(1f, 0f, 1f).normalized, out float diagonal)) return null;

        // The corner's centre is its radius in from both boards, on that same diagonal.
        float root2 = Mathf.Sqrt(2f);
        float corner = (CornerProbe * root2 - diagonal) / (root2 - 1f);
        if (corner <= Radius || corner >= CornerProbe) return null;
        return new HalfpipeShape(halfX, halfZ, corner);
    }

    private static bool Probe(Collider boards, Vector3 from, Vector3 direction, out float distance)
    {
        distance = 0f;
        if (!boards.Raycast(new Ray(from + Vector3.up, direction), out RaycastHit hit, 100f)) return false;
        distance = hit.distance;
        return true;
    }

    /// <summary>How far in from the boards a point is (negative past them), and the way toward them.</summary>
    public float ToBoards(Vector3 position, out Vector3 outward)
    {
        float x = Mathf.Abs(position.x) - (HalfX - Corner);
        float z = Mathf.Abs(position.z) - (HalfZ - Corner);
        float signX = position.x < 0f ? -1f : 1f;
        float signZ = position.z < 0f ? -1f : 1f;

        if (x > 0f && z > 0f)
        {
            float length = Mathf.Sqrt(x * x + z * z);
            outward = new Vector3(signX * x / length, 0f, signZ * z / length);
            return Corner - length;
        }

        outward = x > z ? new Vector3(signX, 0f, 0f) : new Vector3(0f, 0f, signZ);
        return Corner - Mathf.Max(x, z);
    }

    /// <summary>Height of the curve this far in from the boards.</summary>
    public static float HeightAt(float toBoards)
    {
        if (toBoards >= Radius) return 0f;
        float across = Radius - Mathf.Max(toBoards, 0f);
        return Radius - Mathf.Sqrt(Radius * Radius - across * across);
    }

    /// <summary>The curve as one mesh, facing the ice.</summary>
    public Mesh BuildMesh()
    {
        var loop = new List<(Vector3 board, Vector3 outward)>();
        AddCorner(loop, 1f, 1f, 0f);
        AddCorner(loop, -1f, 1f, 90f);
        AddCorner(loop, -1f, -1f, 180f);
        AddCorner(loop, 1f, -1f, 270f);
        SplitStraights(loop);

        // The first column again at the end, so the texture can run all the way round.
        loop.Add(loop[0]);
        int columns = loop.Count;
        float round = 0f;
        int rows = ArcSteps + 1;
        var vertices = new Vector3[columns * rows];
        var normals = new Vector3[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        var triangles = new List<int>(columns * ArcSteps * 6);

        for (int c = 0; c < columns; c++)
        {
            var (board, outward) = loop[c];
            if (c > 0) round += Vector3.Distance(loop[c - 1].board, board);
            for (int r = 0; r < rows; r++)
            {
                float angle = Mathf.PI / 2f * r / ArcSteps;
                float inward = Radius * (1f - Mathf.Sin(angle));
                float height = Radius * (1f - Mathf.Cos(angle));
                int v = c * rows + r;
                vertices[v] = board - outward * inward + Vector3.up * height;
                normals[v] = Vector3.up * Mathf.Cos(angle) - outward * Mathf.Sin(angle);
                uvs[v] = new Vector2(round, (float)r / ArcSteps);

                if (r == ArcSteps || c == columns - 1) continue;
                int next = v + rows;
                triangles.AddRange(new[] { v, next, v + 1, next, next + 1, v + 1 });
            }
        }

        // Across: 1 is once round the rink. Up: 1 is the top of the curve.
        for (int v = 0; v < uvs.Length; v++) uvs[v].x /= round;

        // The loop runs one way round; turn the faces over if that left them facing the boards.
        Vector3 a = vertices[triangles[0]];
        Vector3 face = Vector3.Cross(vertices[triangles[1]] - a, vertices[triangles[2]] - a);
        if (Vector3.Dot(face, normals[triangles[0]]) < 0f) triangles.Reverse();

        var mesh = new Mesh
        {
            name = "Halfpipe",
            vertices = vertices,
            normals = normals,
            uv = uvs,
            triangles = triangles.ToArray(),
        };
        mesh.RecalculateBounds();
        return mesh;
    }

    private void AddCorner(List<(Vector3, Vector3)> loop, float signX, float signZ, float fromDegrees)
    {
        var center = new Vector3(signX * (HalfX - Corner), 0f, signZ * (HalfZ - Corner));
        for (int i = 0; i <= CornerSteps; i++)
        {
            float angle = (fromDegrees + 90f * i / CornerSteps) * Mathf.Deg2Rad;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            loop.Add((center + outward * Corner, outward));
        }
    }

    /// <summary>Splits the long straights between corners, which keeps the collider's triangles compact.</summary>
    private static void SplitStraights(List<(Vector3 board, Vector3 outward)> loop)
    {
        for (int i = loop.Count - 1; i >= 0; i--)
        {
            var (from, outward) = loop[i];
            Vector3 to = loop[(i + 1) % loop.Count].board;
            int pieces = Mathf.CeilToInt(Vector3.Distance(from, to) / StraightStep);
            for (int p = pieces - 1; p > 0; p--)
                loop.Insert(i + 1, (Vector3.Lerp(from, to, (float)p / pieces), outward));
        }
    }
}
