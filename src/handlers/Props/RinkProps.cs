using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>Where one copy of a prop goes. The scale is along the prop's own axes, times its prefab's.</summary>
public readonly struct PropSpot
{
    public readonly Vector3 Position;
    public readonly Quaternion Rotation;
    public readonly Vector3 Scale;

    public PropSpot(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        Position = position;
        Rotation = rotation;
        Scale = scale;
    }

    public PropSpot(Vector3 position, Quaternion rotation) : this(position, rotation, Vector3.one)
    {
    }
}

/// <summary>
/// Where the map modifiers' props go on a rink (<see cref="RinkPlan"/>). Most of the prefabs were modeled
/// in place on the usual rink, around center ice, so on another they are shifted from there.
///
/// The same file is in Suite and Companion, apart from the namespace. Change both together.
/// </summary>
public static class RinkProps
{
    // From a portal's origin back to the boards it stands against, and to the field you go through.
    private const float PortalDepth = 3.3f;
    private const float PortalField = 2.3f;
    private const float PortalHalfWidth = 4.6f;
    private const float PortalZ = 20f;
    private const float RampX = 16f;

    public static PropSpot[] GoalWalls(RinkPlan plan) => AtNets(plan, 0f);

    public static PropSpot[] GoalRamps(RinkPlan plan) => AtNets(plan, 0f);

    public static PropSpot[] Dummies(RinkPlan plan) => AtNets(plan, 0f);

    public static PropSpot[] Tarps(RinkPlan plan) => AtNets(plan, -90f);

    /// <summary>Wider than any rink, with a fixed gap in the middle: it fits as it is.</summary>
    public static PropSpot[] CenterWall(RinkPlan plan) => new[]
    {
        new PropSpot(Vector3.zero, Quaternion.Euler(-90f, 0f, 0f)),
    };

    /// <summary>On the blue lines, boards to boards.</summary>
    public static PropSpot[] SpeedBumps(RinkPlan plan) =>
        AtEnds(plan.blueLineZ - RinkPlan.Full.blueLineZ, -90f, new Vector3(plan.ScaleX(), 1f, 1f));

    /// <summary>Thinner on a narrower rink, so there is still a way round them.</summary>
    public static PropSpot[] Pillars(RinkPlan plan) => new[]
    {
        new PropSpot(Vector3.zero, Quaternion.identity, new Vector3(plan.ScaleX(), 1f, plan.ScaleX())),
    };

    public static PropSpot[] Ramps(RinkPlan plan) => new[]
    {
        new PropSpot(new Vector3(-RampX * plan.ScaleX(), 0f, 0f), Quaternion.Euler(-90f, 90f, 0f)),
        new PropSpot(new Vector3(RampX * plan.ScaleX(), 0f, 0f), Quaternion.Euler(-90f, 90f, 0f)),
    };

    /// <summary>Two against the boards, straight across center ice from each other. The first is in red's end.</summary>
    public static PropSpot[] Portals(RinkPlan plan)
    {
        Vector3 at = PortalSpot(plan, PortalDepth, out Vector3 outward);
        return new[]
        {
            new PropSpot(at, Quaternion.LookRotation(-outward)),
            new PropSpot(-at, Quaternion.LookRotation(outward)),
        };
    }

    /// <summary>The middle of the first portal's field; the second's is straight across center ice.</summary>
    public static Vector3 PortalFieldAt(RinkPlan plan) => PortalSpot(plan, PortalDepth - PortalField, out _);

    private static Vector3 PortalSpot(RinkPlan plan, float inward, out Vector3 outward) =>
        AgainstBoards(plan, plan.waist > 0f ? -plan.SideSpotZ() : -PortalZ * plan.ScaleZ(), inward, PortalHalfWidth, out outward);

    /// <summary>A spot at the +x boards this far up the ice, facing them, so something this wide clears them.</summary>
    private static Vector3 AgainstBoards(RinkPlan plan, float z, float inward, float halfWidth, out Vector3 outward)
    {
        HalfpipeShape shape = plan.Shape();
        var boards = new Vector3(shape.HalfWidthAt(z), 0f, z);
        shape.ToWalls(boards - Vector3.right * 0.01f, out outward);

        // Flat against boards that curve, it stands in far enough for its edges to clear them.
        Vector3 along = Vector3.Cross(Vector3.up, outward) * halfWidth;
        float clear = 0f;
        for (int i = 0; i < 4; i++)
        {
            Vector3 back = boards - outward * clear;
            float edge = Mathf.Min(shape.ToWalls(back + along, out _), shape.ToWalls(back - along, out _));
            clear += Mathf.Max(0f, -edge);
        }
        return boards - outward * (inward + clear);
    }

    /// <summary>
    /// A spot against the side boards, near center ice: at +x, or straight across center ice from that. This
    /// far in from them, with room for something this wide, and the way toward them.
    /// </summary>
    public static Vector3 AtSide(RinkPlan plan, float side, float inward, float halfWidth, out Vector3 outward)
    {
        Vector3 spot = AgainstBoards(plan, plan.SideSpotZ(), inward, halfWidth, out outward) * side;
        outward *= side;
        spot.y = plan.Shape().FloorAt(spot.x, spot.z);
        return spot;
    }

    private static PropSpot[] AtNets(RinkPlan plan, float pitch)
    {
        // As modeled, they are at the usual goals.
        Vector3 blue = plan.GoalAt(1f) - RinkPlan.Full.GoalAt(1f);
        Vector3 red = plan.GoalAt(-1f) - RinkPlan.Full.GoalAt(-1f);
        return new[]
        {
            new PropSpot(blue, Quaternion.Euler(pitch, 0f, 0f)),
            new PropSpot(red, Quaternion.Euler(pitch, 180f, 0f)),
        };
    }

    /// <summary>The same prop at both ends, this much farther from center ice than it was modeled.</summary>
    private static PropSpot[] AtEnds(float farther, float pitch, Vector3 scale) => new[]
    {
        new PropSpot(new Vector3(0f, 0f, farther), Quaternion.Euler(pitch, 0f, 0f), scale),
        new PropSpot(new Vector3(0f, 0f, -farther), Quaternion.Euler(pitch, 180f, 0f), scale),
    };
}
