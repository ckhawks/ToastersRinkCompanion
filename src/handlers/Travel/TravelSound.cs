using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The portal countdown's sound, made in code and heard only by the player in the portal (2D, no
/// position). It follows the same progress as the screen effect, so it rises while they stand in the
/// portal and falls back when they step out:
/// - a hum (a soft chord) that gets louder and climbs in pitch;
/// - a shimmer of high bell tones on top, quiet at first and busier near the end;
/// - a whoosh as the screen goes to black, then silence through the join.
/// </summary>
public static class TravelSound
{
    private const int SampleRate = 44100;
    private const float HumSeconds = 2f;
    private const float ShimmerSeconds = 4f;
    private const float WhooshSeconds = 1.4f;

    private static GameObject _host;
    private static AudioSource _hum;
    private static AudioSource _shimmer;
    private static AudioSource _oneShot;
    private static AudioClip _humClip;
    private static AudioClip _shimmerClip;
    private static AudioClip _whooshClip;
    private static float _humBase;
    private static float _shimmerBase;

    /// <summary>progress: 0..1 through the countdown. Starts the loops when needed and stops them at 0.</summary>
    public static void Set(float progress)
    {
        Ensure();
        float p = Mathf.Clamp01(progress);
        if (p <= 0f)
        {
            Stop();
            return;
        }

        if (!_hum.isPlaying) _hum.Play();
        if (!_shimmer.isPlaying) _shimmer.Play();

        _hum.volume = Mathf.Lerp(0.08f, 0.5f, p);
        _hum.pitch = Mathf.Lerp(0.85f, 1.6f, p * p);
        _shimmer.volume = Mathf.Lerp(0f, 0.35f, Mathf.Pow(p, 1.5f));
        _shimmer.pitch = Mathf.Lerp(1f, 1.35f, p);
    }

    /// <summary>The countdown finished: whoosh, and let the loops fade under it.</summary>
    public static void Whoosh()
    {
        Ensure();
        _oneShot.PlayOneShot(_whooshClip, 0.45f);
        _humBase = _hum.volume;
        _shimmerBase = _shimmer.volume;
    }

    /// <summary>Called every frame after the whoosh, with how far the screen has gone to black.</summary>
    public static void FadeOut(float t)
    {
        if (_hum == null) return;
        float k = 1f - Mathf.Clamp01(t);
        _hum.volume = _humBase * k;
        _shimmer.volume = _shimmerBase * k;
        if (k <= 0f) Stop();
    }

    public static void Stop()
    {
        if (_hum != null) _hum.Stop();
        if (_shimmer != null) _shimmer.Stop();
    }

    private static void Ensure()
    {
        if (_host != null) return;

        _humClip ??= Hum();
        _shimmerClip ??= Shimmer();
        _whooshClip ??= WhooshClip();

        _host = new GameObject("TRC_TravelSound");
        Object.DontDestroyOnLoad(_host);
        _hum = Loop(_humClip);
        _shimmer = Loop(_shimmerClip);
        _oneShot = _host.AddComponent<AudioSource>();
        _oneShot.playOnAwake = false;
        _oneShot.spatialBlend = 0f;
    }

    private static AudioSource Loop(AudioClip clip)
    {
        var source = _host.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
        return source;
    }

    // ------------------------------------------------------------------ clips

    /// <summary>A soft A-minor-ish chord with a slow swell. Every frequency makes whole cycles in the loop, so it loops cleanly.</summary>
    private static AudioClip Hum()
    {
        int length = (int)(SampleRate * HumSeconds);
        var data = new float[length];
        // (Hz, level). Frequencies are multiples of 0.5 Hz so they repeat exactly every 2 s.
        (float f, float a)[] voices =
        {
            (110f, 0.35f),
            (110.5f, 0.25f),
            (165f, 0.22f),
            (220f, 0.16f),
            (261.5f, 0.08f),
            (330f, 0.06f),
        };
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)SampleRate;
            float swell = 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * 0.5f * t);
            float s = 0f;
            foreach (var (f, a) in voices) s += a * Mathf.Sin(2f * Mathf.PI * f * t);
            data[i] = s * swell * 0.6f;
        }
        return Make("TRC_TravelHum", data);
    }

    /// <summary>Bell pings on a pentatonic scale, scattered over the loop; tails wrap around so it loops cleanly.</summary>
    private static AudioClip Shimmer()
    {
        int length = (int)(SampleRate * ShimmerSeconds);
        var data = new float[length];
        var rng = new System.Random(4242);
        float[] scale = { 880f, 987.8f, 1108.7f, 1318.5f, 1480f, 1760f, 1975.5f, 2217.5f };
        const int pings = 26;
        const float decay = 0.7f;
        int tail = (int)(SampleRate * decay * 4f);
        for (int n = 0; n < pings; n++)
        {
            int start = rng.Next(length);
            float f = scale[rng.Next(scale.Length)];
            float level = 0.12f + 0.12f * (float)rng.NextDouble();
            for (int j = 0; j < tail; j++)
            {
                float t = j / (float)SampleRate;
                float env = Mathf.Exp(-t / decay) * Mathf.Clamp01(t / 0.004f);
                float s = Mathf.Sin(2f * Mathf.PI * f * t) + 0.3f * Mathf.Sin(2f * Mathf.PI * f * 2.76f * t) * Mathf.Exp(-t / 0.15f);
                data[(start + j) % length] += s * env * level;
            }
        }
        return Make("TRC_TravelShimmer", data);
    }

    /// <summary>Noise through a falling low-pass plus a sinking tone: a soft whoosh down into black.</summary>
    private static AudioClip WhooshClip()
    {
        int length = (int)(SampleRate * WhooshSeconds);
        var data = new float[length];
        var rng = new System.Random(77);
        float low = 0f;
        float phase = 0f;
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / WhooshSeconds;
            float env = Mathf.Clamp01(t / 0.2f) * Mathf.Pow(1f - u, 2f);
            // Cutoff sweeps from bright to dark.
            float cutoff = Mathf.Lerp(4000f, 200f, u);
            float alpha = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / SampleRate);
            float noise = (float)rng.NextDouble() * 2f - 1f;
            low += alpha * (noise - low);
            float f = Mathf.Lerp(420f, 55f, Mathf.Sqrt(u));
            phase += 2f * Mathf.PI * f / SampleRate;
            data[i] = (low * 0.9f + Mathf.Sin(phase) * 0.35f) * env;
        }
        return Make("TRC_TravelWhoosh", data);
    }

    private static AudioClip Make(string name, float[] data)
    {
        float peak = 0f;
        foreach (float v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
        if (peak > 0.95f)
            for (int i = 0; i < data.Length; i++) data[i] *= 0.95f / peak;
        var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
        clip.SetData(data, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return clip;
    }

    public static void Teardown()
    {
        Stop();
        if (_host != null) Object.Destroy(_host);
        _host = null;
        _hum = null;
        _shimmer = null;
        _oneShot = null;
    }
}
