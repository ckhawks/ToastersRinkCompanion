using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The things that can guard a net instead of a goalie: what each is built from and how its parts sit
/// for a given pose of the goalie's body. Everything that moves is packed into that one pose, which
/// the game already syncs, interpolates and replays, so what is drawn is what the server collides with.
///
/// This file is the same in the Suite (src/features/goalies/blockers) and Companion
/// (src/handlers/Props), apart from the namespace. Copy it over after changing it.
/// </summary>
public class BlockerModel
{
    public string Name;

    /// <summary>It turns over forwards, so which way it faces is read from its right hand side.</summary>
    public bool Tumbles;

    public BlockerPart[] Parts;

    public static BlockerModel Find(string name) =>
        All.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    public BlockerPose Read(Vector3 position, Quaternion rotation)
    {
        Vector3 forward = Tumbles ? Vector3.Cross(rotation * Vector3.right, Vector3.up) : rotation * Vector3.forward;
        forward.y = 0f;
        Quaternion facing = Quaternion.LookRotation(forward.sqrMagnitude > 0.0001f ? forward : Vector3.forward);
        Vector3 turned = (Quaternion.Inverse(facing) * rotation).eulerAngles;
        return new BlockerPose
        {
            Position = position,
            Rotation = rotation,
            Facing = facing,
            Pitch = Mathf.DeltaAngle(0f, turned.x),
            Roll = Mathf.DeltaAngle(0f, turned.z),
        };
    }

    private static readonly Color White = new(0.93f, 0.92f, 0.88f);
    private static readonly Color Black = new(0.05f, 0.05f, 0.06f);
    private static readonly Color Steel = new(0.62f, 0.64f, 0.68f);
    private static readonly Color Iron = new(0.13f, 0.14f, 0.16f);
    private static readonly Color Wood = new(0.45f, 0.28f, 0.14f);
    private static readonly Color Crust = new(0.5f, 0.27f, 0.09f);
    private static readonly Color Bread = new(0.93f, 0.72f, 0.4f);
    private static readonly Color Skin = new(0.9f, 0.68f, 0.52f);
    private static readonly Color Hazard = new(0.98f, 0.76f, 0.06f);

    public static readonly BlockerModel[] All =
    {
        new() { Name = "toaster", Parts = Toaster().ToArray() },
        new() { Name = "windmill", Parts = Windmill().ToArray() },
        new() { Name = "wreckingball", Parts = WreckingBall().ToArray() },
        new() { Name = "wall", Parts = Wall().ToArray() },
        new() { Name = "foosball", Tumbles = true, Parts = Foosball().ToArray() },
        new() { Name = "bumper", Parts = Bumper().ToArray() },
    };

    // ── Toaster: the body's height above the ice is how far the toast is out ──

    public const float ToastRise = 0.72f;

    private static IEnumerable<BlockerPart> Toaster()
    {
        yield return BlockerPart.Box(BlockerFrame.Stand, 0f, 0.46f, 0f, 1.35f, 0.8f, 0.62f, Steel, BlockerTouch.Solid).Rounded(0.16f).Shiny(0.8f);
        yield return BlockerPart.Box(BlockerFrame.Stand, 0f, 0.09f, 0f, 1.4f, 0.14f, 0.67f, Black).Rounded(0.05f);
        yield return BlockerPart.Box(BlockerFrame.Stand, 0f, 0.24f, 0f, 1.37f, 0.1f, 0.64f, Color.white).Rounded(0.03f).InTeamColor();
        foreach (float side in new[] { -0.33f, 0.33f })
        {
            yield return BlockerPart.Box(BlockerFrame.Stand, side, 0.86f, 0f, 0.62f, 0.02f, 0.2f, Black);
            yield return BlockerPart.Box(BlockerFrame.Body, side, 0.56f, 0f, 0.58f, 0.75f, 0.13f, Crust, BlockerTouch.Puck).Rounded(0.06f);
            yield return BlockerPart.Box(BlockerFrame.Body, side, 0.56f, 0f, 0.47f, 0.63f, 0.15f, Bread).Rounded(0.05f);
            yield return BlockerPart.Ball(BlockerFrame.Stand, side * 0.75f, 0.62f, 0.27f, 0.24f, Color.white).Shiny(0.8f);
            BlockerPart pupil = BlockerPart.Ball(BlockerFrame.Stand, side * 0.75f, 0.62f, 0.27f, 0.12f, Black).Shiny(0.8f);
            pupil.LooksFrom = 0.09f;
            yield return pupil;
        }

        yield return BlockerPart.Box(BlockerFrame.Stand, 0f, 0.4f, 0.31f, 0.34f, 0.05f, 0.03f, Black).Rounded(0.012f);
        // The lever rides up with the toast.
        BlockerPart lever = BlockerPart.Box(BlockerFrame.Stand, 0f, 0f, 0f, 0.14f, 0.07f, 0.16f, Black).Rounded(0.03f);
        lever.Fit = (BlockerPose pose, ref Vector3 center, ref Vector3 _) => center = new Vector3(0.73f, 0.33f + pose.Position.y * 0.5f, 0f);
        yield return lever;
    }

