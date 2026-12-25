using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Ice that isn't flat. Skaters hover over whatever is under them and stay upright, so they don't slide on
/// a slope; pucks do, as there is no friction at all. Both nets and the faceoff are on level ice in all of these.
///
/// The same file is in Suite and Companion, apart from the namespace. Change both together.
/// </summary>
public static class RinkFloor
{
    public const string Bowl = "bowl";
    public const string Dome = "dome";
    public const string Banked = "banked";
    public const string Moguls = "moguls";
    public const string Potholes = "potholes";
    public const string Trench = "trench";
    public const string Levels = "levels";

    // How far in from the boards the banks start.
    private const float BankWidth = 7f;
    // From one mogul to the next, along and across.
    private const float MogulSpacing = 5.5f;
    private const float PotholeRadius = 2.6f;

    // One of each pair; the other is straight across center ice.
    private static readonly Vector2[] Holes =
    {
        new(9f, 5f),
        new(-8f, 11f),
        new(6.5f, 18.5f),
    };

    /// <summary>Which way is up on this ice, for something lying on it.</summary>
    public static Vector3 NormalAt(HalfpipeShape shape, float x, float z)
    {
        const float step = 0.05f;
        float acrossX = shape.FloorAt(x + step, z) - shape.FloorAt(x - step, z);
        float acrossZ = shape.FloorAt(x, z + step) - shape.FloorAt(x, z - step);
        return new Vector3(-acrossX, 2f * step, -acrossZ).normalized;
    }

    public static float HeightAt(RinkPlan plan, HalfpipeShape shape, float x, float z)
    {
        float height = plan.floorHeight;
        switch (plan.floor)
        {
            case Bowl:
                return -height * (1f - FromMiddle(plan, x, z));
            case Dome:
                return height * (1f - FromMiddle(plan, x, z));
            case Banked:
            {
                float up = Mathf.Clamp01(1f - shape.ToBoards(new Vector3(x, 0f, z), out _) / BankWidth);
                return height * up * up;
            }
            case Moguls:
            {
                // Both sides of the middle; the lane between them and the ends stay flat.
                float there = Rise(5f, 7.5f, Mathf.Abs(x)) * (1f - Rise(13.5f, 16.5f, Mathf.Abs(z)));
                float turn = 2f * Mathf.PI / MogulSpacing;
                return height * there * (0.5f + 0.5f * Mathf.Cos(turn * x) * Mathf.Cos(turn * z));
            }
            case Potholes:
            {
                float deep = 0f;
                foreach (Vector2 hole in Holes) deep += Dip(x - hole.x, z - hole.y) + Dip(x + hole.x, z + hole.y);
                return -height * deep;
            }
            case Trench:
                return -height * (1f - Rise(4f, 9.5f, Mathf.Abs(x))) * (1f - Rise(14f, 23f, Mathf.Abs(z)));
            case Levels:
            {
                // Two ramps with a landing between them, so the faceoff is level.
                float up = plan.floorTurned ? -z : z;
                return height / 2f * (Rise(-11.5f, -4f, up) + Rise(4f, 11.5f, up));
            }
            default:
                return 0f;
        }
    }

    /// <summary>0 at center ice to 1 well before the boards and the nets.</summary>
    private static float FromMiddle(RinkPlan plan, float x, float z)
    {
        float across = x / plan.halfX;
        float along = z / plan.halfZ;
        return Rise(0.08f, 0.78f, Mathf.Sqrt(across * across + along * along));
    }

    private static float Rise(float from, float to, float at) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, at));

    private static float Dip(float x, float z) => Mathf.Exp(-(x * x + z * z) / (PotholeRadius * PotholeRadius));

    // ------------------------------------------------------------------ mesh

    /// <summary>What part of the plane a grid covers.</summary>
    public enum Part
    {
        /// <summary>The ice, up to the foot of the boards.</summary>
        Ice,
        /// <summary>The ice and some way under the boards, for a collider.</summary>
        IceAndMore,
        /// <summary>Everything but the ice.</summary>
        Outside,
    }

    // Under the boards, so no gap shows between the ice and what is outside.
    private const float BoardsDepth = 0.06f;
    private const float MoreThanIce = 2f;

    /// <summary>
    /// A grid over a rectangle this far from center ice, facing up. On the ice it follows the floor; at the
    /// boards its edge follows them.
    /// </summary>
    public static (List<Vector3> vertices, List<int> triangles) Grid(HalfpipeShape shape, float halfX, float halfZ, float step, Part part)
    {
        int columns = Mathf.CeilToInt(2f * halfX / step) + 1;
        int rows = Mathf.CeilToInt(2f * halfZ / step) + 1;
        var positions = new Vector3[columns * rows];
        var belongs = new bool[positions.Length];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                int i = r * columns + c;
                var at = new Vector3(Mathf.Min(-halfX + c * step, halfX), 0f, Mathf.Min(-halfZ + r * step, halfZ));
                float toBoards = shape.ToBoards(at, out Vector3 outward);
                switch (part)
                {
                    case Part.Ice:
                        belongs[i] = toBoards > 0f;
                        if (toBoards < 0f) at += outward * toBoards;
                        break;
                    case Part.IceAndMore:
                        belongs[i] = toBoards > -MoreThanIce;
                        break;
                    case Part.Outside:
                        belongs[i] = toBoards < -BoardsDepth;
                        if (!belongs[i]) at += outward * (toBoards + BoardsDepth);
                        break;
                }
                if (part != Part.Outside) at.y = shape.FloorAt(at.x, at.z);
                positions[i] = at;
            }
        }

        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        var used = new int[positions.Length];
        for (int r = 0; r < rows - 1; r++)
        {
            for (int c = 0; c < columns - 1; c++)
            {
                int a = r * columns + c;
                int b = a + columns;
                if (!belongs[a] && !belongs[a + 1] && !belongs[b] && !belongs[b + 1]) continue;
                foreach (int i in new[] { a, b, a + 1, a + 1, b, b + 1 })
                {
                    if (used[i] == 0)
                    {
                        vertices.Add(positions[i]);
                        used[i] = vertices.Count;
                    }
                    triangles.Add(used[i] - 1);
                }
            }
        }
        return (vertices, triangles);
    }
}
