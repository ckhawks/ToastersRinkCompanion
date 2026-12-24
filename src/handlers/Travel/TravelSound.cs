using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The portal countdown's sound, heard only by the player in the portal (2D). It follows the same
/// progress as the screen effect, so it builds while they stand in the portal and winds back down
/// when they step out. TravelSynth makes it live; see there for the layers.
/// </summary>
public static class TravelSound
{
    private static GameObject _host;
    private static AudioSource _source;
    private static TravelSynth _synth;

    /// <summary>progress: 0..1 through the countdown.</summary>
    public static void Set(float progress)
    {
        Ensure();
        _synth.Progress = Mathf.Clamp01(progress);
        _synth.Yanking = false;
        _synth.Volume = 1f;
        if (progress > 0f && !_source.isPlaying) _source.Play();
    }

    /// <summary>
    /// The countdown reached the end: a last quick surge, a cut, then a soft low thump and a short
    /// breath of air. It lasts EndSeconds; the join waits for it, so it all plays before we leave.
    /// </summary>
    public static void Yank()
    {
        if (_synth == null) return;
        _synth.Progress = 1f;
        _synth.Yanking = true;
    }

    /// <summary>How long Yank's sound lasts.</summary>
    public const float EndSeconds = TravelSynth.SurgeSeconds + 0.75f;

    public static void Stop()
    {
        if (_synth == null) return;
        _synth.Volume = 0f;
        _synth.Progress = 0f;
        _synth.Yanking = false;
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
        // A clip keeps the source running; TravelSynth writes over its samples.
        var carrier = AudioClip.Create("TRC_TravelCarrier", 4096, 2, AudioSettings.outputSampleRate, false);
        carrier.SetData(new float[4096 * 2], 0);
        _source.clip = carrier;

        _synth = _host.AddComponent<TravelSynth>();
        _synth.SampleRate = AudioSettings.outputSampleRate;
    }

    public static void Teardown()
    {
        if (_host != null) Object.Destroy(_host);
        _host = null;
        _source = null;
        _synth = null;
    }
}

/// <summary>
/// The portal sound, made on the audio thread. Everything follows the progress (gliding, so nothing
/// steps) and a vortex that spins and pulses faster the further in you are:
/// - body: a low warbling drone underneath;
/// - vortex: a detuned mid chord that pulses and circles around the listener;
/// - suction: filtered air, circling a quarter turn behind, its filter opening as it builds;
/// - dust: many tiny soft grains, sparse at first and denser near the end;
/// - pull: a soft tone rising through the whole countdown.
/// Over the last fifth everything lifts up to a fifth higher. At the end (Yanking) it surges up for a
/// moment and cuts, and a soft low thump and a short breath of air follow, like landing on the other side.
/// </summary>
public class TravelSynth : MonoBehaviour
{
    private const float OutputGain = 0.22f;
    private const int MaxGrains = 48;
    private const float TwoPi = 2f * Mathf.PI;

    public const float SurgeSeconds = 0.25f;

    public volatile float Progress;
    public volatile bool Yanking;
    public volatile float Volume;
    public int SampleRate = 48000;

    // Glided controls.
    private float _p;
    private float _vol;
    private int _yank = -1;
    private float _thump;
    private float _tailA, _tailB;
    private float _come;

    // Oscillator phases (radians).
    private float _body1, _body2;
    private float _vox1, _vox2, _vox3, _voxFifth;
    private float _pull1, _pull2;
    private float _spin, _throb;

    // Filter states.
    private float _bodyA, _bodyB;
    private float _voxA, _voxB;
    private float _airA, _airB, _airC;
    private float _pullA, _pullB;
    private float _dustLA, _dustLB, _dustRA, _dustRB;

    // Grains.
    private readonly float[] _gPhase = new float[MaxGrains];
    private readonly float[] _gStep = new float[MaxGrains];
    private readonly int[] _gAge = new int[MaxGrains];
    private readonly int[] _gLength = new int[MaxGrains];
    private readonly float[] _gAmp = new float[MaxGrains];
    private readonly float[] _gLeft = new float[MaxGrains];
    private readonly float[] _gRight = new float[MaxGrains];
    private int _nextGrain;
    private uint _seed = 0x2545F491u;

