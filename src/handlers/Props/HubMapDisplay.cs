using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Shows the trading hub hall the server has loaded (hub_map, { name }): the prefab from
/// assetbundles/hub_&lt;name&gt; at the origin. While it is shown:
/// - the level's hangar, booths, scoreboards, banners, speakers and light fittings are hidden, and so
///   are the rink's boards and glass. The rink's ice and markings stay: the hall's practice rink sits
///   on them, so pucks rest on the real ice and ice reskins still apply.
/// - the goal the hall does not use (the one away from its GoalMarker) is hidden.
/// - the level's realtime lights are off and the ambient light is a sky-to-floor gradient, so the
///   hall's own sun and lamps light it, with a light distance haze. The level's board collider is off,
///   as on the server.
/// An empty name puts everything back.
///
/// A map with a FEAT_KeepHangar marker (the festival world) sits inside the level's own hangar instead
/// of replacing it: the hangar, its lights and the ambient light stay, only the hangar's end doors go
/// (the map brings its own), and there is no hall lighting, fog or HUB label. Toaster DJ does the
/// festival's night look on top.
///
/// A map with a FEAT_OwnLighting marker (the festival world, which rebuilds the hangar itself) has the
/// level's hangar hidden as usual but likewise gets no hall lighting, fog or HUB label.
/// </summary>
public static class HubMapDisplay
{
    public const string MessageType = "hub_map";

    [Serializable]
    public class MapPayload
    {
        public string name;
        public bool wideSync;
    }

    // Children of Level Default that the hall replaces outright.
    private static readonly string[] HiddenLevelParts =
    {
        "Hangar",
        "Spectator Booth",
        "Scoreboard",
        "Banners",
        "Sounds",
        "Lights",
    };

    // Parts of the level's Rink that go; the ice, markings and logo stay.
    private static readonly string[] HiddenRinkParts =
    {
        "Barrier",
        "Board Advertisements",
    };

    private static GameObject _instance;
    private static string _shown = "";
    private static readonly Dictionary<string, AssetBundle> _bundles = new();
    private static readonly List<Renderer> _hiddenRenderers = new();
    private static readonly List<Collider> _disabledColliders = new();
    private static readonly List<Light> _disabledLights = new();
    private static AmbientState? _savedAmbient;

    private struct AmbientState
    {
        public AmbientMode Mode;
        public Color Sky;
        public Color Equator;
        public Color Ground;
        public Color Flat;
        public float Intensity;
        public bool Fog;
        public FogMode FogMode;
        public Color FogColor;
        public float FogDensity;
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<MapPayload>(MessageType, (_, payload) =>
        {
            net.WideSyncClient.OnServerRange(payload.wideSync);
            Show(payload.name);
        });
    }

    public static void Show(string name)
    {
        name = (name ?? "").Trim().ToLowerInvariant();
        if (name == _shown && (_instance != null || name.Length == 0)) return;

        Clear();
        if (name.Length == 0) return;

        if (!_bundles.TryGetValue(name, out var bundle) || bundle == null)
        {
            bundle = PrefabHelper.LoadAssetBundle($"assetbundles/hub_{name}");
            if (bundle == null) return;
            _bundles[name] = bundle;
        }

        var prefab = bundle.LoadAllAssets<GameObject>().FirstOrDefault();
        if (prefab == null)
        {
            Plugin.LogError($"Hub map bundle hub_{name} has no prefab in it.");
            return;
        }

        _instance = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        bool keepHangar = _instance.GetComponentsInChildren<Transform>(true).Any(t => t.name == "FEAT_KeepHangar");
        // A map with its own lighting (the festival world: Toaster DJ does its night look) gets no hall
        // lighting, fog or HUB label; the level's hangar is still hidden unless it is also kept.
        bool ownLighting = keepHangar || _instance.GetComponentsInChildren<Transform>(true).Any(t => t.name == "FEAT_OwnLighting");
        PrepareColliders(_instance);
        FixMaterials(_instance);
        HideLevel(keepHangar);
        if (!ownLighting)
        {
            SetLighting();
            SetFog();
        }
        _shown = name;
        HubHud.Apply(!ownLighting);
        Plugin.Log($"Hub map '{name}' shown; hid {_hiddenRenderers.Count} level renderers.");
    }

