using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Night lighting for a hub map that brings its own (the festival world), and the knobs behind the F3
/// Lighting tab (shown when lightingDebug is on in the settings file).
///
/// The map's lights are named LIGHT_..._&lt;group&gt;_&lt;n&gt; (path, lot, hall, door, up, moon); each group has an
/// intensity and a range multiplier over the values the map was built with. The rest: ambient, fog, the
/// moon's shadows, URP's per-object light cap and shadow distance, and the star dome (SKY_* renderers).
/// A ZONE_Indoor_x&lt;half&gt;_z&lt;half&gt; marker is a box round the origin where the moon switches off, because the
/// game's hangar walls face inward only and don't block it.
/// Everything set here is undone by <see cref="Detach"/>.
/// </summary>
public static class MapLighting
{
    public static readonly string[] Groups = { "path", "lot", "site", "hall", "door", "up", "deco", "booth", "moon" };

    public static readonly Dictionary<string, float> Intensity = Groups.ToDictionary(g => g, _ => 1f);
    public static readonly Dictionary<string, float> Range = Groups.ToDictionary(g => g, _ => 1f);
    public static float Ambient = 1f;
    public static bool Fog = true;
    public static float FogDensity = 0.006f;
    public static bool MoonShadows = true;
    // On by default: the hangar's walls and roof cast its shadow, and switching the moon at the doorway
    // made the outside snap brighter and darker.
    public static bool MoonIndoors = true;
    public static int PerObjectLights = 8;
    public static float ShadowDistance = 120f;
    public static float Stars = 1f;
    // Test: shadows from the lot and hall spots. The game's URP has extra-light shadows off, so this
    // flips that flag too; if the game's shaders were built without them, nothing shows.
    public static bool ExtraShadows = false;

    /// <summary>Whether a map with its own lighting is on screen; the score, clock and team picker hide meanwhile.</summary>
    public static bool Active { get; private set; }

    private struct LightEntry
    {
        public Light Light;
        public string Group;
        public float Intensity;
        public float Range;
    }

    private static readonly List<LightEntry> _lights = new();
    private static readonly List<(Material material, Color color)> _stars = new();
    private static Color _sky;
    private static Color _equator;
    private static Color _ground;
    private static int? _savedPerObject;
    private static float? _savedShadowDistance;

    private static UniversalRenderPipelineAsset Pipeline =>
        (GraphicsSettings.currentRenderPipeline ?? QualitySettings.renderPipeline) as UniversalRenderPipelineAsset;

    /// <summary>After the night ambient is set: remember the map's lights and stars and apply the knobs.</summary>
    public static void Attach(GameObject map)
    {
        Detach();
        Active = true;
        _sky = RenderSettings.ambientSkyColor;
        _equator = RenderSettings.ambientEquatorColor;
        _ground = RenderSettings.ambientGroundColor;

        foreach (var light in map.GetComponentsInChildren<Light>(true))
        {
            var tokens = light.gameObject.name.Split('_');
            string group = Groups.FirstOrDefault(g => tokens.Contains(g)) ?? "other";
            _lights.Add(new LightEntry { Light = light, Group = group, Intensity = light.intensity, Range = light.range });
        }

        foreach (var renderer in map.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.gameObject.name.StartsWith("SKY_", StringComparison.Ordinal)) continue;
            foreach (var material in renderer.sharedMaterials)
                if (material != null && material.HasProperty("_BaseColor") && _stars.All(s => s.material != material))
                    _stars.Add((material, material.GetColor("_BaseColor")));
        }

        var pipeline = Pipeline;
        if (pipeline != null)
        {
            _savedPerObject = pipeline.maxAdditionalLightsCount;
            _savedShadowDistance = pipeline.shadowDistance;
        }