    private void OnAudioFilterRead(float[] data, int channels)
    {
        float sr = SampleRate > 0 ? SampleRate : 48000f;
        float inv = 1f / sr;
        float glide = 1f - Mathf.Exp(-1f / (0.03f * sr));
        float comeAlpha = 1f - Mathf.Exp(-TwoPi * 3f * inv);
        float targetP = Progress;
        float targetVol = Volume;
        bool yanking = Yanking;
        if (!yanking) _yank = -1;
        else if (_yank < 0) _yank = 0;

        for (int i = 0; i < data.Length; i += channels)
        {
            _p += (targetP - _p) * glide;
            _vol += (targetVol - _vol) * glide;

            // The end: surge (s 0..1) for SurgeSeconds, then the main layers cut (5 ms, no click).
            float yt = _yank >= 0 ? _yank++ * inv : -1f;
            float surge = yt >= 0f ? Mathf.Clamp01(yt / SurgeSeconds) : 0f;
            float surgeOn = yt >= 0f && yt < SurgeSeconds ? 1f : 0f;
            float layers = yt < 0f ? 1f : yt < SurgeSeconds ? 1f + 0.35f * surge * surge : Mathf.Clamp01(1f - (yt - SurgeSeconds) / 0.005f);
            float p = _p;
            _come += comeAlpha * (Mathf.Pow(p, 0.9f) - _come);
            float come = _come;

            const float bend = 1f;
            float liftAmt = Mathf.Pow(Mathf.Clamp01((p - 0.8f) / 0.2f), 2.2f);
            float lift = Mathf.Pow(1.5f, liftAmt) * (1f + 0.25f * surge * surge * surgeOn);

            _spin = Wrap(_spin + TwoPi * (0.15f + 1.25f * Mathf.Pow(p, 1.3f)) * inv);
            _throb = Wrap(_throb + TwoPi * (1.5f + 7.5f * Mathf.Pow(p, 1.2f)) * inv);

            // Body.
            float f1 = 62f * Mathf.Pow(1.12f, p) * bend;
            _body1 = Wrap(_body1 + TwoPi * f1 * inv);
            _body2 = Wrap(_body2 + TwoPi * f1 * 2.002f * inv);
            float body = Tanh(1.2f * Mathf.Sin(_body1)) + 0.5f * Mathf.Sin(_body2);
            body = Lp2(body, 280f, inv, ref _bodyA, ref _bodyB) * 0.45f * come;

            // Vortex.
            float f2 = 196f * Mathf.Pow(1.25f, p) * lift * bend;
            _vox1 = Wrap(_vox1 + TwoPi * f2 * inv);
            _vox2 = Wrap(_vox2 + TwoPi * f2 * 1.011f * inv);
            _vox3 = Wrap(_vox3 + TwoPi * f2 * 0.9885f * inv);
            _voxFifth = Wrap(_voxFifth + TwoPi * f2 * 1.5f * inv);
            float vox = Mathf.Sin(_vox1) + Mathf.Sin(_vox2) + Mathf.Sin(_vox3) + 0.35f * Mathf.Sin(_voxFifth);
            vox = Lp2(vox, 850f * lift, inv, ref _voxA, ref _voxB);
            vox *= (1f - 0.45f * (0.5f + 0.5f * Mathf.Sin(_throb))) * 0.32f * Mathf.Pow(come, 1.2f);

            // Suction.
            float airHz = (180f + 650f * p) * lift * bend;
            float air = Lp1(Noise(), airHz, inv, ref _airA);
            air = Lp1(air, airHz, inv, ref _airB);
            air = Lp1(air, airHz, inv, ref _airC) * 6f;
            air *= (1f - 0.25f * (0.5f + 0.5f * Mathf.Sin(_throb + 1f))) * 0.32f * Mathf.Pow(come, 1.4f);

            // Pull.
            float f5 = 110f * Mathf.Pow(2f, p) * lift * bend;
            _pull1 = Wrap(_pull1 + TwoPi * f5 * inv);
            _pull2 = Wrap(_pull2 + TwoPi * f5 * 2.003f * inv);
            float pull = Mathf.Sin(_pull1) + 0.3f * Mathf.Sin(_pull2);
            pull = Lp2(pull, 600f * lift, inv, ref _pullA, ref _pullB) * 0.22f * come * come;

            // Dust.
            float dustL = 0f, dustR = 0f;
            if (_vol > 0.99f && p > 0.001f && yt < 0f && --_nextGrain <= 0)
            {
                float rate = 4f + 50f * Mathf.Pow(p, 1.5f);
                _nextGrain = Mathf.Max(1, (int)(sr * -Mathf.Log(Mathf.Max(1e-6f, Random01())) / rate));
                SpawnGrain(sr, p, lift);
            }
            for (int g = 0; g < MaxGrains; g++)
            {
                if (_gLength[g] == 0) continue;
                float w = 0.5f - 0.5f * Mathf.Cos(TwoPi * _gAge[g] / (_gLength[g] - 1));
                float s = Mathf.Sin(_gPhase[g]) * w * _gAmp[g];
                dustL += s * _gLeft[g];
                dustR += s * _gRight[g];
                _gPhase[g] = Wrap(_gPhase[g] + _gStep[g]);
                if (++_gAge[g] >= _gLength[g]) _gLength[g] = 0;
            }
            dustL = Lp2(dustL, 2200f, inv, ref _dustLA, ref _dustLB) * come;
            dustR = Lp2(dustR, 2200f, inv, ref _dustRA, ref _dustRB) * come;

            // Mix, with the vortex and suction circling.
            Pan(0.55f * Mathf.Sin(_spin), out float vl, out float vr);
            Pan(0.6f * Mathf.Sin(_spin - Mathf.PI * 0.5f), out float al, out float ar);
            const float centre = 0.70710678f;
            float left = ((body + pull) * centre + vox * vl + air * al + dustL) * layers;
            float right = ((body + pull) * centre + vox * vr + air * ar + dustR) * layers;

            // Landing: a low thump that drops in pitch, and a short breath of air, from the cut on.
            float lt = yt - SurgeSeconds;
            if (lt >= 0f)
            {
                float thumpHz = 70f * Mathf.Exp(-lt / 0.12f) + 38f;
                _thump = Wrap(_thump + TwoPi * thumpHz * inv);
                float onset = Mathf.Clamp01(lt / 0.004f);
                float thump = Mathf.Sin(_thump) * Mathf.Exp(-lt / 0.18f) * onset * 0.9f;
                float breath = Lp2(Noise(), 900f, inv, ref _tailA, ref _tailB) * Mathf.Exp(-lt / 0.35f) * Mathf.Clamp01(lt / 0.02f) * 1.25f;
                float land = (thump + breath) * centre;
                left += land;
                right += land;
            }
            float gain = OutputGain * _vol;
            left *= gain;
            right *= gain;

            if (channels == 1)
            {
                data[i] = (left + right) * 0.5f;
            }
            else
            {
                data[i] = left;
                data[i + 1] = right;
                for (int c = 2; c < channels; c++) data[i + c] = 0f;
            }
        }
    }

