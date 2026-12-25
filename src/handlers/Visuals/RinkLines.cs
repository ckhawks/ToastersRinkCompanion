using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The lines of a hockey rink, laid out from its <see cref="RinkPlan"/>. Drawn the same way onto the ice
/// (<see cref="IceMarkings"/>) and the minimap (<see cref="RinkMinimap"/>), so the two always agree.
/// Sizes and colors are the ones in the game's own minimap art.
/// </summary>
public static class RinkLines
{
    /// <summary>Something to draw on, in world x and z.</summary>
    public interface ICanvas
    {
        void Line(Vector2 from, Vector2 to, float width, Color color);

        /// <summary>Part of a circle's outline, in degrees from +x toward +z.</summary>
        void Arc(Vector2 center, float radius, float fromDegrees, float toDegrees, float width, Color color);

        /// <summary>A filled slice of a circle, cut straight between its ends (so 180 degrees or a whole one).</summary>
        void Pie(Vector2 center, float radius, float fromDegrees, float toDegrees, Color color);
    }

    private const float ThinLine = 0.18f;
    private const float ThickLine = 0.36f;
    private const float SpotRadius = 0.36f;
    private const float CreaseRadius = 2.55f;
    // From the center circle to the boards, at least.
    private const float CircleRoom = 1f;
    private const float SpotGap = 0.64f;
    private static readonly Color Red = new Color32(175, 0, 40, 255);
    private static readonly Color Blue = new Color32(4, 50, 140, 255);
    private static readonly Color Crease = new Color32(110, 175, 224, 255);

    public static void Draw(RinkPlan plan, ICanvas canvas)
    {
        HalfpipeShape shape = plan.Shape();
        foreach (float end in new[] { -1f, 1f })
        {
            var net = new Vector2(end * plan.goalX, end * plan.goalLineZ);
            // The half circle on the side toward center ice.
            float from = end > 0f ? 180f : 0f;
            canvas.Pie(net, CreaseRadius, from, from + 180f, Crease);
            canvas.Arc(net, CreaseRadius, from, from + 180f, ThinLine, Red);
            Across(canvas, shape, net.y, ThinLine, Red);
            Across(canvas, shape, end * plan.blueLineZ, ThickLine, Blue);

            foreach (float side in new[] { -1f, 1f })
            {
                if (plan.neutralSpotZ > 0f) Spot(canvas, new Vector2(net.x + side * plan.spotX, end * plan.neutralSpotZ), Red);
                var spot = new Vector2(net.x + side * plan.spotX, end * plan.spotZ);
                Spot(canvas, spot, Red);
                canvas.Arc(spot, plan.circleRadius, 0f, 360f, ThinLine, Red);
                Hashes(canvas, spot);
            }
        }

        // With an island at center ice, there is a faceoff spot on each side of it.
        var spots = new List<Vector2> { new(plan.FaceoffX(), 0f) };
        if (plan.island > 0f) spots.Add(-spots[0]);
        foreach (var (from, to) in shape.OpenAcross(0f))
        {
            // The center line stops short of a spot.
            float start = from;
            foreach (Vector2 spot in spots.Where(s => s.x > from && s.x < to).OrderBy(s => s.x))
            {
                canvas.Line(new Vector2(start, 0f), new Vector2(spot.x - SpotGap, 0f), ThickLine, Red);
                start = spot.x + SpotGap;
            }
            canvas.Line(new Vector2(start, 0f), new Vector2(to, 0f), ThickLine, Red);
        }
        foreach (Vector2 spot in spots)
        {
            canvas.Arc(spot, Mathf.Min(plan.circleRadius, plan.FaceoffRoom() - CircleRoom), 0f, 360f, ThinLine, Blue);
            Spot(canvas, spot, Blue);
        }
    }

    /// <summary>Boards to boards, stopping at anything in between.</summary>
    private static void Across(ICanvas canvas, HalfpipeShape shape, float z, float width, Color color)
    {
        foreach (var (from, to) in shape.OpenAcross(z)) canvas.Line(new Vector2(from, z), new Vector2(to, z), width, color);
    }

    private static void Spot(ICanvas canvas, Vector2 at, Color color) => canvas.Pie(at, SpotRadius, 0f, 360f, color);