    /// <summary>
    /// Same rule as the server: COL_Ice on Ice, every other collider on Boards, each with the physics
    /// material and tag of the level's own ice or board collider ("Soft Collider" lets sticks slide).
    /// </summary>
    private static void PrepareColliders(GameObject hall)
    {
        Collider levelBoards = null;
        Collider levelIce = null;
        foreach (var collider in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
        {
            if (collider.transform.IsChildOf(hall.transform)) continue;
            if (collider.gameObject.name == "Barrier Collider") levelBoards = collider;
            else if (collider.gameObject.name == "Bottom Collider") levelIce = collider;
        }

        int ice = LayerMask.NameToLayer("Ice");
        int boards = LayerMask.NameToLayer("Boards");
        foreach (var collider in hall.GetComponentsInChildren<Collider>(true))
        {
            bool isIce = collider.gameObject.name.StartsWith("COL_Ice", StringComparison.OrdinalIgnoreCase);
            int layer = isIce ? ice : boards;
            if (layer >= 0) collider.gameObject.layer = layer;

            var source = isIce ? levelIce : levelBoards;
            if (source == null) continue;
            collider.sharedMaterial = source.sharedMaterial;
            collider.gameObject.tag = source.gameObject.tag;
        }
    }

    /// <summary>
    /// Bundle materials reference the build project's URP Lit, so swap in the game's. Transparent
    /// materials keep the bundle's shader: the swap breaks them (see the collectibles' glass).
    /// Emission is switched back on after the swap.
    /// </summary>
    private static void FixMaterials(GameObject hall)
    {
        var urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null) return;

        var done = new HashSet<Material>();
        foreach (var renderer in hall.GetComponentsInChildren<Renderer>(true))
        {
            foreach (var mat in renderer.sharedMaterials)
            {
                if (mat == null || !done.Add(mat)) continue;
                if (mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f) continue;
                mat.shader = urpLit;

                // Matte surfaces were built without environment reflections; keep it that way.
                if (mat.HasProperty("_EnvironmentReflections") && mat.GetFloat("_EnvironmentReflections") < 0.5f)
                    mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");

                if (mat.HasProperty("_EmissionColor") && mat.GetColor("_EmissionColor").maxColorComponent > 0.001f)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                }
            }
        }
    }

    private static void HideLevel(bool keepHangar)
    {
        var level = GameObject.Find("Level Default");
        if (level != null)
        {
            foreach (Transform child in level.transform)
            {
                if (keepHangar && (child.name == "Hangar" || child.name.StartsWith("Lights", StringComparison.Ordinal)))
                {
                    // The map keeps the level's hangar and lights; only the hangar's end doors go.
                    if (child.name == "Hangar")
                        foreach (var part in child.GetComponentsInChildren<Transform>(true))
                            if (part.name == "Doors") Hide(part.gameObject);
                }
                else if (HiddenLevelParts.Any(p => child.name.StartsWith(p, StringComparison.Ordinal)))
                {
                    Hide(child.gameObject);
                }
                else if (child.name == "Rink")
                {
                    foreach (var part in child.GetComponentsInChildren<Transform>(true))
                        if (HiddenRinkParts.Any(p => part.name.StartsWith(p, StringComparison.Ordinal)))
                            Hide(part.gameObject);
                }
            }

            foreach (var light in level.GetComponentsInChildren<Light>(true))
            {
                if (keepHangar) break;
                if (!light.enabled || light.bakingOutput.lightmapBakeType == LightmapBakeType.Baked) continue;
                light.enabled = false;
                _disabledLights.Add(light);
            }
        }
        else
        {
            Plugin.LogError("Hub map: no Level Default in the scene; the default rink stays visible.");
        }

        // The goal away from the hall's GoalMarker sits outside the hall walls.
        Transform marker = _instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "GoalMarker");
        if (marker != null)
        {
            foreach (var goal in UnityEngine.Object.FindObjectsByType<Goal>(FindObjectsSortMode.None))
            {
                if (Vector3.Distance(goal.transform.position, marker.position) <= 5f) continue;
                Hide(goal.gameObject);
                // As on the server: the unused goal sits inside the hall's front area, so no colliders.
                foreach (var collider in goal.GetComponentsInChildren<Collider>(true))
                {
                    if (!collider.enabled) continue;
                    collider.enabled = false;
                    _disabledColliders.Add(collider);
                }
            }
        }

        foreach (var collider in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
        {
            if (!collider.enabled || collider.gameObject.name != "Barrier Collider") continue;
            collider.enabled = false;
            _disabledColliders.Add(collider);
        }
    }

    /// <summary>
    /// A sky-to-floor ambient gradient instead of the level's flat grey, so faces read by direction, and
    /// a light distance haze. Real volumetric fog (Toaster DJ's stack) is not wired in yet.
    /// </summary>
    private static void SetLighting()
    {
        _savedAmbient ??= new AmbientState
        {
            Mode = RenderSettings.ambientMode,
            Sky = RenderSettings.ambientSkyColor,
            Equator = RenderSettings.ambientEquatorColor,
            Ground = RenderSettings.ambientGroundColor,
            Flat = RenderSettings.ambientLight,
            Intensity = RenderSettings.ambientIntensity,
            Fog = RenderSettings.fog,
            FogMode = RenderSettings.fogMode,
            FogColor = RenderSettings.fogColor,
            FogDensity = RenderSettings.fogDensity,
        };
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.68f, 0.76f);
        RenderSettings.ambientEquatorColor = new Color(0.47f, 0.48f, 0.5f);
        RenderSettings.ambientGroundColor = new Color(0.27f, 0.27f, 0.29f);
        RenderSettings.ambientIntensity = 1f;

        // A light neutral haze, so the far end of the hall and the sun beams sit in air.
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.56f, 0.59f, 0.64f);
        RenderSettings.fogDensity = 0.011f;
    }

    /// <summary>
    /// Real volumetric fog when it can be set up; the map's faint beam meshes (Sun_Beams) are a stand-in
    /// for when it can't, so they go once the real fog is on, and the distance haze thins out.
    /// </summary>
    private static void SetFog()
    {
        if (!HubVolumetrics.EnableForHall())
        {
            Plugin.Log($"Hub map: no volumetric fog ({HubVolumetrics.Status}); keeping the beam meshes.");
            return;
        }
        foreach (var renderer in _instance.GetComponentsInChildren<Renderer>(true))
            if (renderer.gameObject.name.StartsWith("Sun_Beams", StringComparison.Ordinal))
                renderer.enabled = false;
        RenderSettings.fogDensity = 0.004f;
    }

    private static void Hide(GameObject root)
    {
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled) continue;
            renderer.enabled = false;
            _hiddenRenderers.Add(renderer);
        }
    }

    /// <summary>Whether a hub hall is on screen.</summary>
    public static bool IsShown => _instance != null;

    public static void Clear()
    {
        HubVolumetrics.Disable();
        if (_instance != null) UnityEngine.Object.Destroy(_instance);
        _instance = null;
        _shown = "";

        foreach (var renderer in _hiddenRenderers)
            if (renderer != null) renderer.enabled = true;
        _hiddenRenderers.Clear();

        foreach (var collider in _disabledColliders)
            if (collider != null) collider.enabled = true;
        _disabledColliders.Clear();

        foreach (var light in _disabledLights)
            if (light != null) light.enabled = true;
        _disabledLights.Clear();

        if (_savedAmbient.HasValue)
        {
            var a = _savedAmbient.Value;
            RenderSettings.ambientMode = a.Mode;
            RenderSettings.ambientSkyColor = a.Sky;
            RenderSettings.ambientEquatorColor = a.Equator;
            RenderSettings.ambientGroundColor = a.Ground;
            RenderSettings.ambientLight = a.Flat;
            RenderSettings.ambientIntensity = a.Intensity;
            RenderSettings.fog = a.Fog;
            RenderSettings.fogMode = a.FogMode;
            RenderSettings.fogColor = a.FogColor;
            RenderSettings.fogDensity = a.FogDensity;
            _savedAmbient = null;
        }

        // After the hall is gone, so the phase label stops saying HUB.
        HubHud.Apply(false);
    }

    /// <summary>Plugin disable: remove the hall, show the level again, and unload every hub bundle.</summary>
    public static void Teardown()
    {
        Clear();
        foreach (var bundle in _bundles.Values)
            if (bundle != null) bundle.Unload(true);
        _bundles.Clear();
    }
}