        var zone = map.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("ZONE_Indoor_", StringComparison.Ordinal));
        if (zone != null && TryZone(zone.name, out float halfX, out float halfZ))
        {
            var sw = map.AddComponent<IndoorMoon>();
            sw.HalfX = halfX;
            sw.HalfZ = halfZ;
        }

        Apply();
        ApplyMinimap();
        Plugin.Log($"MapLighting: {_lights.Count} lights ({string.Join(", ", _lights.GroupBy(l => l.Group).Select(g => $"{g.Key} {g.Count()}"))}), {_stars.Count} star materials.");
    }

    /// <summary>Puts every knob's current value on the scene.</summary>
    public static void Apply()
    {
        if (!Active) return;
        foreach (var entry in _lights)
        {
            if (entry.Light == null) continue;
            entry.Light.intensity = entry.Intensity * Get(Intensity, entry.Group);
            entry.Light.range = entry.Range * Get(Range, entry.Group);
            if (entry.Light.type == LightType.Directional)
                entry.Light.shadows = MoonShadows ? LightShadows.Soft : LightShadows.None;
            else if (entry.Group == "lot" || entry.Group == "hall")
                entry.Light.shadows = ExtraShadows ? LightShadows.Soft : LightShadows.None;
        }

        RenderSettings.ambientSkyColor = _sky * Ambient;
        RenderSettings.ambientEquatorColor = _equator * Ambient;
        RenderSettings.ambientGroundColor = _ground * Ambient;
        RenderSettings.fog = Fog;
        RenderSettings.fogDensity = FogDensity;

        foreach (var (material, color) in _stars)
            if (material != null) material.SetColor("_BaseColor", color * Stars);

        var pipeline = Pipeline;
        if (pipeline != null)
        {
            pipeline.maxAdditionalLightsCount = PerObjectLights;
            pipeline.shadowDistance = ShadowDistance;
            if (ExtraShadows || _savedExtraShadows.HasValue)
            {
                _savedExtraShadows ??= (bool)(ExtraShadowsField?.GetValue(pipeline) ?? false);
                ExtraShadowsField?.SetValue(pipeline, ExtraShadows || _savedExtraShadows.Value);
            }
        }
    }

    private static readonly FieldInfo ExtraShadowsField =
        typeof(UniversalRenderPipelineAsset).GetField("m_AdditionalLightShadowsSupported", BindingFlags.Instance | BindingFlags.NonPublic);
    private static bool? _savedExtraShadows;

    public static void Detach()
    {
        bool was = Active;
        Active = false;
        foreach (var (material, color) in _stars)
            if (material != null) material.SetColor("_BaseColor", color);
        _stars.Clear();
        _lights.Clear();

        var pipeline = Pipeline;
        if (pipeline != null)
        {
            if (_savedPerObject.HasValue) pipeline.maxAdditionalLightsCount = _savedPerObject.Value;
            if (_savedShadowDistance.HasValue) pipeline.shadowDistance = _savedShadowDistance.Value;
            if (_savedExtraShadows.HasValue) ExtraShadowsField?.SetValue(pipeline, _savedExtraShadows.Value);
        }
        _savedExtraShadows = null;
        _savedPerObject = null;
        _savedShadowDistance = null;
        if (was) ApplyMinimap();
    }

    /// <summary>The knobs as one line for the log, to copy into the map build.</summary>
    public static string Describe()
    {
        var sb = new StringBuilder("MapLighting values:");
        foreach (var g in Groups)
            sb.Append(string.Format(CultureInfo.InvariantCulture, " {0} x{1:0.00} r{2:0.00};", g, Get(Intensity, g), Get(Range, g)));
        sb.Append(FormattableString.Invariant($" ambient {Ambient:0.00}; fog {(Fog ? "on" : "off")} {FogDensity:0.0000}; moon shadows {(MoonShadows ? "on" : "off")}, extra shadows {(ExtraShadows ? "on" : "off")}, indoors {(MoonIndoors ? "on" : "off")}; per-object {PerObjectLights}; shadow distance {ShadowDistance:0}; stars {Stars:0.00}"));
        return sb.ToString();
    }

    private static float Get(Dictionary<string, float> d, string group) => d.TryGetValue(group, out float v) ? v : 1f;

    private static bool TryZone(string name, out float halfX, out float halfZ)
    {
        halfX = 0f;
        halfZ = 0f;
        foreach (var token in name.Split('_'))
        {
            if (token.Length < 2) continue;
            if (token[0] == 'x') float.TryParse(token.Substring(1), NumberStyles.Float, CultureInfo.InvariantCulture, out halfX);
            else if (token[0] == 'z') float.TryParse(token.Substring(1), NumberStyles.Float, CultureInfo.InvariantCulture, out halfZ);
        }
        return halfX > 0f && halfZ > 0f;
    }

    /// <summary>Switches the moon off while the camera is inside the indoor zone.</summary>
    private class IndoorMoon : MonoBehaviour
    {
        public float HalfX;
        public float HalfZ;

        private void LateUpdate()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var p = cam.transform.position;
            bool inside = Mathf.Abs(p.x) < HalfX && Mathf.Abs(p.z) < HalfZ && p.y < 14f;
            foreach (var entry in _lights)
                if (entry.Light != null && entry.Group == "moon")
                    entry.Light.enabled = !inside || MoonIndoors;
        }
    }

    // ------------------------------------------------------------------ minimap

    private static readonly MethodInfo ApplyVisibilityMethod =
        typeof(UIView).GetMethod("ApplyVisibility", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static void ApplyMinimap()
    {
        try
        {
            var minimap = compat.UiViews.Get<UIMinimap>();
            if (minimap != null) ApplyVisibilityMethod?.Invoke(minimap, null);
            var gameState = compat.UiViews.Get<UIGameState>();
            if (gameState != null) ApplyVisibilityMethod?.Invoke(gameState, null);
            var teamSelect = compat.UiViews.Get<UITeamSelect>();
            if (teamSelect != null) ApplyVisibilityMethod?.Invoke(teamSelect, null);
        }
        catch (Exception e)
        {
            Plugin.LogError($"MapLighting minimap: {e.Message}");
        }
    }

    /// <summary>No score, clock or HUB label at the festival.</summary>
    [HarmonyPatch(typeof(UIGameState), "ShouldBeVisible", MethodType.Getter)]
    public static class HideGameStatePatch
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (Active) __result = false;
        }
    }

    /// <summary>No team picker at the festival: the server puts everyone on a team as they join.</summary>
    [HarmonyPatch(typeof(UITeamSelect), "ShouldBeVisible", MethodType.Getter)]
    public static class HideTeamSelectPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (Active) __result = false;
        }
    }
}
