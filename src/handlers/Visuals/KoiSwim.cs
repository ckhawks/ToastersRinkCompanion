using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The hub's koi (Sway_Koi_* in the map) swim slow wandering loops inside the fishing water they start in
/// (FishPond's rectangles: the garden pond and the rink koi pond). Each picks a point in its rectangle, glides
/// toward it turning smoothly to face where it's going, idles a moment and picks another, with a slight depth
/// bob and tail wag. Client-side only; MapMotion leaves them alone.
/// </summary>
public static class KoiSwim
{
    private class Koi
    {
        public Transform T;
        public FishPond.Area Area;
        public Quaternion Rest;
        public Vector3 RestFront;
        public float Depth;
        public Vector3 Target;
        public Vector3 Heading;
        public float Speed;
        public float WaitUntil;
        public float Seed;
    }

    private static readonly List<Koi> _koi = new();
    private static KoiRunner _runner;

    public static void Attach(GameObject hall)
    {
        Detach();
        if (hall == null) return;
        var pond = FishPond.Find(hall);
        if (pond == null) return;
        foreach (var t in hall.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Sway_Koi", System.StringComparison.Ordinal)) continue;
            var area = pond.Nearest(t.position);
            if (area == null || area.DistanceOutside(t.position) > 0.5f) continue;
            Vector3 front = Front(t);
            var k = new Koi
            {
                T = t,
                Area = area,
                Rest = t.rotation,
                RestFront = front,
                Depth = t.position.y,
                Heading = front,
                Speed = Random.Range(0.18f, 0.35f),
                Seed = Random.value * 10f,
            };
            k.Target = Pick(k);
            _koi.Add(k);
        }
        if (_koi.Count == 0) return;
        if (_runner == null)
        {
            _runner = new GameObject("KoiSwimRunner").AddComponent<KoiRunner>();
            Object.DontDestroyOnLoad(_runner.gameObject);
        }
        Plugin.Log($"Koi: {_koi.Count} swimming.");
    }

    public static void Detach()
    {
        _koi.Clear();
        if (_runner != null) Object.Destroy(_runner.gameObject);
        _runner = null;
    }

    /// <summary>Which way a prop faces, flat: Blender -Y is Unity local +z with baked axes, local -y without (the hub's bundle).</summary>
    private static Vector3 Front(Transform t)
    {
        Vector3 local = Vector3.Dot(t.up, Vector3.up) > 0.7f ? Vector3.forward : Vector3.down;
        Vector3 f = t.TransformDirection(local);
        f.y = 0f;
        return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
    }

    private static Vector3 Pick(Koi k)
    {
        const float margin = 0.45f;
        var a = k.Area;
        float w = Mathf.Max(0.01f, a.Width - 2f * margin);
        float d = Mathf.Max(0.01f, a.Depth - 2f * margin);
        Vector3 p = a.World(new Vector2(margin + Random.value * w, margin + Random.value * d));
        p.y = k.Depth;
        return p;
    }

    private class KoiRunner : MonoBehaviour
    {
        private void Update()
        {
            float now = Time.time;
            float dt = Time.deltaTime;
            foreach (var k in _koi)
            {
                if (k.T == null) continue;
                Vector3 pos = k.T.position;
                Vector3 to = k.Target - pos;
                to.y = 0f;
                if (now < k.WaitUntil)
                {
                    // Hanging in the water: barely drifting.
                }
                else if (to.magnitude < 0.25f)
                {
                    k.WaitUntil = now + Random.Range(0.5f, 3f);
                    k.Target = Pick(k);
                }
                else
                {
                    // Turn gradually toward the target, then swim along the heading.
                    Vector3 want = to.normalized;
                    k.Heading = Vector3.RotateTowards(k.Heading, want, 1.4f * dt, 0f).normalized;
                    pos += k.Heading * k.Speed * dt;
                }
                pos.y = k.Depth + 0.02f * Mathf.Sin(now * 1.3f + k.Seed);
                k.T.position = pos;
                float yaw = Vector3.SignedAngle(k.RestFront, k.Heading, Vector3.up);
                float wag = 7f * Mathf.Sin(now * (now < k.WaitUntil ? 2f : 6f) + k.Seed);
                k.T.rotation = Quaternion.AngleAxis(yaw + wag, Vector3.up) * k.Rest;
            }
        }
    }
}