    // ── Windmill: roll turns the wheel, which stands half in the ice ──

    public const float WheelHeight = 0.85f;
    private const float WheelRadius = 1.75f;

    private static IEnumerable<BlockerPart> Windmill()
    {
        for (int i = 0; i < 4; i++)
        {
            float angle = i * 90f;
            BlockerPart sail = BlockerPart.Box(BlockerFrame.Body, 0f, 1.015f, 0f, 0.54f, 1.47f, 0.14f, White, BlockerTouch.Puck).Rounded(0.05f).Around(angle);
            yield return i % 2 == 0 ? sail.InTeamColor() : sail;
            yield return BlockerPart.Box(BlockerFrame.Body, 0f, WheelRadius * 0.5f, 0.09f, 0.1f, WheelRadius, 0.08f, Wood).Around(angle);
            for (float along = 0.5f; along < WheelRadius; along += 0.35f)
                yield return BlockerPart.Box(BlockerFrame.Body, 0f, along, 0.08f, 0.56f, 0.05f, 0.04f, Wood).Around(angle);
        }

        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, 0f, 0.04f, 0.26f, 0.32f, Wood, BlockerTouch.Puck).Lying(alongDepth: true);
        yield return BlockerPart.Ball(BlockerFrame.Body, 0f, 0f, 0.2f, 0.26f, Hazard).Shiny(0.7f);
        yield return BlockerPart.Box(BlockerFrame.Stand, 0f, WheelHeight * 0.5f, -0.24f, 0.2f, WheelHeight + 0.1f, 0.16f, Wood, BlockerTouch.Post).Rounded(0.03f);
        // The slot it turns in.
        yield return BlockerPart.Box(BlockerFrame.Stand, 0f, 0.004f, 0.03f, 3.1f, 0.012f, 0.32f, Black);
    }

    // ── Wrecking ball: roll swings it from a frame over the net ──

    public const float PivotHeight = 4.15f;
    public const float ChainLength = 3.17f;
    public const float BallRadius = 0.95f;

    private static IEnumerable<BlockerPart> WreckingBall()
    {
        yield return BlockerPart.Ball(BlockerFrame.Body, 0f, -ChainLength, 0f, BallRadius * 2f, Iron, BlockerTouch.Puck).Shiny(0.7f);
        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, -ChainLength, 0f, BallRadius + 0.012f, 0.16f, Color.white).InTeamColor();
        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, -ChainLength + BallRadius, 0f, 0.16f, 0.16f, Steel);
        for (int i = 0; i < 18; i++)
        {
            bool flat = i % 2 == 0;
            yield return BlockerPart.Box(BlockerFrame.Body, 0f, -0.08f - i * 0.125f, 0f, flat ? 0.1f : 0.035f, 0.15f, flat ? 0.035f : 0.1f, Steel).Rounded(0.017f).Shiny(0.7f);
        }

        const float legs = 2.55f;
        foreach (float side in new[] { -legs, legs })
        {
            for (int i = 0; i < 10; i++)
                yield return BlockerPart.Box(BlockerFrame.Stand, side, 0.2f + i * 0.42f, 0f, 0.18f, 0.42f, 0.18f, i % 2 == 0 ? Hazard : Black, BlockerTouch.Post);
            yield return BlockerPart.Box(BlockerFrame.Stand, side, 0.04f, 0f, 0.4f, 0.08f, 0.8f, Iron);
        }

        for (int i = 0; i < 9; i++)
            yield return BlockerPart.Box(BlockerFrame.Stand, (i - 4) * 0.6f, PivotHeight + 0.09f, 0f, 0.6f, 0.2f, 0.2f, i % 2 == 0 ? Hazard : Black);
        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, 0f, 0f, 0.13f, 0.3f, Iron).Lying(alongDepth: true);
    }

    // ── Wall: the body's height is the hole's height, pitch its side, roll its size ──

    public const float WallWidth = 3.34f;
    public const float WallHeight = 1.66f;
    private const float HoleWidth = 1.1f;
    private const float HoleHeight = 0.75f;
    private const float DegreesPerMetre = 25f;
    private const float DegreesPerSize = 30f;

    public static Vector2 HoleSize(float size) => new(HoleWidth * size, HoleHeight * size);

    public static Quaternion HoleRotation(float side, float size) =>
        Quaternion.Euler(side * DegreesPerMetre, 0f, (size - 1f) * DegreesPerSize);

    private static Rect Hole(BlockerPose pose)
    {
        Vector2 size = HoleSize(1f + pose.Roll / DegreesPerSize);
        return new Rect(new Vector2(pose.Pitch / DegreesPerMetre, pose.Position.y) - size * 0.5f, size);
    }

    private static IEnumerable<BlockerPart> Wall()
    {
        const float thick = 0.3f;
        const float half = WallWidth * 0.5f;
        yield return Bricks(hole => Rect.MinMaxRect(-half, 0f, hole.xMin, WallHeight));
        yield return Bricks(hole => Rect.MinMaxRect(hole.xMax, 0f, half, WallHeight));
        yield return Bricks(hole => Rect.MinMaxRect(hole.xMin, 0f, hole.xMax, hole.yMin));
        yield return Bricks(hole => Rect.MinMaxRect(hole.xMin, hole.yMax, hole.xMax, WallHeight));

        // Stands a little into the hole: flush with the cut ends of the bricks, the two flicker.
        const float rim = 0.05f, lip = 0.012f;
        yield return Rim(hole => Rect.MinMaxRect(hole.xMin - rim, hole.yMin - rim, hole.xMin + lip, hole.yMax + rim));
        yield return Rim(hole => Rect.MinMaxRect(hole.xMax - lip, hole.yMin - rim, hole.xMax + rim, hole.yMax + rim));
        yield return Rim(hole => Rect.MinMaxRect(hole.xMin + lip, hole.yMin - rim, hole.xMax - lip, hole.yMin + lip));
        yield return Rim(hole => Rect.MinMaxRect(hole.xMin + lip, hole.yMax - lip, hole.xMax - lip, hole.yMax + rim));

        yield return BlockerPart.Box(BlockerFrame.Stand, 0f, WallHeight + 0.05f, 0f, WallWidth + 0.1f, 0.1f, thick + 0.1f, Color.white).Rounded(0.03f).InTeamColor();

        BlockerPart Bricks(Func<Rect, Rect> piece)
        {
            BlockerPart part = Fitted(piece, thick, White);
            part.Touch = BlockerTouch.Solid;
            part.Brick = true;
            return part;
        }

        BlockerPart Rim(Func<Rect, Rect> piece) => Fitted(piece, thick + 0.06f, Hazard);

        BlockerPart Fitted(Func<Rect, Rect> piece, float depth, Color color)
        {
            BlockerPart part = BlockerPart.Box(BlockerFrame.Stand, 0f, 0f, 0f, 1f, 1f, depth, color);
            part.Fit = (BlockerPose pose, ref Vector3 center, ref Vector3 size) =>
            {
                Rect at = piece(Hole(pose));
                center = at.center;
                size = new Vector3(Mathf.Max(0.001f, at.width), Mathf.Max(0.001f, at.height), depth);
            };
            return part;
        }
    }

    // ── Foosball: three men on a rod that slides and spins ──

    public const float RodHeight = 0.98f;
    public const float ManSpacing = 1.02f;

    private static IEnumerable<BlockerPart> Foosball()
    {
        foreach (float side in new[] { -ManSpacing, 0f, ManSpacing })
        {
            yield return BlockerPart.Box(BlockerFrame.Body, side, 0.02f, 0f, 0.44f, 0.56f, 0.26f, Color.white, BlockerTouch.Puck).Rounded(0.1f).InTeamColor();
            yield return BlockerPart.Box(BlockerFrame.Body, side, 0.05f, 0f, 0.45f, 0.1f, 0.27f, White).Rounded(0.04f);
            yield return BlockerPart.Ball(BlockerFrame.Body, side, 0.46f, 0f, 0.32f, Skin, BlockerTouch.Puck);
            yield return BlockerPart.Ball(BlockerFrame.Body, side, 0.5f, -0.03f, 0.33f, Color.white).InTeamColor();
            yield return BlockerPart.Box(BlockerFrame.Body, side, -0.43f, 0f, 0.34f, 0.42f, 0.18f, White, BlockerTouch.Puck).Rounded(0.06f);
            yield return BlockerPart.Box(BlockerFrame.Body, side, -0.8f, 0.05f, 0.38f, 0.26f, 0.32f, Black, BlockerTouch.Puck).Rounded(0.06f);
            yield return BlockerPart.Box(BlockerFrame.Body, side, -0.93f, 0.05f, 0.05f, 0.05f, 0.42f, Steel).Shiny(0.9f);
        }

        yield return BlockerPart.Drum(BlockerFrame.Body, 0.2f, 0f, 0f, 0.04f, 4.9f, Steel).Lying(alongDepth: false).Shiny(0.9f);
        yield return BlockerPart.Drum(BlockerFrame.Body, 2.75f, 0f, 0f, 0.09f, 0.5f, Black).Lying(alongDepth: false);
        // It rolls from side to side on these with the rod.
        foreach (float side in new[] { -2.2f, 2.2f })
        {
            yield return BlockerPart.Box(BlockerFrame.Stand, side, 0.56f, 0f, 0.1f, 1f, 0.14f, Wood).Rounded(0.03f);
            yield return BlockerPart.Box(BlockerFrame.Stand, side, 0.14f, 0f, 0.12f, 0.1f, 0.7f, Wood).Rounded(0.03f);
            foreach (float depth in new[] { -0.28f, 0.28f })
                yield return BlockerPart.Drum(BlockerFrame.Stand, side, 0.1f, depth, 0.1f, 0.16f, Black).Lying(alongDepth: false);
        }
    }

    // ── Bumper: the body sinks into the ice when it is spent ──

    public const float BumperSunk = 0.85f;

    private static IEnumerable<BlockerPart> Bumper()
    {
        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, 0.6f, 0f, 0.5f, 1.2f, White, BlockerTouch.Solid);
        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, 0.3f, 0f, 0.515f, 0.12f, Color.white).InTeamColor();
        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, 0.6f, 0f, 0.515f, 0.12f, Color.white).InTeamColor();
        BlockerPart ring = BlockerPart.Drum(BlockerFrame.Body, 0f, 1.12f, 0f, 0.62f, 0.14f, Hazard, BlockerTouch.Solid);
        ring.Glow = Charge;
        yield return ring;
        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, 1.32f, 0f, 0.7f, 0.26f, Color.white, BlockerTouch.Solid).InTeamColor().Shiny(0.8f);
        yield return BlockerPart.Drum(BlockerFrame.Body, 0f, 1.46f, 0f, 0.58f, 0.04f, White).Shiny(0.8f);
        BlockerPart lamp = BlockerPart.Ball(BlockerFrame.Body, 0f, 1.44f, 0f, 0.5f, Hazard);
        lamp.Size.y = 0.26f;
        lamp.Glow = Charge;
        yield return lamp;
        yield return BlockerPart.Drum(BlockerFrame.Stand, 0f, 0.004f, 0f, 0.78f, 0.014f, Black);

        // Lit when it is ready to fire.
        static float Charge(BlockerPose pose) => pose.Position.y > -0.12f ? 2f : 0f;
    }
}

