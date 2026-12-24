using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Melvin dealing at the casino tables (rooms/casino.py places assets/casino/melvin_dealer.fbx as
/// Dealer_BJ&lt;n&gt; and Dealer_P0, parts Body, Head, ArmL, ArmR with their pivots at the neck and shoulders).
///
/// Every dealer breathes and looks at whoever's turn it is (or the table when nobody's). Each card that
/// appears in a casino_table update queues a reach of the right arm toward the seat it went to; a hand
/// paying out opens both arms. All driven from the same table views the panel uses, so everyone sees the
/// same Melvin.
///
/// Arm sign: in Blender a negative turn about the arm's local X raises it forward. The bundle is baked
/// to Unity axes (x flipped, y and z swapped), which makes that a positive turn about local X here;
/// ArmRaiseSign flips it if it turns out the other way in game.
/// </summary>
public static class CasinoDealers
{
    // Seen in game 2026-12-24: +1 swung the arm up beside his head, so a raise is a negative turn here.
    private const float ArmRaiseSign = -1f;

    private class Dealer
    {
        public string TableId;
        public Transform Body;
        public Transform Head;
        public Transform ArmL;
        public Transform ArmR;
        public Quaternion HeadRest;
        public Quaternion ArmLRest;
        public Quaternion ArmRRest;
        public Vector3 BodyRest;
        public readonly Dictionary<int, Transform> Seats = new();
        public Transform Middle;
        public int Turn = -1;
        public readonly Queue<Transform> Deals = new();
        public float GestureStart = -1f;
        public Transform GestureTarget;
        public float CheerUntil;
        public Dictionary<int, int> Counts = new();
        public int DealerCount;
        public float Seed;
    }

    private static readonly Dictionary<string, Dealer> _dealers = new();

    public static void Attach(GameObject hall)
    {
        _dealers.Clear();
        if (hall == null) return;
        var marks = new Dictionary<string, Transform>();
        foreach (var t in hall.GetComponentsInChildren<Transform>(true)) marks[t.name] = t;

        for (int n = 0; n < 8; n++)
        {
            var d = Make(marks, $"Dealer_BJ{n}", $"bj{n}");
            if (d == null) continue;
            for (int m = 0; m < 5; m++)
                if (marks.TryGetValue($"Cas_Stool_BJ{n}_{m}", out var stool)) d.Seats[m] = stool;
            marks.TryGetValue($"Cas_Blackjack_{n}", out d.Middle);
        }
        var p = Make(marks, "Dealer_P0", "poker0");
        if (p != null)
        {
            for (int m = 0; m < 8; m++)
                if (marks.TryGetValue($"Cas_Stool_P_{m}", out var stool)) p.Seats[m] = stool;
            marks.TryGetValue("Cas_Poker_0", out p.Middle);
        }
        if (_dealers.Count > 0) Plugin.Log($"Casino dealers: {_dealers.Count}.");
    }

    private static Dealer Make(Dictionary<string, Transform> marks, string prefix, string tableId)
    {
        if (!marks.TryGetValue(prefix + "_Body", out var body)) return null;
        marks.TryGetValue(prefix + "_Head", out var head);
        marks.TryGetValue(prefix + "_ArmL", out var armL);
        marks.TryGetValue(prefix + "_ArmR", out var armR);
        var d = new Dealer
        {
            TableId = tableId,
            Body = body,
            Head = head,
            ArmL = armL,
            ArmR = armR,
            HeadRest = head != null ? head.localRotation : Quaternion.identity,
            ArmLRest = armL != null ? armL.localRotation : Quaternion.identity,
            ArmRRest = armR != null ? armR.localRotation : Quaternion.identity,
            BodyRest = body.localPosition,
            Seed = UnityEngine.Random.value * 10f,
        };
        _dealers[tableId] = d;
        return d;
    }

    public static void Detach() => _dealers.Clear();

    /// <summary>
    /// Which way a prop faces, flat. Props face Blender -Y; that is Unity local +z in a hall built with
    /// bakeAxisConversion (the object's own up is +y), and local -y in one built without it (own up -z),
    /// as the hub's bundle is (HubSeatLayout.Local).
    /// </summary>
    private static Vector3 Front(Transform t)
    {
        Vector3 local = Vector3.Dot(t.up, Vector3.up) > 0.7f ? Vector3.forward : Vector3.down;
        Vector3 f = t.TransformDirection(local);
        f.y = 0f;
        return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
    }

    /// <summary>A new view of a table: queue a deal toward every seat that got cards, note whose turn it is.</summary>
    public static void OnView(HubCasino.TableView v)
    {
        if (v?.id == null || !_dealers.TryGetValue(v.id, out var d)) return;
        d.Turn = v.turn;

        var counts = new Dictionary<int, int>();
        if (v.seats != null)
            for (int i = 0; i < v.seats.Length; i++)
            {
                var s = v.seats[i];
                if (s == null) continue;
                int c = (s.cards?.Length ?? 0) + (s.hands?.Sum(h => h.cards?.Length ?? 0) ?? 0);
                counts[i] = c;
            }
        int dealerCount = (v.dealer?.Length ?? 0) + (v.board?.Length ?? 0);

        // New cards since the last view, in seat order then the dealer's own.
        foreach (var kv in counts.OrderBy(k => k.Key))
        {
            d.Counts.TryGetValue(kv.Key, out int was);
            for (int i = was; i < kv.Value && i < was + 3; i++)
                if (d.Seats.TryGetValue(kv.Key, out var seat)) d.Deals.Enqueue(seat);
        }
        for (int i = d.DealerCount; i < dealerCount && i < d.DealerCount + 5; i++) d.Deals.Enqueue(d.Middle);
        d.Counts = counts;
        d.DealerCount = dealerCount;

        if (v.seats != null && v.seats.Any(s => s != null && s.net > 0)) d.CheerUntil = Time.time + 1.6f;
    }

    internal static void Tick()
    {
        float t = Time.time;
        foreach (var d in _dealers.Values)
        {
            if (d.Body == null) continue;
            // Breathing.
            d.Body.localPosition = d.BodyRest + Vector3.up * (0.008f * Mathf.Sin(t * 1.7f + d.Seed));

            // Head: toward the seat whose turn it is, else gently scanning the table.
            if (d.Head != null)
            {
                Transform look = d.Turn >= 0 && d.Seats.TryGetValue(d.Turn, out var seat) ? seat : d.GestureTarget;
                Quaternion want = d.HeadRest;
                if (look != null && d.Head.parent != null)
                {
                    Vector3 dir = look.position - d.Head.position;
                    dir.y = 0f;
                    Vector3 fwd = Front(d.Body);
                    fwd.y = 0f;
                    float yaw = Mathf.Clamp(Vector3.SignedAngle(fwd, dir, Vector3.up), -40f, 40f);
                    want = Quaternion.AngleAxis(yaw, d.Head.parent.InverseTransformDirection(Vector3.up)) * d.HeadRest;
                }
                else
                {
                    want = Quaternion.AngleAxis(12f * Mathf.Sin(t * 0.4f + d.Seed), Vector3.up) * d.HeadRest;
                }
                d.Head.localRotation = Quaternion.Slerp(d.Head.localRotation, want, 1f - Mathf.Exp(-6f * Time.deltaTime));
            }

            // Right arm: one reach per queued card, 0.32 s each.
            const float reach = 0.32f;
            if (d.GestureStart < 0f && d.Deals.Count > 0)
            {
                d.GestureTarget = d.Deals.Dequeue();
                d.GestureStart = t;
            }
            float armR = 0f;
            float armL = 0f;
            float swing = 0f;
            if (d.GestureStart >= 0f)
            {
                float f = (t - d.GestureStart) / reach;
                if (f >= 1f)
                {
                    d.GestureStart = -1f;
                }
                else
                {
                    armR = 40f * Mathf.Sin(f * Mathf.PI);
                    if (d.GestureTarget != null)
                    {
                        Vector3 dir = d.GestureTarget.position - d.Body.position;
                        dir.y = 0f;
                        Vector3 fwd = Front(d.Body);
                        fwd.y = 0f;
                        swing = Mathf.Clamp(Vector3.SignedAngle(fwd, dir, Vector3.up), -60f, 60f) * Mathf.Sin(f * Mathf.PI);
                    }
                }
            }
            if (t < d.CheerUntil)
            {
                float c = Mathf.Sin(Mathf.Clamp01((d.CheerUntil - t) / 1.6f) * Mathf.PI);
                armL = Mathf.Max(armL, 70f * c);
                armR = Mathf.Max(armR, 70f * c);
            }
            // A little idle sway so he never freezes.
            float idle = 3f * Mathf.Sin(t * 1.1f + d.Seed);
            if (d.ArmR != null)
            {
                // Raise about the arm's own sideways axis (Blender x is Unity local x either way the hall is built),
                // then turn the raised arm about the real vertical toward the seat.
                Vector3 vertical = d.ArmR.parent != null ? d.ArmR.parent.InverseTransformDirection(Vector3.up) : Vector3.up;
                d.ArmR.localRotation = Quaternion.AngleAxis(swing * 0.5f, vertical) * d.ArmRRest * Quaternion.AngleAxis(ArmRaiseSign * (armR + idle), Vector3.right);
            }
            if (d.ArmL != null)
                d.ArmL.localRotation = d.ArmLRest * Quaternion.AngleAxis(ArmRaiseSign * (armL - idle), Vector3.right);
        }
    }
}
