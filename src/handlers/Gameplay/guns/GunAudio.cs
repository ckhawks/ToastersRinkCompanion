using UnityEngine;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Pooled 3D one-shots for gun mode. Real clips come from <see cref="GunAssets"/>; when a
/// clip is missing, a gunshot synthesized once at runtime stands in, so a broken install
/// still makes noise.
///
/// The shape is a short broadband crack over a low thump, both decaying exponentially,
/// with the noise run through a one-pole low-pass so it reads as a report rather than
/// static.
/// </summary>
public static class GunAudio
{
    private const int SampleRate = 44100;
    private const float ClipSeconds = 0.45f;
    // Room tails run a few seconds each, so automatic fire keeps many sources busy at once.
    private const int PoolSize = 64;

    private static AudioClip _clip;
    private static AudioSource[] _pool;
    private static int _next;
    private static GameObject _host;

    public static void Play(AudioClip clip, Vector3 position, float pitch, float volume, float maxDistance)
    {
        EnsurePool();
        if (_pool == null) return;

        var source = _pool[_next];
        _next = (_next + 1) % _pool.Length;

        source.clip = clip != null ? clip : _clip;
        source.transform.position = position;
        source.pitch = pitch * Random.Range(0.96f, 1.04f);
        source.volume = volume;
        source.maxDistance = maxDistance;
        source.Play();
    }

    private static AudioSource _ui;
    private static AudioClip _hitTick;
    private static AudioClip _killChime;

    /// <summary>Short high tick when one of your pellets lands on a player. Synthesized, as in boxfps.</summary>
    public static AudioClip HitTick => _hitTick ??= Tones("TRC_HitTick", 0.06f, (2600f, 0f, 55f, 0.6f));

    /// <summary>Two rising notes when you get a kill.</summary>
    public static AudioClip KillChime => _killChime ??= Tones("TRC_KillChime", 0.35f, (1760f, 0f, 14f, 0.45f), (2640f, 0.07f, 12f, 0.45f));

    /// <summary>Plays a sound flat, not placed in the world: hit ticks and your own dry fire.</summary>
    public static void PlayUi(AudioClip clip, float volume)
    {
        if (clip == null) return;

        EnsurePool();
        if (_ui == null) return;

        _ui.PlayOneShot(clip, volume);
    }

    public static void Teardown()
    {
        if (_host != null) Object.Destroy(_host);
        _host = null;
        _pool = null;
        _ui = null;
        _next = 0;

        // The synthesized clips are rebuilt on demand. Null them after destroying: ??= does
        // not see a destroyed Unity object as null.
        if (_clip != null) Object.Destroy(_clip);
        if (_hitTick != null) Object.Destroy(_hitTick);
        if (_killChime != null) Object.Destroy(_killChime);
        _clip = null;
        _hitTick = null;
        _killChime = null;
    }

    /// <summary>Sum of decaying sines: (frequency, start seconds, decay rate, amplitude) each.</summary>
    private static AudioClip Tones(string name, float seconds, params (float Freq, float Start, float Decay, float Amp)[] tones)
    {
        int length = (int)(SampleRate * seconds);
        var data = new float[length];

        foreach (var tone in tones)
        {
            for (int i = (int)(tone.Start * SampleRate); i < length; i++)
            {
                float t = (float)i / SampleRate - tone.Start;
                data[i] += Mathf.Sin(2f * Mathf.PI * tone.Freq * t) * Mathf.Exp(-t * tone.Decay) * tone.Amp;
            }
        }

        // Short fade out so a clipped tail does not click.
        int fade = Mathf.Min(length, (int)(SampleRate * 0.005f));
        for (int i = 0; i < fade; i++) data[length - 1 - i] *= (float)i / fade;

        var clip = AudioClip.Create(name, length, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static void EnsurePool()
    {
        if (_pool != null && _host != null) return;

        _clip ??= BuildClip();

        _host = new GameObject("TRC_GunAudio");
        Object.DontDestroyOnLoad(_host);

        _pool = new AudioSource[PoolSize];
        for (int i = 0; i < PoolSize; i++)
        {
            var go = new GameObject($"GunShot_{i}");
            go.transform.SetParent(_host.transform, false);

            var source = go.AddComponent<AudioSource>();
            source.clip = _clip;
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 4f;
            source.maxDistance = 90f;
            source.volume = 0.55f;
            source.dopplerLevel = 0f;

            _pool[i] = source;
        }

        _ui = _host.AddComponent<AudioSource>();
        _ui.playOnAwake = false;
        _ui.spatialBlend = 0f;
        _ui.volume = 1f;
    }

    private static AudioClip BuildClip()
    {
        int length = (int)(SampleRate * ClipSeconds);
        var data = new float[length];

        var rng = new System.Random(1337);
        float lowPassed = 0f;
        float peak = 0f;

        for (int i = 0; i < length; i++)
        {
            float t = (float)i / SampleRate;

            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lowPassed += (noise - lowPassed) * 0.35f;

            float crack = noise * Mathf.Exp(-t * 90f);
            float body = lowPassed * Mathf.Exp(-t * 14f);
            float thump = Mathf.Sin(2f * Mathf.PI * 62f * t) * Mathf.Exp(-t * 20f);

            float sample = crack * 0.6f + body * 0.9f + thump * 0.8f;
            data[i] = sample;
            peak = Mathf.Max(peak, Mathf.Abs(sample));
        }

        if (peak > 0f)
        {
            for (int i = 0; i < length; i++) data[i] /= peak;
        }

        var clip = AudioClip.Create("TRC_GunShot", length, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