/// <summary>What a part moves with.</summary>
public enum BlockerFrame
{
    /// <summary>The body, however it turns.</summary>
    Body,

    /// <summary>The ice below the body, upright and facing out of the net.</summary>
    Stand,
}

public enum BlockerTouch
{
    /// <summary>Only there to be seen.</summary>
    None,
    Puck,

    /// <summary>Pucks and players.</summary>
    Solid,

    /// <summary>Stops pucks like a goal post. Only for parts that never move.</summary>
    Post,
}

public enum BlockerSolid
{
    Box,
    Ball,

    /// <summary>A cylinder standing on its end.</summary>
    Drum,
}

/// <summary>A blocker's body pose, and the turns read back out of it.</summary>
public struct BlockerPose
{
    public Vector3 Position;
    public Quaternion Rotation;
    public Quaternion Facing;
    public float Pitch;
    public float Roll;

    public Vector3 FramePosition(BlockerFrame frame) =>
        frame == BlockerFrame.Body ? Position : new Vector3(Position.x, 0f, Position.z);

    public Quaternion FrameRotation(BlockerFrame frame) => frame == BlockerFrame.Body ? Rotation : Facing;
}

public class BlockerPart
{
    public delegate void Fitting(BlockerPose pose, ref Vector3 center, ref Vector3 size);

