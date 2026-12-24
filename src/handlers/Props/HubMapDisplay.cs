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
/// - the level's reverb zone (the hangar echo) grows to cover the whole hall.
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
        public float dayLength;
        public float dayPhase;
        public string[] portals;
    }

    // The portal hall's servers, in the order Suite sorted them; a change rebuilds the shown hall.
    private static List<PortalLayout.Entry> _portals = new();
    private static string _portalsKey = "";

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

    // Anywhere in the level, for maps with their own lighting (the festival world): the music speakers
    // and scoreboards hang in mid-air once the hangar is gone.
    private static readonly string[] HiddenAnywhereOwnLighting =
    {
        "Speaker",
        "Scoreboard",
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
    private static readonly List<(Renderer renderer, int index)> _unlightmapped = new();
    private static AmbientState? _savedAmbient;

    // The level's Sounds/Audio Reverb Zone (the hangar echo): a 50 m sphere at the rink's centre, which
    // leaves the hall's ends and side rooms dry. Grown to the whole hall while it is shown.
    /// <summary>The hall's own echo zone (ExpandReverb), destroyed with the hall.</summary>
    private static AudioReverbZone _reverbZone;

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
        public Material Skybox;
        public float Reflection;
    }

    // The darkened copy of the level's skybox while a map with its own lighting is shown.
    private static Material _nightSky;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<MapPayload>(MessageType, (_, payload) =>
        {
            // Lets the server send this client chunked positions (net/ChunkSync). Only claimed if the patches work.
            if (net.ChunkSync.SelfTestPassed)
                JsonMessageRouter.SendMessage(net.ChunkSync.CapableMessageType, 0, new { });
            DayNight.Set(payload.dayLength, payload.dayPhase);
            string key = payload.portals == null ? "" : string.Join("|", payload.portals);
            if (key != _portalsKey)
            {
                _portalsKey = key;
                _portals = new List<PortalLayout.Entry>();
                if (payload.portals != null)
                {
                    foreach (var line in payload.portals)
                    {
                        var entry = PortalLayout.Entry.Parse(line);
                        if (entry != null) _portals.Add(entry);
                    }
                }
                // Rebuild a hall that is already up, so its gallery matches the new list.
                if (_instance != null) _shown = "";
            }
            Show(payload.name);
        });
    }

    public static void Show(string name)
    {
        name = (name ?? "").Trim().ToLowerInvariant();
        if (name == _shown && (_instance != null || name.Length == 0)) return;

        Clear();
        if (name.Length == 0) return;

        var bundle = Bundle(name);
        if (bundle == null) return;

        var prefab = bundle.LoadAllAssets<GameObject>().FirstOrDefault();
        if (prefab == null)
        {
            Plugin.LogError($"Hub map bundle hub_{name} has no prefab in it.");
            return;
        }

        _instance = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        // Grow the portal gallery before colliders and materials are prepared, so the clones get both.
        var portalBays = PortalLayout.Apply(_instance, _portals);
        bool keepHangar = _instance.GetComponentsInChildren<Transform>(true).Any(t => t.name == "FEAT_KeepHangar");
        // A map with its own lighting (the festival world: Toaster DJ does its night look) gets no hall
        // lighting, fog or HUB label; the level's hangar is still hidden unless it is also kept.
        bool ownLighting = keepHangar || _instance.GetComponentsInChildren<Transform>(true).Any(t => t.name == "FEAT_OwnLighting");
        PrepareColliders(_instance);
        // After PrepareColliders, which would put the seats' interaction colliders on Boards.
        HubSeats.Attach(_instance);
        FixMaterials(_instance);
        HubWater.Attach(_instance);
        PortalDecor.Apply(_instance, portalBays);
        HubTravel.AddHubPortals(portalBays);
        HoloToaster.Attach(_instance);
        HideLevel(keepHangar, ownLighting);
        HideCrowd();
        if (!ownLighting) SetLighting();
        else
        {
            SetNight();
            DropLevelLightmaps();
        }
        MapMotion.Attach(_instance);
        HubToys.Attach(_instance);
        HubCasino.Attach(_instance);
        HubFishing.Attach(_instance);
        KoiSwim.Attach(_instance);
        CursorRelock.Attach(_instance);
        MemePlacement.Set(FindChild("FEAT_meme"), FindChild("FEAT_meme_facing"));
        MemeDisplay.ApplyPlacement();
        if (!ownLighting) SetFog();
        if (!ownLighting) ExpandReverb();
        if (!ownLighting) DayNight.Attach(_instance);
        else MapLighting.Attach(_instance);
        if (!ownLighting) MoreLightsPerObject();
        _shown = name;
        if (!ownLighting) HubMinimap.Attach(_instance, portalBays);
        HubHud.Apply(!ownLighting);
        HubPuckSilhouette.Refresh();
        // TODO: a hub/festival MOTD of its own in place of none.
        MOTDUI.Hide();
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
            // COL_PuckWall: stops pucks, not players (the game's Goal Frame layer), like the server.
            bool puckWall = collider.gameObject.name.StartsWith("COL_PuckWall", StringComparison.OrdinalIgnoreCase);
            // COL_PlayerWall: stops players, not pucks (the game's Zone layer), like the server.
            bool playerWall = collider.gameObject.name.StartsWith("COL_PlayerWall", StringComparison.OrdinalIgnoreCase);
            int layer = isIce ? ice : puckWall ? LayerMask.NameToLayer("Goal Frame") : playerWall ? LayerMask.NameToLayer("Zone") : boards;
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
    public static void FixMaterials(GameObject hall)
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
                if (mat.HasProperty("_SpecularHighlights") && mat.GetFloat("_SpecularHighlights") < 0.5f)
                    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");

                if (mat.HasProperty("_EmissionColor") && mat.GetColor("_EmissionColor").maxColorComponent > 0.001f)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                }
            }
        }
    }

    private static void HideLevel(bool keepHangar, bool ownLighting)
    {
        var level = GameObject.Find("Level Default");
        if (ownLighting)
        {
            // Anywhere in the scene, not only the level: the speakers aren't all under it.
            foreach (var renderer in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!renderer.enabled || renderer.transform.IsChildOf(_instance.transform)) continue;
                for (var t = renderer.transform; t != null; t = t.parent)
                {
                    if (!HiddenAnywhereOwnLighting.Any(p => t.name.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    renderer.enabled = false;
                    _hiddenRenderers.Add(renderer);
                    break;
                }
            }
        }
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
                    // As on the server: their colliders would stand invisibly in the hall's rooms.
                    foreach (var collider in child.GetComponentsInChildren<Collider>(true))
                    {
                        if (!collider.enabled) continue;
                        collider.enabled = false;
                        _disabledColliders.Add(collider);
                    }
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
    private static void SaveAmbient()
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
            Skybox = RenderSettings.skybox,
            Reflection = RenderSettings.reflectionIntensity,
        };
    }

    private static int? _savedLightsPerObject;

    /// <summary>
    /// The game's URP lights each object with at most 4 extra lights, ranked again as the view moves, so a big
    /// ground mesh under more lamps than that (the fishing garden's) lit only from some angles (in game
    /// 2026-12-24). 8 is forward rendering's most. Undone with the map.
    /// </summary>
    private static void MoreLightsPerObject()
    {
        var pipeline = (GraphicsSettings.currentRenderPipeline ?? QualitySettings.renderPipeline) as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
        if (pipeline == null) return;
        _savedLightsPerObject ??= pipeline.maxAdditionalLightsCount;
        pipeline.maxAdditionalLightsCount = 8;
        Plugin.Log($"Hub lights: up to {pipeline.maxAdditionalLightsCount} per object (was {_savedLightsPerObject}).");
    }

    private static void RestoreLightsPerObject()
    {
        if (!_savedLightsPerObject.HasValue) return;
        var pipeline = (GraphicsSettings.currentRenderPipeline ?? QualitySettings.renderPipeline) as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
        if (pipeline != null) pipeline.maxAdditionalLightsCount = _savedLightsPerObject.Value;
        _savedLightsPerObject = null;
    }

    private static void SetLighting()
    {
        SaveAmbient();
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.78f, 0.82f, 0.9f);
        RenderSettings.ambientEquatorColor = new Color(0.6f, 0.6f, 0.62f);
        RenderSettings.ambientGroundColor = new Color(0.36f, 0.36f, 0.38f);
        RenderSettings.ambientIntensity = 1f;

        // A light neutral haze, so the far end of the hall and the sun beams sit in air.
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.56f, 0.59f, 0.64f);
        RenderSettings.fogDensity = 0.011f;
    }

    /// <summary>
    /// The level's ice and markings carry baked daylight in their lightmaps, which glares in a night map.
    /// Off the lightmap they are lit like everything else: the map's lights and ambient.
    /// </summary>
    private static void DropLevelLightmaps()
    {
        var level = GameObject.Find("Level Default");
        if (level == null) return;
        foreach (var renderer in level.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled || renderer.lightmapIndex < 0 || renderer.lightmapIndex >= 0xFFFE) continue;
            _unlightmapped.Add((renderer, renderer.lightmapIndex));
            renderer.lightmapIndex = -1;
        }
    }

    /// <summary>
    /// Night for a map with its own lighting (the festival world): black sky, dim blue ambient, little
    /// reflection and a dark haze, set on every show, so whatever the last server left (the hub's
    /// daylight, its day/night cycle) doesn't carry over. The map's own lamps and moon do the rest;
    /// Toaster DJ may darken the fog further for its show.
    /// </summary>
    private static void SetNight()
    {
        SaveAmbient();
        RenderSettings.ambientMode = AmbientMode.Trilight;
        // Low: indoors (in the hangar's moon shadow) this is all there is besides the show. Outdoors the
        // moon and the lamps light the walk.
        RenderSettings.ambientSkyColor = new Color(0.04f, 0.045f, 0.07f);
        RenderSettings.ambientEquatorColor = new Color(0.026f, 0.028f, 0.037f);
        RenderSettings.ambientGroundColor = new Color(0.012f, 0.012f, 0.015f);
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.reflectionIntensity = 0.2f;

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.012f, 0.014f, 0.022f);
        RenderSettings.fogDensity = 0.006f;

        var day = _savedAmbient.Value.Skybox;
        if (day != null && _nightSky == null)
        {
            _nightSky = new Material(day);
            if (_nightSky.HasProperty("_Exposure")) _nightSky.SetFloat("_Exposure", 0f);
            if (_nightSky.HasProperty("_SunSize")) _nightSky.SetFloat("_SunSize", 0f);
            if (_nightSky.HasProperty("_SkyTint")) _nightSky.SetColor("_SkyTint", Color.black);
            if (_nightSky.HasProperty("_GroundColor")) _nightSky.SetColor("_GroundColor", Color.black);
        }
        if (_nightSky != null) RenderSettings.skybox = _nightSky;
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

    /// <summary>
    /// Grows the level's reverb zone to reach the hall's farthest corner, full reverb all the way out
    /// (the level has min and max distance both 50 m, a hard edge). The hall's colliders give its extent;
    /// renderers would take in the sky and the sun.
    /// </summary>
    /// <summary>
    /// The level's echo is one reverb zone, 50 m round the rink. The hall reaches far past that (the
    /// promenade, the portal hall), so a zone of the same sound is put at the middle of everything the
    /// hall draws or collides with, reaching a little past its furthest corner. The level's own zone
    /// is left as it is.
    /// </summary>
    private static void ExpandReverb()
    {
        var level = GameObject.Find("Level Default");
        var zone = level != null ? level.GetComponentInChildren<AudioReverbZone>(true) : null;
        if (zone == null)
        {
            Plugin.Log("Hub map: no reverb zone in the level; the hall keeps the level's echo area.");
            return;
        }

        bool any = false;
        var extent = new Bounds();
        void Add(Bounds b)
        {
            if (b.size == Vector3.zero) return;
            if (!any) extent = b;
            else extent.Encapsulate(b);
            any = true;
        }
        foreach (var collider in _instance.GetComponentsInChildren<Collider>(true)) Add(collider.bounds);
        foreach (var renderer in _instance.GetComponentsInChildren<Renderer>(true)) Add(renderer.bounds);
        if (!any) return;

        float reach = extent.extents.magnitude + 5f;
        var go = new GameObject("HubReverbZone");
        go.transform.position = extent.center;
        var hub = go.AddComponent<AudioReverbZone>();
        hub.reverbPreset = zone.reverbPreset;
        if (zone.reverbPreset == AudioReverbPreset.User)
        {
            hub.room = zone.room;
            hub.roomHF = zone.roomHF;
            hub.roomLF = zone.roomLF;
            hub.decayTime = zone.decayTime;
            hub.decayHFRatio = zone.decayHFRatio;
            hub.reflections = zone.reflections;
            hub.reflectionsDelay = zone.reflectionsDelay;
            hub.reverb = zone.reverb;
            hub.reverbDelay = zone.reverbDelay;
            hub.HFReference = zone.HFReference;
            hub.LFReference = zone.LFReference;
            hub.diffusion = zone.diffusion;
            hub.density = zone.density;
        }
        hub.minDistance = reach;
        hub.maxDistance = reach;
        _reverbZone = hub;
        Plugin.Log($"Hub map: reverb zone at {extent.center}, reach {reach:F0} m (hall {extent.size}), preset {zone.reverbPreset}.");
    }

    /// <summary>
    /// The game's crowd sits in the stands the hall replaces. Reskin Loader's crowd setting hid it
    /// for players who had that turned off; everyone else saw spectators floating in the hall.
    /// </summary>
    private static void HideCrowd()
    {
        if (_instance == null) return;
        foreach (var member in UnityEngine.Object.FindObjectsByType<CrowdMember>(FindObjectsSortMode.None))
        {
            if (member != null && !member.transform.IsChildOf(_instance.transform)) Hide(member.gameObject);
        }
    }

    /// <summary>Crowd members can spawn after the hall is up; hide those too.</summary>
    [HarmonyLib.HarmonyPatch(typeof(CrowdManager), "RegisterCrowdPosition")]
    public static class HideLateCrowd
    {
        [HarmonyLib.HarmonyPostfix]
        public static void Postfix()
        {
            if (IsShown) HideCrowd();
        }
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

    private static Transform FindChild(string name)
    {
        if (_instance == null) return null;
        return _instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
    }

    /// <summary>Whether a hub hall is on screen.</summary>
    public static bool IsShown => _instance != null;

    /// <summary>The hub_<name> bundle, loaded once and kept: Unity refuses to load the same file twice.</summary>
    public static AssetBundle Bundle(string name)
    {
        if (_bundles.TryGetValue(name, out var bundle) && bundle != null) return bundle;
        bundle = PrefabHelper.LoadAssetBundle($"assetbundles/hub_{name}");
        if (bundle != null) _bundles[name] = bundle;
        return bundle;
    }

    public static void Clear()
    {
        HubMinimap.Detach();
        HubSeats.Detach();
        HubCasino.Detach();
        HubWater.Detach();
        HubFishing.Detach();
        KoiSwim.Detach();
        HubPrompts.Clear();
        HubTravel.ClearHubPortals();
        HubVolumetrics.Disable();
        MapLighting.Detach();
        RestoreLightsPerObject();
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

        foreach (var (renderer, index) in _unlightmapped)
            if (renderer != null) renderer.lightmapIndex = index;
        _unlightmapped.Clear();

        if (_reverbZone != null) UnityEngine.Object.Destroy(_reverbZone.gameObject);
        _reverbZone = null;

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
            RenderSettings.skybox = a.Skybox;
            RenderSettings.reflectionIntensity = a.Reflection;
            _savedAmbient = null;
        }
        if (_nightSky != null)
        {
            UnityEngine.Object.Destroy(_nightSky);
            _nightSky = null;
        }

        // After the hall is gone, so the phase label stops saying HUB.
        HubHud.Apply(false);
        MemePlacement.Set(null, null);
        MemeDisplay.ApplyPlacement();
        HubPuckSilhouette.Refresh();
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
