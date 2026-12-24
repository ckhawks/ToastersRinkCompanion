using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The fishing hall's water, as a rectangle in the room's own frame (rooms/fishing_hall.py in
/// ModelStyleKit): x across the room, y in from the door.
///
/// The frame comes from the three Toy_Fish_Spot marks, whose room coordinates are fixed: spot 0 at the
/// dock's end (0, 11.4), spots 1 and 2 at (-2.9, 5.1) and (2.9, 5.1). The water is Toy_Fish_Water_A
/// to _B when the hall has them; halls built before those marks use fishing_hall.py's POND and
/// WATER_Z, which these defaults copy.
///
/// A copy of Suite's gamemodes/hub/FishPond.cs: Suite checks casts against it and
/// Companion aims them.
/// </summary>
public class FishPond
{
    // fishing_hall.py: POND, the dock, the spots, and the water 0.17 below the floor.
    private const float SpotY = 5.1f;
    private const float DefaultX0 = -4.3f;
    private const float DefaultX1 = 4.3f;
    private const float DefaultY0 = 6.0f;
    private const float DefaultY1 = 15.6f;
    private const float DefaultWaterBelowFloor = 0.17f;
    private const float DockHalf = 0.8f;
    private const float DockEnd = 12.0f;

    public Vector3 Origin;
    public Vector3 X;
    public Vector3 Y;
    public float X0;
    public float X1;
    public float Y0;
    public float Y1;
    public float WaterY;
    public float FloorY;

    /// <summary>The pond in a freshly loaded hall, or null when the hall has no fishing hall.</summary>
    public static FishPond Find(GameObject hall)
    {
        if (hall == null) return null;
        var marks = new Dictionary<string, Transform>();
        foreach (var t in hall.GetComponentsInChildren<Transform>(true)) marks[t.name] = t;
        if (!marks.TryGetValue("Toy_Fish_Spot_0", out var s0)
            || !marks.TryGetValue("Toy_Fish_Spot_1", out var s1)
            || !marks.TryGetValue("Toy_Fish_Spot_2", out var s2))
            return null;

        Vector3 mid = (s1.position + s2.position) / 2f;
        var pond = new FishPond
        {
            X = Flat(s2.position - s1.position).normalized,
            Y = Flat(s0.position - mid).normalized,
            FloorY = mid.y,
        };
        pond.Origin = new Vector3(mid.x, mid.y, mid.z) - pond.Y * SpotY;

        if (marks.TryGetValue("Toy_Fish_Water_A", out var a) && marks.TryGetValue("Toy_Fish_Water_B", out var b))
        {
            Vector2 la = pond.Local(a.position);
            Vector2 lb = pond.Local(b.position);
            pond.X0 = Mathf.Min(la.x, lb.x);
            pond.X1 = Mathf.Max(la.x, lb.x);
            pond.Y0 = Mathf.Min(la.y, lb.y);
            pond.Y1 = Mathf.Max(la.y, lb.y);
            pond.WaterY = a.position.y;
        }
        else
        {
            pond.X0 = DefaultX0;
            pond.X1 = DefaultX1;
            pond.Y0 = DefaultY0;
            pond.Y1 = DefaultY1;
            pond.WaterY = mid.y - DefaultWaterBelowFloor;
        }
        return pond;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    /// <summary>A world point in the room's frame (x across, y in from the door).</summary>
    public Vector2 Local(Vector3 p)
    {
        Vector3 d = p - Origin;
        return new Vector2(Vector3.Dot(d, X), Vector3.Dot(d, Y));
    }

    public Vector3 World(Vector2 local, float y) => Origin + X * local.x + Y * local.y + Vector3.up * (y - Origin.y);

    /// <summary>Whether a point is over open water, margin metres in from the rim and clear of the dock.</summary>
    public bool OverWater(Vector3 p, float margin)
    {
        Vector2 l = Local(p);
        if (l.x < X0 + margin || l.x > X1 - margin || l.y < Y0 + margin || l.y > Y1 - margin) return false;
        return !(Mathf.Abs(l.x) < DockHalf + margin && l.y < DockEnd + margin);
    }

    /// <summary>How far a point is outside the water's rectangle, flat (0 inside it).</summary>
    public float DistanceOutside(Vector3 p)
    {
        Vector2 l = Local(p);
        float dx = Mathf.Max(X0 - l.x, 0f, l.x - X1);
        float dy = Mathf.Max(Y0 - l.y, 0f, l.y - Y1);
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Whether a point stands on the dock.</summary>
    public bool OnDock(Vector3 p)
    {
        Vector2 l = Local(p);
        return Mathf.Abs(l.x) < DockHalf + 0.2f && l.y > Y0 - 1f && l.y < DockEnd + 0.2f;
    }

    /// <summary>The water point nearest p, margin metres in from the rim and off the dock.</summary>
    public Vector3 ClampToWater(Vector3 p, float margin)
    {
        Vector2 l = Local(p);
        l.x = Mathf.Clamp(l.x, X0 + margin, X1 - margin);
        l.y = Mathf.Clamp(l.y, Y0 + margin, Y1 - margin);
        if (Mathf.Abs(l.x) < DockHalf + margin && l.y < DockEnd + margin)
        {
            // Off whichever dock edge is nearest.
            float side = DockHalf + margin - Mathf.Abs(l.x);
            float end = DockEnd + margin - l.y;
            if (side < end) l.x = (l.x < 0f ? -1f : 1f) * (DockHalf + margin);
            else l.y = DockEnd + margin;
        }
        return World(l, WaterY);
    }
}
