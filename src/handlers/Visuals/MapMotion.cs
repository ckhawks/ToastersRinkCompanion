using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Small ambient movement for custom maps, so a hall doesn't feel frozen. Any object in a map whose name
/// starts with Sway_ moves gently about its own origin, each on its own phase and rhythm:
/// - Sway_Banner...: swings about its pole, only away from the pillar or wall it hangs against (the
///   hall's centre line, x = 0, is the open side), so it never clips back into it;
/// - Sway_Limb...: one limb of a big tree, swaying from its base a little quicker and less than a
///   whole tree, each on its own rhythm, while the trunk (not a Sway_ object) stands still;
/// - Sway_Gdn_Grass... and Sway_Gdn_Lavender... (garden clumps, origin at the base): a quicker, wider
///   flutter, phased by position so gusts roll across a bed instead of every clump moving together;
/// - anything else (small trees): a slow two-axis sway.
/// Objects named Spin_ (the concourse's floating toaster) turn slowly about the vertical and bob.
/// Client-side only: nothing to sync.
/// </summary>
public class MapMotion : MonoBehaviour
{
    private const string SwayPrefix = "Sway_";
    private const float SwayDegrees = 1.6f;
    private const float BannerDegrees = 3f;
    private const float LimbDegrees = 1.1f;
    private const float GrassDegrees = 4f;

    private struct Swayer
    {
        public Transform Transform;
        public Quaternion Rest;
        public float Phase;
        public float SpeedX;
        public float SpeedZ;
        public bool Banner;
        public float Degrees;
        public Vector3 SwingAxis;
    }

    private readonly List<Swayer> _swayers = new();

    private struct Spinner
    {
        public Transform Transform;
        public Vector3 Rest;
        public Quaternion RestRotation;
        public float Phase;
    }

    private readonly List<Spinner> _spinners = new();
    private const float SpinDegreesPerSecond = 24f;
    private const float BobMetres = 0.14f;

    /// <summary>Adds the motion to a freshly placed map. Destroyed along with it.</summary>
    public static void Attach(GameObject map)
    {
        var motion = map.AddComponent<MapMotion>();
        int seed = 0;
        foreach (var t in map.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("Spin_", System.StringComparison.Ordinal))
            {
                motion._spinners.Add(new Spinner { Transform = t, Rest = t.position, RestRotation = t.rotation, Phase = motion._spinners.Count * 1.3f });
                continue;
            }
            if (!t.name.StartsWith(SwayPrefix, System.StringComparison.Ordinal)) continue;
            // Koi swim instead (KoiSwim).
            if (t.name.StartsWith(SwayPrefix + "Koi", System.StringComparison.Ordinal)) continue;
            var r = new System.Random(t.name.GetHashCode() ^ seed++);
            bool banner = t.name.StartsWith(SwayPrefix + "Banner", System.StringComparison.Ordinal);
            bool limb = t.name.StartsWith(SwayPrefix + "Limb", System.StringComparison.Ordinal);
            bool grass = t.name.StartsWith(SwayPrefix + "Gdn_Grass", System.StringComparison.Ordinal)
                || t.name.StartsWith(SwayPrefix + "Gdn_Lavender", System.StringComparison.Ordinal);
            if (grass)
            {
                // Neighbours share most of their phase (a gust travelling along x), plus a little of their own.
                motion._swayers.Add(new Swayer
                {
                    Transform = t,
                    Rest = t.rotation,
                    Phase = t.position.x * 0.45f + t.position.z * 0.2f + (float)r.NextDouble() * 0.8f,
                    SpeedX = 1.6f + (float)r.NextDouble() * 0.8f,
                    SpeedZ = 1.3f + (float)r.NextDouble() * 0.7f,
                    Degrees = GrassDegrees * (0.75f + 0.5f * (float)r.NextDouble()),
                });
                continue;
            }
            // Away from the wall it hangs on: toward the hall's centre line.
            var outward = new Vector3(t.position.x > 0f ? -1f : 1f, 0f, 0f);
            motion._swayers.Add(new Swayer
            {
                Transform = t,
                Rest = t.rotation,
                Phase = (float)r.NextDouble() * 10f,
                SpeedX = (limb ? 0.6f : 0.35f) + (float)r.NextDouble() * (limb ? 0.4f : 0.25f),
                SpeedZ = (limb ? 0.5f : 0.25f) + (float)r.NextDouble() * (limb ? 0.35f : 0.2f),
                Banner = banner,
                Degrees = limb ? LimbDegrees : SwayDegrees,
                // Rotating about outward x up moves the hanging bottom outward for positive angles.
                SwingAxis = Vector3.Cross(outward, Vector3.up).normalized,
            });
        }
        Plugin.Log($"MapMotion: {motion._swayers.Count} swaying objects.");
    }

    private void Update()
    {
        float time = Time.time;
        foreach (var sp in _spinners)
        {
            if (sp.Transform == null) continue;
            sp.Transform.position = sp.Rest + Vector3.up * (BobMetres * Mathf.Sin(time * 1.4f + sp.Phase));
            sp.Transform.rotation = Quaternion.AngleAxis(time * SpinDegreesPerSecond, Vector3.up) * sp.RestRotation
                * Quaternion.Euler(4f * Mathf.Sin(time * 0.9f + sp.Phase), 0f, 3f * Mathf.Cos(time * 1.1f + sp.Phase));
        }
        foreach (var s in _swayers)
        {
            if (s.Transform == null) continue;
            if (s.Banner)
            {
                // A slow swing between hanging straight and a few degrees out, never back toward the wall.
                float wave = 0.5f + 0.5f * (0.8f * Mathf.Sin(time * s.SpeedZ + s.Phase) + 0.2f * Mathf.Sin(time * s.SpeedZ * 2.3f + s.Phase));
                s.Transform.rotation = Quaternion.AngleAxis(BannerDegrees * Mathf.Clamp01(wave), s.SwingAxis) * s.Rest;
                continue;
            }
            // Two slow, unrelated waves per axis so the motion never looks like a metronome.
            float ax = s.Degrees * (0.7f * Mathf.Sin(time * s.SpeedX + s.Phase) + 0.3f * Mathf.Sin(time * s.SpeedX * 2.7f + s.Phase * 1.3f));
            float az = s.Degrees * (0.7f * Mathf.Sin(time * s.SpeedZ + s.Phase * 0.7f) + 0.3f * Mathf.Sin(time * s.SpeedZ * 3.1f + s.Phase));
            s.Transform.rotation = Quaternion.Euler(ax, 0f, az) * s.Rest;
        }
    }
}
