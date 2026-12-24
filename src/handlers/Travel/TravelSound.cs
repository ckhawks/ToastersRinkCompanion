using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The portal countdown's sound, heard only by the player in the portal (2D, no position): an airy
/// rush made live from filtered noise. It follows the same progress as the screen effect, so it rises
/// while they stand in the portal and falls back when they step out:
/// - louder, and the filter opens from a low hush to a bright rush;
/// - slow swells, so it breathes like wind rather than holding one note;
/// - as the screen goes to black it sweeps back down and fades out, with no hit at the end.
/// </summary>
public static class TravelSound
{
    private const float LowHz = 220f;
    private const float HighHz = 2400f;
    private const float EndHz = 110f;

    private static GameObject _host;
    private static AudioSource _source;
    private static TravelNoise _noise;
    private static float _lastLevel;
    private static float _lastCenter = LowHz;

    /// <summary>Off while a sound is being chosen: the filtered-noise rush sounded like static.</summary>
    public static bool Enabled = false;

    /// <summary>progress: 0..1 through the countdown.</summary>
    public static void Set(float progress)
    {
        if (!Enabled) return;
        Ensure();
        float p = Mathf.Clamp01(progress);
        if (p <= 0f)
        {
            _noise.Level = 0f;
            return;
        }
        if (!_source.isPlaying) _source.Play();

        _lastLevel = Mathf.Lerp(0.05f, 0.42f, Mathf.Pow(p, 1.3f));
        _lastCenter = LowHz * Mathf.Pow(HighHz / LowHz, p);
        _noise.Level = _lastLevel;
        _noise.Center = _lastCenter;
        _noise.Resonance = Mathf.Lerp(0.15f, 0.45f, p);
    }

    /// <summary>The screen going to black (t: 0..1): sweep down and fade out.</summary>
    public static void FadeOut(float t)
    {
        if (_noise == null) return;
        float k = 1f - Mathf.Clamp01(t);
        _noise.Level = _lastLevel * k * k;
        _noise.Center = Mathf.Lerp(EndHz, _lastCenter, k);
    }

    public static void Stop()
    {
        if (_noise != null) _noise.Level = 0f;
    }

    private static void Ensure()
    {
        if (_host != null) return;
        _host = new GameObject("TRC_TravelSound");
        Object.DontDestroyOnLoad(_host);

        _source = _host.AddComponent<AudioSource>();
        _source.playOnAwake = false;
        _source.spatialBlend = 0f;
        _source.loop = true;
        // A clip of ones keeps the source running; TravelNoise writes over it.
        var ones = new float[4096];
        for (int i = 0; i < ones.Length; i++) ones[i] = 1f;
        var clip = AudioClip.Create("TRC_TravelCarrier", ones.Length, 1, AudioSettings.outputSampleRate, false);
        clip.SetData(ones, 0);
        _source.clip = clip;

        _noise = _host.AddComponent<TravelNoise>();
        _noise.SampleRate = AudioSettings.outputSampleRate;
    }

    public static void Teardown()
    {
        if (_host != null) Object.Destroy(_host);
        _host = null;
        _source = null;
        _noise = null;
    }
}

/// <summary>
/// Makes the rush on the audio thread: white noise through a band-pass whose centre, level and
/// resonance glide toward what TravelSound sets, plus a low rumble and slow swells.
/// </summary>
public class TravelNoise : MonoBehaviour
{
    public volatile float Level;
    public volatile float Center = 220f;
    public volatile float Resonance = 0.2f;
    public int SampleRate = 48000;

    private float _level;
    private float _center = 220f;
    private float _res = 0.2f;
    private float _low;
    private float _band;
    private float _rumble;
    private float _lfo1;
    private float _lfo2;
    private uint _seed = 0x9E3779B9u;

    private void OnAudioFilterRead(float[] data, int channels)
    {
        float sr = SampleRate > 0 ? SampleRate : 48000f;
        // Glide toward the targets over about 60 ms, so nothing steps or clicks.
        float glide = 1f - Mathf.Exp(-1f / (0.06f * sr));
        float targetLevel = Level;
        float targetCenter = Center;
        float targetRes = Resonance;
        float rumbleAlpha = 1f - Mathf.Exp(-2f * Mathf.PI * 90f / sr);
        float lfoStep1 = 2f * Mathf.PI * 0.55f / sr;
        float lfoStep2 = 2f * Mathf.PI * 1.3f / sr;

        for (int i = 0; i < data.Length; i += channels)
        {
            _level += (targetLevel - _level) * glide;
            _center += (targetCenter - _center) * glide;
            _res += (targetRes - _res) * glide;

            _lfo1 += lfoStep1;
            _lfo2 += lfoStep2;
            if (_lfo1 > 2f * Mathf.PI) _lfo1 -= 2f * Mathf.PI;
            if (_lfo2 > 2f * Mathf.PI) _lfo2 -= 2f * Mathf.PI;
            float swell = 0.7f + 0.2f * Mathf.Sin(_lfo1) + 0.1f * Mathf.Sin(_lfo2);

            float noise = Noise();
            // Chamberlin state-variable band-pass; the centre wobbles a little with the swell.
            float fc = Mathf.Min(_center * (0.85f + 0.3f * swell), sr * 0.2f);
            float f = 2f * Mathf.Sin(Mathf.PI * fc / sr);
            float damp = 2f - 2f * _res;
            float high = noise - _low - damp * _band;
            _band += f * high;
            _low += f * _band;

            _rumble += rumbleAlpha * (noise - _rumble);

            float sample = (_band * 1.8f + _rumble * 4.8f) * _level * swell;
            for (int c = 0; c < channels; c++) data[i + c] = sample;
        }
    }

    private float Noise()
    {
        _seed ^= _seed << 13;
        _seed ^= _seed >> 17;
        _seed ^= _seed << 5;
        return (_seed & 0xFFFFFF) / (float)0x800000 - 1f;
    }
}
