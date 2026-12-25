using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The shape of the boards, and of the puck halfpipe that stands against them: a quarter circle all the
/// way round, flat on the ice at its foot and straight up where it meets the boards. The game's boards are
/// a rounded rectangle, measured from the level's own collider. A <see cref="RinkPlan"/> can also pinch the
/// middle of that (an hourglass), put round posts in it (a donut's island is one), or have other walls
/// altogether (<see cref="RoundedPolygon"/>). It knows the floor between them as well.
///
/// Suite's copy (src/modifiers/map/HalfpipeShape.cs) must stay identical apart from the namespace.
/// </summary>
public class HalfpipeShape
{
    public const float Radius = 1.8f;

    private const int ArcSteps = 14;
    private const int CornerSteps = 16;
    // The game's corner radius, which that many steps are right for. A bigger one gets more.
    private const float UsualCorner = 12.75f;
    private const float StraightStep = 2f;
    private const float UnevenStep = 0.5f;
    // Where the diagonal probe for the corner starts, in from both boards. More than any corner radius.
    private const float CornerProbe = 16f;

    /// <summary>Half the rink's width and length between the boards, and its corner radius.</summary>
    public readonly float HalfX;
    public readonly float HalfZ;
    public readonly float Corner;

    // The island at center ice and any other posts: x, z and radius.
    private readonly Vector3[] _posts = System.Array.Empty<Vector3>();
    private readonly RoundedPolygon _walls;
    private readonly RinkPlan _plan;

    /// <summary>
    /// The pinch, or 0: how far up the ice it ends and the sides are straight again. Each side is a bulge
    /// into the rink round a point outside it, then a turn round a point inside, which run into each other
    /// at an angle of _pinchAngle.
    /// </summary>
    public readonly float PinchEnd;
    private readonly float _bulge;
    private readonly float _bulgeX;
    private readonly float _turn;
    private readonly float _turnX;
    private readonly float _pinchAngle;

    /// <summary>A plain rounded rectangle.</summary>
    public HalfpipeShape(float halfX, float halfZ, float corner)
    {
        HalfX = halfX;
        HalfZ = halfZ;
        Corner = corner;
    }

    public HalfpipeShape(RinkPlan plan) : this(plan.halfX, plan.halfZ, plan.corner)
    {
        _plan = plan;
        var posts = new List<Vector3>();
        if (plan.island > 0f) posts.Add(new Vector3(0f, 0f, plan.island));
        for (int i = 0; plan.posts != null && i + 2 < plan.posts.Length; i += 3)
            posts.Add(new Vector3(plan.posts[i], plan.posts[i + 1], plan.posts[i + 2]));
        _posts = posts.ToArray();
        if (plan.corners != null && plan.corners.Length > 0) _walls = new RoundedPolygon(plan.corners);
        if (plan.waist <= 0f) return;

        _bulge = plan.waistBulge;
        _bulgeX = plan.waist + _bulge;
        _turn = plan.waistTurn;
        _turnX = HalfX - _turn;
        float across = _bulgeX - _turnX;
        float apart = _bulge + _turn;
        PinchEnd = Mathf.Sqrt(apart * apart - across * across);
        _pinchAngle = Mathf.Atan2(PinchEnd, across);
    }

    /// <summary>Whether it is just a rounded rectangle, like the game's.</summary>
    public bool IsPlain => _posts.Length == 0 && _walls == null && PinchEnd <= 0f;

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
        // Boards that were given a shape needn't be measured, and rounder ones than the game's can't be.
        if (RinkBoards.ShapeOf(boards) is { } given) return given;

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

    // ------------------------------------------------------------------ distance

    /// <summary>How far in from the nearest boards a point is (negative past them), and the way toward them.</summary>
    public float ToBoards(Vector3 position, out Vector3 outward)
    {
        float toBoards = ToWalls(position, out outward);
        for (int i = 0; i < _posts.Length; i++)
        {
            Vector3 post = _posts[i];
            float x = position.x - post.x;
            float z = position.z - post.y;
            float fromMiddle = Mathf.Sqrt(x * x + z * z);
            if (fromMiddle - post.z >= toBoards) continue;
            toBoards = fromMiddle - post.z;
            outward = fromMiddle > 0.001f ? new Vector3(-x / fromMiddle, 0f, -z / fromMiddle) : Vector3.left;
        }
        return toBoards;
    }