    public BlockerFrame Frame;
    public BlockerSolid Shape;
    public BlockerTouch Touch;

    /// <summary>In its frame: x to the right of someone facing out of the net, y up, z out.</summary>
    public Vector3 Center;
    public Quaternion Turn = Quaternion.identity;
    public Vector3 Size;

    /// <summary>For a part that moves or stretches within its frame.</summary>
    public Fitting Fit;

    /// <summary>A pupil: drawn this far out from its centre, towards the puck. Only Companion moves it.</summary>
    public float LooksFrom;

    public Color Color;
    public bool TeamColor;
    public bool Brick;
    public float Rounding;
    public float Smoothness = 0.35f;
    public Func<BlockerPose, float> Glow;

    public static BlockerPart Box(BlockerFrame frame, float x, float y, float z, float width, float height, float depth, Color color, BlockerTouch touch = BlockerTouch.None) =>
        New(BlockerSolid.Box, frame, new Vector3(x, y, z), new Vector3(width, height, depth), color, touch);

    public static BlockerPart Ball(BlockerFrame frame, float x, float y, float z, float diameter, Color color, BlockerTouch touch = BlockerTouch.None) =>
        New(BlockerSolid.Ball, frame, new Vector3(x, y, z), Vector3.one * diameter, color, touch);

