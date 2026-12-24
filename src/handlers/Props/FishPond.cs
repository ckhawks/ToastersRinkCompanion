using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The hub's fishable water: one or more rectangles lying on the water's surface. A cast lands in the
/// nearest one, and an angler has to stand near one.
///
/// A map marks each rectangle with three empties on the water: Toy_Fish_Pond_&lt;n&gt;_A at one corner,
/// _C at the next corner along one edge, and _B at the corner opposite A. Any number of rectangles may
/// make up one irregular pond (or several ponds); they should lie over open water. The fishing room
/// numbers its rectangles from 0, ponds in the main hall (the practice rink's) from 40.
///
/// The first fishing hall (rooms/fishing_hall.py) has no Toy_Fish_Pond marks. For it the rectangle
/// comes from its three Toy_Fish_Spot marks, whose room coordinates are fixed (spot 0 at the dock's
/// end (0, 11.4), spots 1 and 2 at (-2.9, 5.1) and (2.9, 5.1)), with its Toy_Fish_Water_A/_B corners or
/// its POND constants, and casts kept off its dock.
///
/// A copy of Suite's modes/hub/FishPond.cs: Suite checks casts against it and
/// Companion aims them.
/// </summary>
public class FishPond
{
    public class Area
    {
        /// <summary>Corner A, on the water.</summary>
        public Vector3 Origin;
        /// <summary>Flat unit directions of the rectangle's edges from A.</summary>
        public Vector3 X;
        public Vector3 Y;
        public float Width;
        public float Depth;
        public float WaterY;
        /// <summary>The first fishing hall's dock, in this area's own coordinates (x0, y0, x1, y1), kept clear of casts.</summary>
        public Rect? Keepout;

        public Vector2 Local(Vector3 p)
        {
            Vector3 d = p - Origin;
            return new Vector2(Vector3.Dot(d, X), Vector3.Dot(d, Y));
        }

        public Vector3 World(Vector2 l) => new Vector3(Origin.x, WaterY, Origin.z) + X * l.x + Y * l.y;

        public Vector3 Centre => World(new Vector2(Width / 2f, Depth / 2f));

        public float DistanceOutside(Vector3 p)
        {
            Vector2 l = Local(p);
            float dx = Mathf.Max(-l.x, 0f, l.x - Width);
            float dy = Mathf.Max(-l.y, 0f, l.y - Depth);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>The point of this area nearest p, margin metres in from its edges and off any keep-out.</summary>
        public Vector3 Clamp(Vector3 p, float margin)
        {
            Vector2 l = Local(p);
            float m = Mathf.Min(margin, Width / 2f, Depth / 2f);
            l.x = Mathf.Clamp(l.x, m, Width - m);
            l.y = Mathf.Clamp(l.y, m, Depth - m);
            if (Keepout.HasValue)
            {
                var k = Keepout.Value;
                float x0 = k.xMin - margin;
                float x1 = k.xMax + margin;
                float y1 = k.yMax + margin;
                if (l.x > x0 && l.x < x1 && l.y < y1)
                {
                    // Off whichever edge of the keep-out is nearest.
                    float left = l.x - x0;
                    float right = x1 - l.x;
                    float end = y1 - l.y;
                    if (end <= left && end <= right) l.y = y1;
                    else if (left < right) l.x = x0;
                    else l.x = x1;
                }
            }
            return World(l);
        }
    }

    public readonly List<Area> Areas = new();

    /// <summary>Toy_Fish_Pond numbers from here up belong to ponds in the main hall (the rink's); below, to the fishing room.</summary>
    private const int HallPondsFrom = 40;