    /// <summary>The same for the outer boards alone.</summary>
    public float ToWalls(Vector3 position, out Vector3 outward)
    {
        if (_walls != null) return _walls.ToBoards(position, out outward);
        return PinchEnd > 0f && Mathf.Abs(position.z) < PinchEnd
            ? ToPinch(position, out outward)
            : ToRectangle(position, out outward);
    }

    /// <summary>How high the ice is here.</summary>
    public float FloorAt(float x, float z) => _plan != null && _plan.HasFloor() ? RinkFloor.HeightAt(_plan, this, x, z) : 0f;

    private float ToRectangle(Vector3 position, out Vector3 outward)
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

    /// <summary>Beside the pinch, where the sides aren't straight.</summary>
    private float ToPinch(Vector3 position, out Vector3 outward)
    {
        float signX = position.x < 0f ? -1f : 1f;
        float signZ = position.z < 0f ? -1f : 1f;
        float x = Mathf.Abs(position.x);
        float z = Mathf.Abs(position.z);

        // Out from the bulge's middle, and from the turn's. Each only counts within its own arc.
        float bulgeX = _bulgeX - x;
        float bulgeLength = Mathf.Sqrt(bulgeX * bulgeX + z * z);
        float turnX = x - _turnX;
        float turnZ = PinchEnd - z;
        float turnLength = Mathf.Sqrt(turnX * turnX + turnZ * turnZ);

        if (bulgeLength > 0.001f && Mathf.Atan2(z, bulgeX) <= _pinchAngle)
        {
            outward = new Vector3(signX * bulgeX / bulgeLength, 0f, -signZ * z / bulgeLength);
            return bulgeLength - _bulge;
        }
        if (turnLength > 0.001f && turnX > 0f && Mathf.Atan2(turnZ, turnX) <= _pinchAngle)
        {
            outward = new Vector3(signX * turnX / turnLength, 0f, -signZ * turnZ / turnLength);
            return _turn - turnLength;
        }

        // In the open between the two, or far outside.
        outward = new Vector3(signX, 0f, 0f);
        return HalfWidthAt(z) - x;
    }

    /// <summary>From the middle to the boards at +x this far up the ice, posts or not.</summary>
    public float HalfWidthAt(float z)
    {
        if (_walls != null)
        {
            List<float> crossings = WallsAcross(z);
            return crossings.Count > 0 ? crossings[crossings.Count - 1] : 0f;
        }

        z = Mathf.Abs(z);
        if (z < PinchEnd)
        {
            if (z <= _bulge * Mathf.Sin(_pinchAngle)) return _bulgeX - Mathf.Sqrt(_bulge * _bulge - z * z);
            float up = PinchEnd - z;
            return _turnX + Mathf.Sqrt(_turn * _turn - up * up);
        }

        float intoCorner = z - (HalfZ - Corner);
        if (intoCorner <= 0f) return HalfX;
        return HalfX - Corner + Mathf.Sqrt(Mathf.Max(0f, Corner * Corner - intoCorner * intoCorner));
    }