    public static BlockerPart Drum(BlockerFrame frame, float x, float y, float z, float radius, float height, Color color, BlockerTouch touch = BlockerTouch.None) =>
        New(BlockerSolid.Drum, frame, new Vector3(x, y, z), new Vector3(radius * 2f, height, radius * 2f), color, touch);

    private static BlockerPart New(BlockerSolid shape, BlockerFrame frame, Vector3 center, Vector3 size, Color color, BlockerTouch touch) =>
        new() { Shape = shape, Frame = frame, Center = center, Size = size, Color = color, Touch = touch };

    public BlockerPart Rounded(float radius)
    {
        Rounding = radius;
        return this;
    }

    public BlockerPart Shiny(float smoothness)
    {
        Smoothness = smoothness;
        return this;
    }

    public BlockerPart InTeamColor()
    {
        TeamColor = true;
        return this;
    }

    /// <summary>Swung about the middle of its frame, like a spoke.</summary>
    public BlockerPart Around(float degrees)
    {
        Turn = Quaternion.Euler(0f, 0f, degrees);
        Center = Turn * Center;
        return this;
    }

    /// <summary>A drum on its side, pointing out of the net or across it.</summary>
    public BlockerPart Lying(bool alongDepth)
    {
        Turn = alongDepth ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.Euler(0f, 0f, 90f);
        return this;
    }

    /// <summary>Where it is in the world, and how big.</summary>
    public void Place(BlockerPose pose, out Vector3 position, out Quaternion rotation, out Vector3 size)
    {
        Vector3 center = Center;
        size = Size;
        Fit?.Invoke(pose, ref center, ref size);
        Quaternion frame = pose.FrameRotation(Frame);
        position = pose.FramePosition(Frame) + frame * center;
        rotation = frame * Turn;
    }

    /// <summary>A cylinder of diameter 1 and height 1.</summary>
    public static Mesh DrumMesh(int sides)
    {
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        Vector3 up = Vector3.up * 0.5f;
        for (int i = 0; i < sides; i++)
        {
            Vector3 a = Rim(i), b = Rim(i + 1);
            Triangle(a - up, a + up, b + up, a, a, b);
            Triangle(a - up, b + up, b - up, a, b, b);
            Triangle(up, b + up, a + up, Vector3.up, Vector3.up, Vector3.up);
            Triangle(-up, a - up, b - up, Vector3.down, Vector3.down, Vector3.down);
        }

        var mesh = new Mesh { name = "Blocker Drum" };
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;

        Vector3 Rim(int i)
        {
            float angle = i * Mathf.PI * 2f / sides;
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 0.5f;
        }

        void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 normalA, Vector3 normalB, Vector3 normalC)
        {
            Add(a, normalA);
            Add(b, normalB);
            Add(c, normalC);
        }

        void Add(Vector3 point, Vector3 normal)
        {
            triangles.Add(points.Count);
            points.Add(point);
            normals.Add(normal.normalized);
        }
    }
}