    private void SpawnGrain(float sr, float p, float lift)
    {
        for (int g = 0; g < MaxGrains; g++)
        {
            if (_gLength[g] != 0) continue;
            float f = Mathf.Lerp(700f, 1300f, Random01()) * Mathf.Pow(1.2f, p) * lift;
            _gPhase[g] = 0f;
            _gStep[g] = TwoPi * f / sr;
            _gAge[g] = 0;
            _gLength[g] = (int)(sr * 0.05f);
            _gAmp[g] = Mathf.Lerp(0.3f, 1f, Random01()) * 0.05f;
            Pan(Mathf.Lerp(-0.9f, 0.9f, Random01()), out _gLeft[g], out _gRight[g]);
            return;
        }
    }

    private static void Pan(float angle, out float left, out float right)
    {
        float a = (angle + 1f) * Mathf.PI * 0.25f;
        left = Mathf.Cos(a);
        right = Mathf.Sin(a);
    }

    private static float Lp1(float x, float hz, float inv, ref float state)
    {
        float a = 1f - Mathf.Exp(-TwoPi * hz * inv);
        state += a * (x - state);
        return state;
    }

    private static float Lp2(float x, float hz, float inv, ref float a, ref float b) =>
        Lp1(Lp1(x, hz, inv, ref a), hz, inv, ref b);

    private static float Wrap(float phase) => phase >= TwoPi ? phase - TwoPi : phase;

    private static float Tanh(float x)
    {
        float e = Mathf.Exp(2f * x);
        return (e - 1f) / (e + 1f);
    }

    private float Random01()
    {
        _seed ^= _seed << 13;
        _seed ^= _seed >> 17;
        _seed ^= _seed << 5;
        return (_seed & 0xFFFFFF) / (float)0x1000000;
    }

    /// <summary>Roughly normal noise (sum of uniforms), like the reference's Gaussian.</summary>
    private float Noise() => (Random01() + Random01() + Random01() + Random01() - 2f) * 1.73f;
}
