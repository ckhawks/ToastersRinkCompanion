using System;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The measurements of a rink: its boards (a rounded rectangle unless something below says otherwise), its
/// floor, and where its goals and lines go, in meters from center ice. Suite sends the one in use
/// (rink_size); Companion draws it. Turned half round about center ice, every rink but one looks the same,
/// so neither team has it easier; the exception (floorTurned) changes ends.
///
/// The same file is in Suite and Companion, apart from the namespace. Change both together.
/// </summary>
[Serializable]
public class RinkPlan
{
    // How far a goal's origin is behind its goal line.
    private const float GoalOriginBehindLine = 1.1f;

    /// <summary>The game's own rink.</summary>
    public static readonly RinkPlan Full = new()
    {
        halfX = 22.5f,
        halfZ = 45.75f,
        corner = 12.75f,
        goalLineZ = 39.85f,
        blueLineZ = 13.25f,
        spotX = 9.9f,
        spotZ = 29.7f,
        neutralSpotZ = 11f,
        circleRadius = 6.6f,
    };

    /// <summary>Inside of the boards, and the radius of their corners.</summary>
    public float halfX;
    public float halfZ;
    public float corner;

    /// <summary>
    /// Boards that aren't a rectangle: x, z and radius of every corner, in order round the rink
    /// (<see cref="RoundedPolygon"/>). halfX and halfZ still have to be how far they reach.
    /// </summary>
    public float[] corners;

    /// <summary>
    /// A pinch in the middle, or 0: half the width there, the radius of the bulge that makes it, and of the
    /// turn from that back into the sides.
    /// </summary>
    public float waist;
    public float waistBulge;
    public float waistTurn;

    /// <summary>Radius of a round island at center ice, or 0. Faceoffs are beside it.</summary>
    public float island;

    /// <summary>More of them elsewhere: x, z and radius of each.</summary>
    public float[] posts;

    /// <summary>One of <see cref="RinkFloor"/>'s shapes, or null for flat ice, and how much it rises or falls.</summary>
    public string floor;
    public float floorHeight;
    /// <summary>The high end of a floor that has one is red's.</summary>
    public bool floorTurned;

    public float goalLineZ;
    /// <summary>How far to +x the blue goal is; red's is as far to -x.</summary>
    public float goalX;
    public float blueLineZ;
    /// <summary>The faceoff spots in the ends (to the sides of the goal), and the ones between the blue lines (0 for none).</summary>
    public float spotX;
    public float spotZ;
    public float neutralSpotZ;
    public float circleRadius;

    [NonSerialized]
    private HalfpipeShape _shape;

    // Methods, not properties, so they stay out of the message.
    public float ScaleX() => halfX / Full.halfX;

    public float ScaleZ() => halfZ / Full.halfZ;

    public HalfpipeShape Shape() => _shape ??= new HalfpipeShape(this);

    public bool HasFloor() => !string.IsNullOrEmpty(floor);

    /// <summary>The same rink with its floor turned round.</summary>
    public RinkPlan WithFloorTurned()
    {
        var turned = (RinkPlan)MemberwiseClone();
        turned.floorTurned = !floorTurned;
        turned._shape = null;
        return turned;
    }

    /// <summary>Where a goal stands: blue's at this end, 1, and red's at -1.</summary>
    public Vector3 GoalAt(float end)
    {
        float x = end * goalX;
        float z = end * (goalLineZ + GoalOriginBehindLine);
        return new Vector3(x, Shape().FloorAt(x, z), z);
    }

    /// <summary>How far to the side of center ice a faceoff is: 0, or halfway from an island to the boards.</summary>
    public float FaceoffX() => island > 0f ? (island + halfX) / 2f : 0f;

    /// <summary>From the faceoff to the boards on either side of it.</summary>
    public float FaceoffRoom() => island > 0f ? (halfX - island) / 2f : Shape().HalfWidthAt(0f);

    /// <summary>
    /// How far up the ice something can stand against the side boards: at center ice, or past a pinch there.
    /// </summary>
    public float SideSpotZ() => waist > 0f ? (Shape().PinchEnd + halfZ - corner) / 2f : 0f;
}
