using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using ToastersRinkCompanion.Volumetric;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Real volumetric fog (CristianQiu's URP volumetric light, vendored in src/vendor/volumetric, same
/// stack as Toaster DJ) for custom maps like the hub hall. The map's own sun scatters into it, so its
/// shadows from the walls and roof make beams through the windows and skylights.
///
/// Setup follows the Toaster DJ spike (see the kb entry puck-b1572-volumetric-light-in-a-mod):
/// 1. load the shaders from assetbundles/volumetrics (built with the game's exact Unity version) and
///    hand them to the renderer feature directly, since Shader.Find can't see bundle shaders;
/// 2. register the fog volume type in the global default profile and rebuild the volume stacks,
///    because a URP 17.6 player only knows the types already in that profile;
/// 3. add the renderer feature to every URP renderer;
/// 4. drive one global Volume, off unless a map asks for fog.
/// </summary>
public static class HubVolumetrics
{
    // Toaster DJ ships the same bundle under this internal name; reuse it if it's already loaded.
    private const string BundleName = "toasterdj_volumetrics";

    private static AssetBundle _bundle;
    private static VolumetricFogRendererFeature _feature;
    private static GameObject _volumeObject;
    private static VolumetricFogVolumeComponent _fog;
    private static bool _failed;

    public static string Status { get; private set; } = "not started";

    /// <summary>Fog for a hall lit by its own sun: on, thin enough to see across, sun scattering only.</summary>
    public static bool EnableForHall()
    {
        if (!Ensure()) return false;

        _fog.enabled.Override(true);
        _fog.density.Override(0.22f);
        _fog.distance.Override(100f);
        _fog.baseHeight.Override(-1f);
        _fog.maximumHeight.Override(20f);
        _fog.enableGround.Override(false);
        _fog.attenuationDistance.Override(70f);
        _fog.enableMainLightContribution.Override(true);
        // Low anisotropy: the beams show from any angle, not only when looking toward the sun.
        _fog.anisotropy.Override(0.15f);
        _fog.scattering.Override(0.6f);
        _fog.tint.Override(new Color(0.93f, 0.96f, 1f));
        _fog.enableAdditionalLightsContribution.Override(false);
        // Fewer ray-march steps and one blur pass: the hub hall's beams are broad, and 64 steps cost too
        // much frame time across a whole hall.
        _fog.maxSteps.Override(32);
        _fog.blurIterations.Override(1);
        Status = "on";
        return true;
    }

    public static void Disable()
    {
        if (_fog == null) return;
        _fog.enabled.Override(false);
        _fog.density.Override(0f);
        Status = "off";
    }

    private static bool Ensure()
    {
        if (_fog != null) return true;
        if (_failed) return false;
        try
        {
            LoadShaders();
            if (VolumetricFogRendererFeature.ProvidedDownsampleDepthShader == null || VolumetricFogRendererFeature.ProvidedVolumetricFogShader == null)
                throw new InvalidOperationException("shaders missing from the volumetrics bundle");

            RegisterVolumeComponent();

            _feature = ScriptableObject.CreateInstance<VolumetricFogRendererFeature>();
            _feature.name = "ToastersRinkVolumetricFog";
            _feature.SetActive(true);
            _feature.Create();
            AddToRenderers(_feature);

            _volumeObject = new GameObject("ToastersRinkFogVolume");
            UnityEngine.Object.DontDestroyOnLoad(_volumeObject);
            var volume = _volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1000f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _fog = profile.Add<VolumetricFogVolumeComponent>(true);
            volume.sharedProfile = profile;
            _fog.enabled.Override(false);
            _fog.density.Override(0f);

            Status = "ready";
            Plugin.Log("Volumetric fog ready.");
            return true;
        }
        catch (Exception e)
        {
            _failed = true;
            Status = $"failed: {e.GetType().Name}: {e.Message}";
            Plugin.LogError($"Volumetric fog setup failed: {e}");
            return false;
        }
    }

    private static void LoadShaders()
    {
        if (_bundle == null)
        {
            _bundle = AssetBundle.GetAllLoadedAssetBundles().FirstOrDefault(b => b != null && b.name == BundleName)
                ?? PrefabHelper.LoadAssetBundle("assetbundles/volumetrics");
        }
        if (_bundle == null) throw new InvalidOperationException("assetbundles/volumetrics not found");

        foreach (var shader in _bundle.LoadAllAssets<Shader>())
        {
            if (shader.name == "Hidden/DownsampleDepth")
                VolumetricFogRendererFeature.ProvidedDownsampleDepthShader = shader;
            else if (shader.name == "Hidden/VolumetricFog")
                VolumetricFogRendererFeature.ProvidedVolumetricFogShader = shader;
        }
    }

    private static void RegisterVolumeComponent()
    {
        var manager = VolumeManager.instance;
        var defaults = manager.globalDefaultProfile;
        if (defaults == null) throw new InvalidOperationException("VolumeManager has no global default profile");
        if (!defaults.Has<VolumetricFogVolumeComponent>())
            defaults.Add<VolumetricFogVolumeComponent>(false);
        manager.SetGlobalDefaultProfile(defaults);

        // Stacks built before the type existed have no slot for it; rebuild them.
        var types = manager.baseComponentTypeArray;
        var reload = typeof(VolumeStack).GetMethod("Reload", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        if (typeof(VolumeManager).GetField("m_DefaultStack", flags)?.GetValue(manager) is VolumeStack defaultStack)
            reload.Invoke(defaultStack, new object[] { types });
        if (typeof(VolumeManager).GetField("m_CreatedVolumeStacks", flags)?.GetValue(manager) is IEnumerable created)
            foreach (var stack in created)
                reload.Invoke(stack, new object[] { types });
    }

    private static void AddToRenderers(ScriptableRendererFeature feature)
    {
        var asset = (GraphicsSettings.currentRenderPipeline ?? QualitySettings.renderPipeline) as UniversalRenderPipelineAsset;
        if (asset == null) throw new InvalidOperationException("the active render pipeline is not URP");
        var list = typeof(UniversalRenderPipelineAsset)
            .GetField("m_RendererDataList", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(asset) as ScriptableRendererData[];
        if (list == null) throw new InvalidOperationException("couldn't read the URP renderer list");

        int count = 0;
        foreach (var data in list)
        {
            if (data == null || data.rendererFeatures.Contains(feature)) continue;
            data.rendererFeatures.Add(feature);
            data.SetDirty();
            count++;
        }
        if (count == 0) throw new InvalidOperationException("no URP renderer to add the fog to");
    }

    /// <summary>Plugin disable: take the feature back out and drop the volume.</summary>
    public static void Teardown()
    {
        Disable();
        if (_feature != null)
        {
            var asset = (GraphicsSettings.currentRenderPipeline ?? QualitySettings.renderPipeline) as UniversalRenderPipelineAsset;
            var list = asset == null ? null : typeof(UniversalRenderPipelineAsset)
                .GetField("m_RendererDataList", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(asset) as ScriptableRendererData[];
            if (list != null)
            {
                foreach (var data in list)
                {
                    if (data == null || !data.rendererFeatures.Remove(_feature)) continue;
                    data.SetDirty();
                }
            }
            UnityEngine.Object.Destroy(_feature);
            _feature = null;
        }
        if (_volumeObject != null) UnityEngine.Object.Destroy(_volumeObject);
        _volumeObject = null;
        _fog = null;
        // The bundle stays loaded: Toaster DJ may be using the same one.
    }
}
