using System;
using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The hub hall's seats: which map objects can be sat on, and where a sitter's hip goes on each.
///
/// Seats are found by object name prefix (the builder names every bench Bench_*, and the listening
/// room's furniture Room_*). Each kind lists its seat height and seating slots in the builder's
/// Blender units, in the object's own frame: x along the seat, y front to back (+y is the front), z up.
/// Which Unity local axes a Blender (x, y, z) lands on depends on how the hall was built (see Local);
/// the object's transform carries its placement and HUMAN scale.
///
/// A two-sided seat (a backless bench, a pouf) is sat on facing whichever side the sitter came from.
///
/// Maps whose seats are not objects of their own (the festival world merges its furniture into big
/// meshes) mark each place instead: an empty Seat_&lt;n&gt; on the seat surface under the hip, and for a seat
/// with a front, Seat_&lt;n&gt;_Look somewhere in front of it. A Seat_&lt;n&gt; with no _Look is round: the sitter
/// faces the way they came.
///
/// A copy of Suite's gamemodes/hub/HubSeatLayout.cs. Suite runs it to place the sitter and
/// Companion to give the seats their interaction colliders; both walk the same hall, so the seat ids
/// (paths from the hall root) match.
/// </summary>
public static class HubSeatLayout
{
    /// <summary>
    /// How far above the seat surface the hip sits. The hip is the top of the pants (where the torso
    /// starts); folded forward they lie about 0.2 m either side of it, so this rests them on the seat.
    /// </summary>
    public const float HipAboveSeat = 0.2f;

    /// <summary>The groin bone's height above the player body's origin, standing (measured in game: 0.52).</summary>
    public const float GroinBoneHeight = 0.52f;

    /// <summary>The pants' height: from the groin bone (their bottom, where their pivot is) up to the hip.</summary>
    public const float PantsHeight = 0.54f;

    public class Kind
    {
        public string Prefix;
        public float SeatHeight;
        public Vector2[] Slots;
        public bool TwoSided;
        /// <summary>Round (a pouf): the sitter faces straight back the way they came.</summary>
        public bool Round;
        /// <summary>Which way the front is along the object's Blender y: 1 for +y (the builder's furniture), -1 for -y (prop models, which face -Y).</summary>
        public float FrontY = 1f;
    }

    // Longest prefix first: Room_SofaChaise must not be taken for a Room_Sofa.
    private static readonly Kind[] Kinds =
    {
        new Kind
        {
            Prefix = "Room_SofaChaise",
            SeatHeight = 0.42f,
            Slots = new[] { new Vector2(0f, -0.35f) },
        },
        new Kind
        {
            Prefix = "Room_LoungeChair",
            SeatHeight = 0.42f,
            Slots = new[] { new Vector2(0f, -0.12f) },
        },
        new Kind
        {
            Prefix = "Room_Sofa",
            SeatHeight = 0.42f,
            Slots = new[]
            {
                new Vector2(-0.9f, -0.1f),
                new Vector2(0.1f, -0.1f),
                new Vector2(1.1f, -0.1f),
            },
        },
        new Kind
        {
            Prefix = "Room_Pouf",
            SeatHeight = 0.34f,
            Slots = new[] { Vector2.zero },
            TwoSided = true,
            Round = true,
        },
        // The casino's bar stools (assets/casino/bar_stool.fbx): the seat cushion tops out at 0.75, the
        // low back is at +y, so the sitter faces -y, toward the table the stool was turned to.
        new Kind
        {
            Prefix = "Cas_Stool",
            SeatHeight = 0.75f,
            // Toward the back of the seat (its front is -y): from the middle the folded legs reached into the table rail and the sitter looked to be sliding off (in game 2026-12-24).
            Slots = new[] { new Vector2(0f, 0.09f) },
            FrontY = -1f,
        },
        new Kind
        {
            Prefix = "Bench",
            SeatHeight = 0.47f,
            Slots = new[]
            {
                new Vector2(-0.6f, 0f),
                new Vector2(0f, 0f),
                new Vector2(0.6f, 0f),
            },
            TwoSided = true,
        },
    };

    /// <summary>A Seat_&lt;n&gt; marker: one place, on the marker itself.</summary>
    private static readonly Kind MarkerKind = new Kind
    {
        Prefix = MarkerPrefix,
        SeatHeight = 0f,
        Slots = new[] { Vector2.zero },
    };

    /// <summary>A Seat_&lt;n&gt; marker without a _Look: round.</summary>
    private static readonly Kind RoundMarkerKind = new Kind
    {
        Prefix = MarkerPrefix,
        SeatHeight = 0f,
        Slots = new[] { Vector2.zero },
        TwoSided = true,
        Round = true,
    };

    private const string MarkerPrefix = "Seat_";
    private const string LookSuffix = "_Look";

    public class Seat
    {
        public string Id;
        public Transform Root;
        public Kind Kind;
        /// <summary>For a marker seat: the point it faces, or null (round). Null for object seats.</summary>
        public Transform Look;
        /// <summary>A Seat_&lt;n&gt; marker rather than a seat object: no mesh, Root is the seat surface.</summary>
        public bool IsMarker;
    }