    /// <summary>The four Ls round a faceoff spot, where the players line up.</summary>
    private static void Hashes(ICanvas canvas, Vector2 spot)
    {
        foreach (float x in new[] { -1f, 1f })
        {
            foreach (float z in new[] { -1f, 1f })
            {
                var corner = spot + new Vector2(x * 0.27f, z * 0.64f);
                canvas.Line(corner - new Vector2(x * ThinLine / 2f, 0f), corner + new Vector2(x * 0.82f, 0f), ThinLine, Red);
                canvas.Line(corner, corner + new Vector2(0f, z * 1.18f), ThinLine, Red);
            }
        }
    }
}

/// <summary>A mesh of a rink's lines lying on its floor, one submesh for each color.</summary>
public class IceMarkings : RinkLines.ICanvas
{
    private const float DegreesPerStep = 4f;
    // On uneven ice, short enough pieces to follow it.
    private const float UnevenStep = 0.4f;

    private readonly List<Vector3> _vertices = new();
    private readonly List<Color> _colors = new();
    private readonly List<List<int>> _triangles = new();

    private HalfpipeShape _shape;
    private bool _uneven;

    /// <summary>The mesh, at the height of the floor, and the color of each submesh in the order they are drawn.</summary>
    public static (Mesh mesh, List<Color> colors) Build(RinkPlan plan)
    {
        var canvas = new IceMarkings
        {
            _shape = plan.Shape(),
            _uneven = plan.HasFloor(),
        };
        RinkLines.Draw(plan, canvas);

        var mesh = new Mesh { name = "Rink Lines" };
        mesh.SetVertices(canvas._vertices);
        var normals = new Vector3[canvas._vertices.Count];
        for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
        mesh.SetNormals(normals);
        mesh.subMeshCount = canvas._triangles.Count;
        for (int i = 0; i < canvas._triangles.Count; i++) mesh.SetTriangles(canvas._triangles[i], i);
        mesh.RecalculateBounds();
        return (mesh, canvas._colors);
    }

    public void Line(Vector2 from, Vector2 to, float width, Color color)
    {
        Vector2 along = (to - from).normalized;
        Vector2 side = new Vector2(-along.y, along.x) * width / 2f;
        int pieces = _uneven ? Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(from, to) / UnevenStep)) : 1;
        for (int i = 0; i < pieces; i++)
        {
            Vector2 a = Vector2.Lerp(from, to, (float)i / pieces);
            Vector2 b = Vector2.Lerp(from, to, (i + 1f) / pieces);
            Quad(a - side, a + side, b + side, b - side, color);
        }
    }

    public void Arc(Vector2 center, float radius, float fromDegrees, float toDegrees, float width, Color color)
    {
        float inner = radius - width / 2f;
        float outer = radius + width / 2f;
        int steps = Steps(fromDegrees, toDegrees);
        for (int i = 0; i < steps; i++)
        {
            Vector2 a = Way(Mathf.Lerp(fromDegrees, toDegrees, (float)i / steps));
            Vector2 b = Way(Mathf.Lerp(fromDegrees, toDegrees, (i + 1f) / steps));
            Quad(center + a * inner, center + a * outer, center + b * outer, center + b * inner, color);
        }
    }

    public void Pie(Vector2 center, float radius, float fromDegrees, float toDegrees, Color color)
    {
        int steps = Steps(fromDegrees, toDegrees);
        for (int i = 0; i < steps; i++)
        {
            Vector2 a = Way(Mathf.Lerp(fromDegrees, toDegrees, (float)i / steps));
            Vector2 b = Way(Mathf.Lerp(fromDegrees, toDegrees, (i + 1f) / steps));
            Triangle(center, center + a * radius, center + b * radius, color);
        }
    }

    private static int Steps(float fromDegrees, float toDegrees) =>
        Mathf.CeilToInt((toDegrees - fromDegrees) / DegreesPerStep);

    private static Vector2 Way(float degrees) =>
        new(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));

    private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
    {
        Triangle(a, b, c, color);
        Triangle(a, c, d, color);
    }

    private void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        int index = _colors.IndexOf(color);
        if (index < 0)
        {
            index = _colors.Count;
            _colors.Add(color);
            _triangles.Add(new List<int>());
        }

        // Clockwise from above, so it faces up.
        if ((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x) > 0f) (b, c) = (c, b);
        foreach (Vector2 corner in new[] { a, b, c })
        {
            _triangles[index].Add(_vertices.Count);
            _vertices.Add(new Vector3(corner.x, _shape.FloorAt(corner.x, corner.y), corner.y));
        }
    }
}