    /// <summary>The stretches of open ice across the rink this far up it, from -x to +x.</summary>
    public List<(float from, float to)> OpenAcross(float z)
    {
        var open = new List<(float from, float to)>();
        List<float> walls = WallsAcross(z);
        for (int i = 0; i + 1 < walls.Count; i += 2) open.Add((walls[i], walls[i + 1]));

        foreach (Vector3 post in _posts)
        {
            float half = Mathf.Sqrt(Mathf.Max(0f, post.z * post.z - (z - post.y) * (z - post.y)));
            if (half <= 0f) continue;
            float left = post.x - half;
            float right = post.x + half;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var (from, to) = open[i];
                if (right <= from || left >= to) continue;
                open.RemoveAt(i);
                if (right < to) open.Insert(i, (right, to));
                if (left > from) open.Insert(i, (from, left));
            }
        }
        return open;
    }

    private List<float> WallsAcross(float z)
    {
        var crossings = new List<float>();
        List<(Vector3 board, Vector3 outward)> outer = Outlines()[0];
        for (int i = 0; i < outer.Count; i++)
        {
            Vector3 a = outer[i].board;
            Vector3 b = outer[(i + 1) % outer.Count].board;
            if (a.z > z == b.z > z) continue;
            crossings.Add(Mathf.Lerp(a.x, b.x, (z - a.z) / (b.z - a.z)));
        }
        crossings.Sort();
        return crossings;
    }

    /// <summary>The nearest spot to this one with this much room to the boards on every side of it.</summary>
    public Vector3 Inside(Vector3 position, float room)
    {
        // A step away from one wall can bring it up against another.
        for (int step = 0; step < 6; step++)
        {
            float toBoards = ToBoards(position, out Vector3 outward);
            if (toBoards >= room) break;
            position -= outward * (room - toBoards);
        }
        return position;
    }

    // ------------------------------------------------------------------ mesh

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
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        // Across: 1 is once round the outer boards. Up: 1 is the top of the curve.
        float once = 0f;
        foreach (List<(Vector3 board, Vector3 outward)> loop in Outlines())
        {
            float length = 0f;
            for (int i = 0; i < loop.Count; i++) length += Vector3.Distance(loop[i].board, loop[(i + 1) % loop.Count].board);
            if (once <= 0f) once = length;
            AddCurve(loop, once, vertices, normals, uvs, triangles);
        }

        var mesh = new Mesh
        {
            name = "Halfpipe",
            vertices = vertices.ToArray(),
            normals = normals.ToArray(),
            uv = uvs.ToArray(),
            triangles = triangles.ToArray(),
        };
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void AddCurve(
        List<(Vector3 board, Vector3 outward)> loop,
        float once,
        List<Vector3> vertices,
        List<Vector3> normals,
        List<Vector2> uvs,
        List<int> triangles)
    {
        // The first column again at the end, so the texture can run all the way round.
        loop.Add(loop[0]);
        int first = vertices.Count;
        int rows = ArcSteps + 1;
        var faces = new List<int>(loop.Count * ArcSteps * 6);
        float round = 0f;
        for (int c = 0; c < loop.Count; c++)
        {
            var (board, outward) = loop[c];
            if (c > 0) round += Vector3.Distance(loop[c - 1].board, board);
            for (int r = 0; r < rows; r++)
            {
                float angle = Mathf.PI / 2f * r / ArcSteps;
                float inward = Radius * (1f - Mathf.Sin(angle));
                float height = Radius * (1f - Mathf.Cos(angle));
                int v = vertices.Count;
                vertices.Add(board - outward * inward + Vector3.up * height);
                normals.Add(Vector3.up * Mathf.Cos(angle) - outward * Mathf.Sin(angle));
                uvs.Add(new Vector2(round / once, (float)r / ArcSteps));

                if (r == ArcSteps || c == loop.Count - 1) continue;
                int next = v + rows;
                faces.AddRange(new[] { v, next, v + 1, next, next + 1, v + 1 });
            }
        }

        // The loop runs one way round; turn the faces over if that left them facing the boards.
        Vector3 a = vertices[faces[0]];
        Vector3 face = Vector3.Cross(vertices[faces[1]] - a, vertices[faces[2]] - a);
        if (Vector3.Dot(face, normals[first]) < 0f) faces.Reverse();
        triangles.AddRange(faces);
    }

    // ------------------------------------------------------------------ outline

    /// <summary>
    /// Points round the foot of the boards, each with the way out of the rink there: a loop for the outer
    /// boards, then one for each post.
    /// </summary>
    public List<List<(Vector3 board, Vector3 outward)>> Outlines()
    {
        var outer = new List<(Vector3 board, Vector3 outward)>();
        if (_walls != null)
        {
            foreach (var (board, outward) in _walls.Outline(Steps)) Add(outer, board, outward);
        }
        else
        {
            AddCorner(outer, 1f, 1f, 0f);
            AddCorner(outer, -1f, 1f, 90f);
            AddPinch(outer, -1f);
            AddCorner(outer, -1f, -1f, 180f);
            AddCorner(outer, 1f, -1f, 270f);
            AddPinch(outer, 1f);
        }
        SplitStraights(outer);

        var loops = new List<List<(Vector3 board, Vector3 outward)>> { outer };
        foreach (Vector3 post in _posts)
        {
            var loop = new List<(Vector3 board, Vector3 outward)>();
            int steps = 4 * Steps(post.z, 90f);
            for (int i = 0; i < steps; i++)
            {
                float angle = 2f * Mathf.PI * i / steps;
                var way = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                loop.Add((new Vector3(post.x, 0f, post.y) + way * post.z, -way));
            }
            loops.Add(loop);
        }
        return loops;
    }

    /// <summary>The radius of the post whose loop in <see cref="Outlines"/> this is.</summary>
    public float PostRadius(int loop) => _posts[loop - 1].z;

    private void AddCorner(List<(Vector3, Vector3)> loop, float signX, float signZ, float fromDegrees)
    {
        var center = new Vector3(signX * (HalfX - Corner), 0f, signZ * (HalfZ - Corner));
        int steps = Steps(Corner, 90f);
        for (int i = 0; i <= steps; i++)
        {
            float angle = (fromDegrees + 90f * i / steps) * Mathf.Deg2Rad;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Add(loop, center + outward * Corner, outward);
        }
    }

    /// <summary>One side's pinch: up the right side, or down the left, the way the loop runs.</summary>
    private void AddPinch(List<(Vector3, Vector3)> loop, float signX)
    {
        if (PinchEnd <= 0f) return;

        // From the narrowest point to where the side is straight again.
        var half = new List<(Vector3 board, Vector3 outward)>();
        float degrees = _pinchAngle * Mathf.Rad2Deg;
        int steps = Steps(_bulge, degrees);
        for (int i = 0; i <= steps; i++)
        {
            float angle = _pinchAngle * i / steps;
            var outward = new Vector3(Mathf.Cos(angle), 0f, -Mathf.Sin(angle));
            half.Add((new Vector3(_bulgeX, 0f, 0f) - outward * _bulge, outward));
        }
        steps = Steps(_turn, degrees);
        for (int i = 1; i <= steps; i++)
        {
            float angle = _pinchAngle * (steps - i) / steps;
            var outward = new Vector3(Mathf.Cos(angle), 0f, -Mathf.Sin(angle));
            half.Add((new Vector3(_turnX, 0f, PinchEnd) + outward * _turn, outward));
        }

        for (int i = half.Count - 1; i > 0; i--) AddMirrored(half[i], -signX);
        for (int i = 0; i < half.Count; i++) AddMirrored(half[i], signX);

        void AddMirrored((Vector3 board, Vector3 outward) point, float signZ)
        {
            var mirror = new Vector3(signX, 0f, signZ);
            Add(loop, Vector3.Scale(point.board, mirror), Vector3.Scale(point.outward, mirror));
        }
    }

    private static int Steps(float radius, float degrees)
    {
        float corner = Mathf.Max(CornerSteps, CornerSteps * Mathf.Sqrt(radius / UsualCorner));
        return Mathf.Max(1, Mathf.CeilToInt(corner * degrees / 90f - 0.001f));
    }

    private static void Add(List<(Vector3, Vector3)> loop, Vector3 board, Vector3 outward)
    {
        // With no straight between two arcs, one starts where the other ended.
        if (loop.Count > 0 && (SamePlace(loop[loop.Count - 1].Item1, board) || SamePlace(loop[0].Item1, board))) return;
        loop.Add((board, outward));
    }

    private static bool SamePlace(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 0.0001f;

    /// <summary>Splits the long straights, which keeps the collider's triangles compact and follows an uneven floor.</summary>
    private void SplitStraights(List<(Vector3 board, Vector3 outward)> loop)
    {
        float longest = _plan != null && _plan.HasFloor() ? UnevenStep : StraightStep;
        for (int i = loop.Count - 1; i >= 0; i--)
        {
            var (from, outward) = loop[i];
            Vector3 to = loop[(i + 1) % loop.Count].board;
            int pieces = Mathf.CeilToInt(Vector3.Distance(from, to) / longest);
            for (int p = pieces - 1; p > 0; p--)
                loop.Insert(i + 1, (Vector3.Lerp(from, to, (float)p / pieces), outward));
        }
    }
}