    /// <summary>Every seat in the hall, keyed by its path from the hall root.</summary>
    public static Dictionary<string, Seat> Find(GameObject hall)
    {
        var seats = new Dictionary<string, Seat>();
        if (hall == null) return seats;
        var all = hall.GetComponentsInChildren<Transform>(true);
        var looks = new Dictionary<string, Transform>();
        foreach (var t in all)
            if (t.name.StartsWith(MarkerPrefix, StringComparison.Ordinal) && t.name.EndsWith(LookSuffix, StringComparison.Ordinal))
                looks[t.name.Substring(0, t.name.Length - LookSuffix.Length)] = t;
        foreach (var t in all)
        {
            if (t.name.StartsWith(MarkerPrefix, StringComparison.Ordinal))
            {
                if (t.name.EndsWith(LookSuffix, StringComparison.Ordinal)) continue;
                string markerId = PathOf(t, hall.transform);
                if (seats.ContainsKey(markerId)) continue;
                looks.TryGetValue(t.name, out var look);
                seats[markerId] = new Seat
                {
                    Id = markerId,
                    Root = t,
                    Kind = look != null ? MarkerKind : RoundMarkerKind,
                    Look = look,
                    IsMarker = true,
                };
                continue;
            }
            var kind = KindOf(t.name);
            if (kind == null) continue;
            // Only the object that carries the mesh: its children (if any) are parts of it.
            if (t.GetComponent<MeshFilter>() == null) continue;
            string id = PathOf(t, hall.transform);
            if (seats.ContainsKey(id)) continue;
            seats[id] = new Seat { Id = id, Root = t, Kind = kind };
        }
        return seats;
    }

    private static Kind KindOf(string name)
    {
        foreach (var kind in Kinds)
            if (name.StartsWith(kind.Prefix, StringComparison.Ordinal)) return kind;
        return null;
    }

    private static string PathOf(Transform t, Transform root)
    {
        var parts = new List<string>();
        for (var p = t; p != null && p != root; p = p.parent) parts.Add(p.name);
        parts.Reverse();
        return string.Join("/", parts);
    }

    /// <summary>Unity local point for a Blender-frame point on the seat object.</summary>
    /// <summary>
    /// The seat object's own (Unity local) point for a Blender-frame point on it. Halls come two ways: built
    /// with bakeAxisConversion, a Blender (x, y, z) is Unity local (-x, z, -y) and the object's own up is +y;
    /// without it (the hub's bundle since the room props, seen in game 2026-12-24 as a stool turned
    /// (90, 270, 0)), it is (x, y, -z) and the object's own up is -z. The object's axes say which.
    /// </summary>
    private static Vector3 Local(Transform t, float bx, float by, float bz)
    {
        if (Vector3.Dot(t.up, Vector3.up) > 0.7f) return new Vector3(-bx, bz, -by);
        if (Vector3.Dot(-t.forward, Vector3.up) > 0.7f) return new Vector3(bx, by, -bz);
        if (Vector3.Dot(t.forward, Vector3.up) > 0.7f) return new Vector3(bx, -by, bz);
        return new Vector3(-bx, bz, -by);
    }

    /// <summary>The seat's front in world space, flat: Blender +y.</summary>
    public static Vector3 Front(Seat seat)
    {
        Vector3 f = seat.IsMarker
            ? (seat.Look != null ? seat.Look.position - seat.Root.position : Vector3.forward)
            : seat.Root.TransformDirection(Local(seat.Root, 0f, seat.Kind.FrontY, 0f));
        f.y = 0f;
        return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
    }

    /// <summary>World position of slot's hip, standing on the seat surface.</summary>
    public static Vector3 Hip(Seat seat, int slot)
    {
        if (seat.IsMarker) return seat.Root.position + Vector3.up * HipAboveSeat;
        var s = seat.Kind.Slots[slot];
        return seat.Root.TransformPoint(Local(seat.Root, s.x, s.y, seat.Kind.SeatHeight)) + Vector3.up * HipAboveSeat;
    }

    /// <summary>
    /// The floor under the seat (its object origin), for standing up. A marker sits on the seat surface
    /// with no floor known, so it is taken a little under it; the player hovers down from there.
    /// </summary>
    public static float FloorY(Seat seat) => seat.IsMarker ? seat.Root.position.y - 0.3f : seat.Root.position.y;

    /// <summary>
    /// Which way a sitter faces. One-sided seats face their front; two-sided ones face the side the
    /// sitter came from, and a round one straight back the way they came.
    /// </summary>
    public static Vector3 Facing(Seat seat, int slot, Vector3 from)
    {
        Vector3 front = Front(seat);
        if (!seat.Kind.TwoSided) return front;
        Vector3 away = from - Hip(seat, slot);
        away.y = 0f;
        if (seat.Kind.Round)
            return away.sqrMagnitude > 1e-4f ? away.normalized : front;
        return Vector3.Dot(away, front) >= 0f ? front : -front;
    }

    /// <summary>The slot nearest a point (where the player aimed), skipping taken ones; -1 when all are taken.</summary>
    public static int NearestFreeSlot(Seat seat, Vector3 point, Func<int, bool> taken)
    {
        int best = -1;
        float bestDist = float.PositiveInfinity;
        for (int i = 0; i < seat.Kind.Slots.Length; i++)
        {
            if (taken(i)) continue;
            float d = (Hip(seat, i) - point).sqrMagnitude;
            if (d < bestDist)
            {
                bestDist = d;
                best = i;
            }
        }
        return best;
    }
}
