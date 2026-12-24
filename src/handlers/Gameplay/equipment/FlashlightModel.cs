using System;
using System.IO;
using ToastersRinkCompanion.handlers.guns;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// The flashlight's model, loaded once from guns/equipment/flashlight.glb (exported from ModelStyleKit's
/// site-props flashlight.fbx). The export's origin is the grip and its beam runs down Blender -Y, which
/// lands on Unity -Z after the loader's handedness flip, so the model is turned round to face +Z.
///
/// Flashlight_Lens is split off so each copy can light its own lens, and the Flashlight_Beam empty
/// marks where the light and the beam start.
/// </summary>
public static class FlashlightModel
{
    private const string File = "flashlight.glb";
    private const string LensNode = "Flashlight_Lens";
    private const string BeamNode = "Flashlight_Beam";

    private static GameObject _prototype;
    private static Vector3 _beamOrigin;
    private static bool _failed;
    private static Shader _litShader;

    private static Shader LitShader =>
        _litShader ??= Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

    /// <summary>
    /// A new copy of the flashlight: a root whose origin is the grip and whose +Z is the beam, with
    /// the lens renderer and the beam's start point. Null when the model could not be loaded.
    /// </summary>
    public static GameObject Build(out Renderer lens, out Vector3 beamOrigin)
    {
        lens = null;
        beamOrigin = new Vector3(0f, 0f, 0.174f);
        if (!Ensure()) return null;

        var root = new GameObject("Flashlight");
        var model = Object.Instantiate(_prototype, root.transform, false);
        model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        model.SetActive(true);

        var part = model.transform.Find("Part");
        if (part != null) lens = part.GetComponentInChildren<Renderer>();

        beamOrigin = Quaternion.Euler(0f, 180f, 0f) * _beamOrigin;
        return root;
    }

    private static bool Ensure()
    {
        if (_prototype != null) return true;
        if (_failed) return false;

        string path = Path.Combine(PrefabHelper.PluginDataDirectory, "guns", "equipment", File);
        try
        {
            if (!System.IO.File.Exists(path))
            {
                Plugin.LogError($"Equipment: flashlight model not found at {path}.");
                _failed = true;
                return false;
            }

            var loaded = GlbLoader.Load(path, LitShader, LensNode);
            Object.DontDestroyOnLoad(loaded.Root);
            _prototype = loaded.Root;

            if (loaded.Anchors != null && loaded.Anchors.TryGetValue(BeamNode, out var beam)) _beamOrigin = beam;
            else
            {
                Plugin.LogError($"Equipment: {File} has no {BeamNode} node; the beam starts at the front of the model.");
                _beamOrigin = new Vector3(0f, 0f, loaded.Bounds.min.z);
            }

            Plugin.Log($"Equipment loaded {File} ({loaded.Bounds.size.z:F2} m long)");
            return true;
        }
        catch (Exception e)
        {
            Plugin.LogError($"Equipment failed to load {File}: {e.Message}");
            _failed = true;
            return false;
        }
    }

    /// <summary>Plugin disable: frees the prototype with its meshes and materials.</summary>
    public static void Teardown()
    {
        if (_prototype != null)
        {
            foreach (var filter in _prototype.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null) Object.Destroy(filter.sharedMesh);
            foreach (var renderer in _prototype.GetComponentsInChildren<MeshRenderer>(true))
                foreach (var material in renderer.sharedMaterials)
                    if (material != null) Object.Destroy(material);
            Object.Destroy(_prototype);
        }

        _prototype = null;
        _failed = false;
    }
}
