using UnityEngine;
using UnityEngine.Rendering;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Day and night for a hub hall, the same for everyone on the server. Suite sends the day's length and
/// the time of day when it sent it (worked out from the UTC clock, so all hub servers agree); this
/// carries that forward locally, so nothing else needs syncing.
///
/// The map's sun (its one directional light) travels east to west over the day, warm and low at dawn
/// and dusk; at night the same light becomes a dim blue moon on the opposite side of the sky. The
/// ambient light and fog fade from the hall's daytime values (set by HubMapDisplay) toward night.
/// </summary>
public class DayNight : MonoBehaviour
{
    private const float MaxSunElevation = 50f;
    // Night lasts 40% as long as the day: the day is 1 / 1.4 of the cycle, centred on noon.
    private const float NightToDay = 0.4f;
    private const float MoonIntensity = 0.3f;

    private static readonly Color DuskSun = new(1f, 0.55f, 0.3f);
    private static readonly Color Moon = new(0.55f, 0.65f, 1f);
    // Night stays readable indoors: about half the day's ambient, a little bluer, and the hall's own
    // lamps brighten and reach further as the sky darkens.
    private static readonly Color NightSky = new(0.34f, 0.36f, 0.46f);
    private static readonly Color NightEquator = new(0.34f, 0.34f, 0.38f);
    private static readonly Color NightGround = new(0.2f, 0.2f, 0.22f);
    private static readonly Color NightFog = new(0.2f, 0.21f, 0.26f);
    private const float NightLampBoost = 1.8f;
    private const float NightLampReach = 1.25f;
    private static readonly Color DuskTint = new(0.9f, 0.55f, 0.42f);

    private static float _length;
    private static float _phaseAtReceive = 0.5f;
    private static float _receivedAt;

    private Light _sun;
    private Light[] _lamps = new Light[0];
    private float[] _lampIntensity = new float[0];
    private float[] _lampRange = new float[0];
    private float _azimuth;
    private float _sunIntensity;
    private Color _sunColor;
    private Color _sky;
    private Color _equator;
    private Color _ground;
    private Color _fog;

    /// <summary>From the server's hub_map message.</summary>
    public static void Set(float length, float phase)
    {
        _length = Mathf.Max(0f, length);
        _phaseAtReceive = phase;
        _receivedAt = Time.realtimeSinceStartup;
    }

    /// <summary>Time through the cycle, 0 to 1, evenly paced: 0 midnight, 0.5 noon (sunrise and sunset sit
    /// wherever NightToDay puts them; see SunPhase).</summary>
    public static float Phase
    {
        get
        {
            if (_length <= 0f) return 0.5f;
            return Mathf.Repeat(_phaseAtReceive + (Time.realtimeSinceStartup - _receivedAt) / _length, 1f);
        }
    }

    /// <summary>Adds the cycle to a freshly placed map, after its daytime lighting is set. Destroyed along with it.</summary>
    public static void Attach(GameObject map)
    {
        Light sun = null;
        foreach (var light in map.GetComponentsInChildren<Light>(true))
        {
            if (light.type == LightType.Directional)
            {
                sun = light;
                break;
            }
        }
        var cycle = map.AddComponent<DayNight>();
        cycle._sun = sun;
        if (sun != null)
        {
            var forward = sun.transform.forward;
            cycle._azimuth = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            cycle._sunIntensity = sun.intensity;
            cycle._sunColor = sun.color;
        }
        var lamps = new System.Collections.Generic.List<Light>();
        foreach (var light in map.GetComponentsInChildren<Light>(true))
        {
            if (light.type == LightType.Point || light.type == LightType.Spot) lamps.Add(light);
        }
        cycle._lamps = lamps.ToArray();
        cycle._lampIntensity = new float[cycle._lamps.Length];
        cycle._lampRange = new float[cycle._lamps.Length];
        for (int i = 0; i < cycle._lamps.Length; i++)
        {
            cycle._lampIntensity[i] = cycle._lamps[i].intensity;
            cycle._lampRange[i] = cycle._lamps[i].range;
        }
        cycle._sky = RenderSettings.ambientSkyColor;
        cycle._equator = RenderSettings.ambientEquatorColor;
        cycle._ground = RenderSettings.ambientGroundColor;
        cycle._fog = RenderSettings.fogColor;
        Plugin.Log($"DayNight: sun {(sun != null ? sun.name : "none")}, day {_length:0}s, phase {Phase:0.00}.");
    }

    /// <summary>
    /// The clock's phase squeezed so night is shorter than day: the day part of the cycle maps onto
    /// 0.25 to 0.75 (sunrise to sunset) and the night part onto 0.75 to 1.25.
    /// </summary>
    public static float SunPhase(float phase)
    {
        float day = 1f / (1f + NightToDay);
        float sunrise = 0.5f - day / 2f;
        float sinceSunrise = Mathf.Repeat(phase - sunrise, 1f);
        if (sinceSunrise < day) return 0.25f + 0.5f * sinceSunrise / day;
        return Mathf.Repeat(0.75f + 0.5f * (sinceSunrise - day) / (1f - day), 1f);
    }

    private void Update()
    {
        // Always day: leave the authored lighting alone.
        if (_length <= 0f) return;
        float phase = SunPhase(Phase);
        // Elevation follows a sine over the sun's own phase: 0 at sunrise (0.25) and sunset (0.75).
        float elevation = MaxSunElevation * Mathf.Sin((phase - 0.25f) * Mathf.PI * 2f);
        float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-8f, 15f, elevation));
        float dusk = Mathf.Clamp01(1f - Mathf.Abs(elevation) / 14f);

        if (_sun != null)
        {
            // East to west across the day; the moon takes the opposite side.
            // Count the night past 1 instead of wrapping at midnight, so the moon doesn't jump across the sky.
            float unwrapped = phase < 0.25f ? phase + 1f : phase;
            float azimuth = _azimuth + (unwrapped - 0.5f) * 180f;
            bool isDay = elevation >= 0f;
            float lightElevation = isDay ? elevation : -elevation;
            if (!isDay) azimuth += 180f;
            _sun.transform.rotation = Quaternion.Euler(Mathf.Max(lightElevation, 2f), azimuth, 0f);
            float up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 12f, lightElevation));
            if (isDay)
            {
                _sun.intensity = _sunIntensity * up;
                _sun.color = Color.Lerp(DuskSun, _sunColor, Mathf.InverseLerp(2f, 28f, elevation));
            }
            else
            {
                _sun.intensity = MoonIntensity * up;
                _sun.color = Moon;
            }
        }

        float night = 1f - day;
        for (int i = 0; i < _lamps.Length; i++)
        {
            if (_lamps[i] == null) continue;
            _lamps[i].intensity = _lampIntensity[i] * Mathf.Lerp(1f, NightLampBoost, night);
            _lamps[i].range = _lampRange[i] * Mathf.Lerp(1f, NightLampReach, night);
        }

        var tint = Color.Lerp(Color.white, DuskTint, dusk * 0.35f);
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = Color.Lerp(NightSky, _sky, day) * tint;
        RenderSettings.ambientEquatorColor = Color.Lerp(NightEquator, _equator, day) * tint;
        RenderSettings.ambientGroundColor = Color.Lerp(NightGround, _ground, day);
        RenderSettings.fogColor = Color.Lerp(NightFog, _fog, day) * Color.Lerp(Color.white, DuskTint, dusk * 0.5f);
    }
}