    /// <summary>The water in a freshly loaded hall, or null when it has none.</summary>
    public static FishPond Find(GameObject hall)
    {
        if (hall == null) return null;
        var marks = new Dictionary<string, Transform>();
        foreach (var t in hall.GetComponentsInChildren<Transform>(true)) marks[t.name] = t;

        var pond = new FishPond();
        bool roomMarks = false;
        for (int n = 0; n < 64; n++)
        {
            if (!marks.TryGetValue($"Toy_Fish_Pond_{n}_A", out var a)
                || !marks.TryGetValue($"Toy_Fish_Pond_{n}_B", out var b)
                || !marks.TryGetValue($"Toy_Fish_Pond_{n}_C", out var c))
                continue;
            pond.Areas.Add(FromCorners(a.position, b.position, c.position));
            if (n < HallPondsFrom) roomMarks = true;
        }
        // The fishing room marks its water with numbers below 40 (ponds in the hall itself, like the rink's,
        // start at 40); a fishing room without any is the first hall.
        if (!roomMarks)
        {
            var legacy = Legacy(marks);
            if (legacy != null) pond.Areas.Add(legacy);
        }
        return pond.Areas.Count > 0 ? pond : null;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    private static Area FromCorners(Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 x = Flat(c - a).normalized;
        Vector3 y = Vector3.Cross(Vector3.up, x);
        // Point Y toward B.
        if (Vector3.Dot(Flat(b - a), y) < 0f) y = -y;
        return new Area
        {
            Origin = a,
            X = x,
            Y = y,
            Width = Mathf.Abs(Vector3.Dot(Flat(b - a), x)),
            Depth = Mathf.Abs(Vector3.Dot(Flat(b - a), y)),
            WaterY = a.y,
        };
    }

    // fishing_hall.py: POND, the dock, the spots, and the water 0.17 below the floor.
    private const float SpotY = 5.1f;
    private const float DockHalf = 0.8f;
    private const float DockEnd = 12.0f;

    private static Area Legacy(Dictionary<string, Transform> marks)
    {
        if (!marks.TryGetValue("Toy_Fish_Spot_0", out var s0)
            || !marks.TryGetValue("Toy_Fish_Spot_1", out var s1)
            || !marks.TryGetValue("Toy_Fish_Spot_2", out var s2))
            return null;
        Vector3 mid = (s1.position + s2.position) / 2f;
        Vector3 rx = Flat(s2.position - s1.position).normalized;
        Vector3 ry = Flat(s0.position - mid).normalized;
        Vector3 origin = mid - ry * SpotY;

        Vector2 RoomLocal(Vector3 p)
        {
            Vector3 d = p - origin;
            return new Vector2(Vector3.Dot(d, rx), Vector3.Dot(d, ry));
        }

        float x0 = -4.3f;
        float x1 = 4.3f;
        float y0 = 6.0f;
        float y1 = 15.6f;
        float water = mid.y - 0.17f;
        if (marks.TryGetValue("Toy_Fish_Water_A", out var wa) && marks.TryGetValue("Toy_Fish_Water_B", out var wb))
        {
            Vector2 la = RoomLocal(wa.position);
            Vector2 lb = RoomLocal(wb.position);
            x0 = Mathf.Min(la.x, lb.x);
            x1 = Mathf.Max(la.x, lb.x);
            y0 = Mathf.Min(la.y, lb.y);
            y1 = Mathf.Max(la.y, lb.y);
            water = wa.position.y;
        }
        Vector3 corner = origin + rx * x0 + ry * y0;
        return new Area
        {
            Origin = new Vector3(corner.x, water, corner.z),
            X = rx,
            Y = ry,
            Width = x1 - x0,
            Depth = y1 - y0,
            WaterY = water,
            // The dock runs up the middle from the near rim to DockEnd.
            Keepout = Rect.MinMaxRect(-DockHalf - x0, 0f, DockHalf - x0, DockEnd - y0),
        };
    }

    /// <summary>The area nearest a point (flat distance to its rectangle).</summary>
    public Area Nearest(Vector3 p)
    {
        Area best = null;
        float bestD = float.PositiveInfinity;
        foreach (var a in Areas)
        {
            float d = a.DistanceOutside(p);
            if (d < bestD)
            {
                bestD = d;
                best = a;
            }
        }
        return best;
    }

    /// <summary>How far a point is from the nearest water, flat (0 over it).</summary>
    public float DistanceOutside(Vector3 p)
    {
        var a = Nearest(p);
        return a != null ? a.DistanceOutside(p) : float.PositiveInfinity;
    }

    /// <summary>The water level near a point.</summary>
    public float WaterYNear(Vector3 p) => Nearest(p)?.WaterY ?? p.y;

    /// <summary>The open-water point nearest p, margin metres in from the edges.</summary>
    public Vector3 ClampToWater(Vector3 p, float margin)
    {
        Vector3 best = p;
        float bestD = float.PositiveInfinity;
        foreach (var a in Areas)
        {
            Vector3 c = a.Clamp(p, margin);
            float d = Flat(c - p).sqrMagnitude;
            if (d < bestD)
            {
                bestD = d;
                best = c;
            }
        }
        return best;
    }
}
