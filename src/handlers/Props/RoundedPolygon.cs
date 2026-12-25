using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Boards of any shape: straight walls with an arc of its own radius at every corner. The corners are
/// given as x, z, radius, in order round the rink, and may point in as well as out.
///
/// The same file is in Suite and Companion, apart from the namespace. Change both together.
/// </summary>
public class RoundedPolygon
{
    /// <summary>A straight wall, or the arc between two of them. Never changed: physics threads read these.</summary>
    private readonly struct Piece
    {
        public readonly bool IsArc;
        // The wall's start, or the arc's middle.
        public readonly Vector2 At;
        // Along the wall, or from the arc's middle to where it starts.
        public readonly Vector2 Way;
        // Out of the rink, or from the arc's middle to where it ends.
        public readonly Vector2 Other;
        // The wall's length, or the arc's radius.
        public readonly float Size;
        // An arc round a point inside the rink (a corner that points out).
        public readonly bool PointsOut;

        public Piece(bool isArc, Vector2 at, Vector2 way, Vector2 other, float size, bool pointsOut)
        {
            IsArc = isArc;
            At = at;
            Way = way;
            Other = other;
            Size = size;
            PointsOut = pointsOut;
        }
    }

    private readonly Piece[] _pieces;

    public RoundedPolygon(float[] corners)
    {
        int count = corners.Length / 3;
        Vector2 Corner(int i) => new(corners[(i + count) % count * 3], corners[(i + count) % count * 3 + 1]);

        float area = 0f;
        for (int i = 0; i < count; i++) area += Cross(Corner(i), Corner(i + 1));
        // 1 if the corners go round from +x toward +z, which has the rink on the left of every wall.
        float round = Mathf.Sign(area);

        var starts = new Vector2[count];
        var ends = new Vector2[count];
        var arcs = new Piece[count];
        for (int i = 0; i < count; i++)
        {
            Vector2 to = (Corner(i) - Corner(i - 1)).normalized;
            Vector2 from = (Corner(i + 1) - Corner(i)).normalized;
            float radius = corners[i * 3 + 2];
            float turn = Mathf.Atan2(Cross(to, from), Vector2.Dot(to, from));
            float cut = radius * Mathf.Tan(Mathf.Abs(turn) / 2f);
            starts[i] = Corner(i) - to * cut;
            ends[i] = Corner(i) + from * cut;

            bool pointsOut = turn * round > 0f;
            Vector2 middle = starts[i] + new Vector2(-to.y, to.x) * (Mathf.Sign(turn) * radius);
            arcs[i] = new Piece(true, middle, (starts[i] - middle) / radius, (ends[i] - middle) / radius, radius, pointsOut);
        }

        var pieces = new List<Piece>();
        for (int i = 0; i < count; i++)
        {
            pieces.Add(arcs[i]);
            Vector2 wall = starts[(i + 1) % count] - ends[i];
            if (wall.magnitude < 0.01f) continue;
            Vector2 way = wall.normalized;
            pieces.Add(new Piece(false, ends[i], way, new Vector2(way.y, -way.x) * round, wall.magnitude, false));
        }
        _pieces = pieces.ToArray();
    }

    /// <summary>How far in from the nearest wall a point is (negative past it), and the way toward it.</summary>
    public float ToBoards(Vector3 position, out Vector3 outward)
    {
        var at = new Vector2(position.x, position.z);
        float best = float.MaxValue;
        Vector2 way = Vector2.right;
        for (int i = 0; i < _pieces.Length; i++)
        {
            Piece piece = _pieces[i];
            Vector2 from = at - piece.At;
            float toWall;
            Vector2 toward;
            if (piece.IsArc)
            {
                float side = Mathf.Sign(Cross(piece.Way, piece.Other));
                if (Cross(piece.Way, from) * side < 0f || Cross(from, piece.Other) * side < 0f) continue;
                float length = from.magnitude;
                if (length < 0.001f) continue;
                toward = piece.PointsOut ? from / length : from / -length;
                toWall = piece.PointsOut ? piece.Size - length : length - piece.Size;
            }
            else
            {
                float along = Vector2.Dot(from, piece.Way);
                if (along < 0f || along > piece.Size) continue;
                toward = piece.Other;
                toWall = -Vector2.Dot(from, piece.Other);
            }

            if (Mathf.Abs(toWall) >= Mathf.Abs(best)) continue;
            best = toWall;
            way = toward;
        }

        outward = new Vector3(way.x, 0f, way.y);
        return best;
    }

    /// <summary>Points round the foot of the boards, each with the way out of the rink there.</summary>
    public List<(Vector3 board, Vector3 outward)> Outline(System.Func<float, float, int> stepsFor)
    {
        var loop = new List<(Vector3 board, Vector3 outward)>();
        foreach (Piece piece in _pieces)
        {
            if (!piece.IsArc) continue;
            float degrees = Vector2.SignedAngle(piece.Way, piece.Other);
            int steps = stepsFor(piece.Size, Mathf.Abs(degrees));
            for (int i = 0; i <= steps; i++)
            {
                float angle = degrees * i / steps * Mathf.Deg2Rad;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                var way = new Vector2(piece.Way.x * cos - piece.Way.y * sin, piece.Way.x * sin + piece.Way.y * cos);
                Vector2 board = piece.At + way * piece.Size;
                Vector2 outward = piece.PointsOut ? way : -way;
                loop.Add((new Vector3(board.x, 0f, board.y), new Vector3(outward.x, 0f, outward.y)));
            }
        }
        return loop;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
}
