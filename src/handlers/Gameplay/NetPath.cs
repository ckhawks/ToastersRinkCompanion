using System;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Where Drifting Nets has the nets, as a formula of the time since they set off, so the server and
/// Companion agree without sending positions. Both laps the rink on an oval that breathes in and out,
/// turning as they go. Mirrored, blue is red's exact opposite; in chaos each has its own lap and spin.
///
/// The same file is in Suite and Companion, apart from the namespace. Change both together.
/// </summary>
public class NetPath
{
    // The oval at its widest, on the usual rink. Leaves room for a goalie between the net and the boards.
    private const float HalfX = 16f;
    private const float HalfZ = 34f;
    private const float LapSeconds = 260f;
    // The way from the usual spots onto the oval.
    private const float SetOffSeconds = 25f;
    private const float FullTurn = 2f * Mathf.PI;

    private readonly bool _chaos;
    private readonly float _halfX;
    private readonly float _halfZ;
    private readonly Lap _red;
    private readonly Lap _blue;

    private struct Lap
    {
        public float Direction;
        public float Seconds;
        public float SurgeSeconds;
        public float BreathSeconds;
        public float SwingSeconds;
        public float SpinSeconds;
    }

    /// <summary>The scales are the rink's size over the usual one.</summary>
    public NetPath(int seed, bool chaos, float scaleX, float scaleZ)
    {
        _chaos = chaos;
        _halfX = HalfX * scaleX;
        _halfZ = HalfZ * scaleZ;
        var random = new System.Random(seed);
        _red = Draw(random);
        _blue = Draw(random);
        // Close to the same pace the same way round, chaos would look mirrored for minutes.
        if (_blue.Direction == _red.Direction) _blue.Seconds = _red.Seconds * 0.7f;
    }

    private static Lap Draw(System.Random random)
    {
        float Vary(float seconds) => seconds * (0.85f + 0.3f * (float)random.NextDouble());
        return new Lap
        {
            Direction = random.Next(2) == 0 ? 1f : -1f,
            Seconds = Vary(LapSeconds),
            SurgeSeconds = Vary(120f),
            BreathSeconds = Vary(150f),
            SwingSeconds = Vary(100f),
            SpinSeconds = Vary(150f) * (random.Next(2) == 0 ? 1f : -1f),
        };
    }

    /// <summary>A net's spot on the ice, and the goal's own yaw. Its open side is the goal's back (-Z).</summary>
    public (Vector3 position, float yaw) At(PlayerTeam team, double seconds, Vector3 usualRed)
    {
        bool red = team == PlayerTeam.Red;
        if (seconds < 0) seconds = 0;
        if (!_chaos)
        {
            float breath = 0.7f + 0.3f * Mathf.Cos(Phase(seconds, _red.BreathSeconds));
            float swing = 60f * _red.Direction * Mathf.Sin(Phase(seconds, _red.SwingSeconds));
            var (position, yaw) = Place(Angle(_red, seconds), breath, swing, seconds, usualRed);
            return red ? (position, yaw) : (-position, yaw + 180f);
        }

        float redAngle = Angle(_red, seconds);
        float blueAngle = Angle(_blue, seconds);
        // One is always well inside the other where they pass, and they swap for the next time.
        float inOut = 0.3f * Mathf.Cos((redAngle - blueAngle - Mathf.PI) / 2f);
        Lap lap = red ? _red : _blue;
        float spin = (float)(seconds / lap.SpinSeconds % 1.0) * 360f;
        if (red) return Place(redAngle, 0.68f + inOut, spin, seconds, usualRed);

        // Blue's angle is from its own end, so place it from red's and turn it round.
        var (mirrored, mirroredYaw) = Place(blueAngle, 0.68f - inOut, spin, seconds, usualRed);
        return (-mirrored, mirroredYaw + 180f);
    }

    /// <summary>How far round it is, from its own end.</summary>
    private static float Angle(Lap lap, double seconds) =>
        lap.Direction * ((float)(seconds / lap.Seconds % 2.0) * FullTurn
                         + 0.25f * Mathf.Sin(Phase(seconds, lap.SurgeSeconds)));

    private static float Phase(double seconds, float period) => (float)(seconds / period % 1.0) * FullTurn;

    private (Vector3, float) Place(float angle, float size, float turn, double seconds, Vector3 usual)
    {
        var position = new Vector3(_halfX * size * Mathf.Sin(angle), 0f, -_halfZ * size * Mathf.Cos(angle));
        float settled = Mathf.SmoothStep(0f, 1f, (float)Math.Min(seconds / SetOffSeconds, 1.0));
        position = Vector3.Lerp(usual, position, settled);
        // Open towards center ice, plus the turn.
        return (position, Mathf.Atan2(position.x, position.z) * Mathf.Rad2Deg + turn);
    }
}
