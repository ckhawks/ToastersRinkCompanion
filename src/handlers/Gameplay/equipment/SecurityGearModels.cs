using System;
using System.Collections.Generic;
using System.IO;
using ToastersRinkCompanion.handlers.guns;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// The security props, loaded once each from guns/equipment (taser.glb, taser-probe.glb,
/// handcuffs.glb). They are exported from ModelStyleKit's models/security/security.blend, where
/// build_security.py makes them.
///
/// Blender's -Y is each model's forward (the taser's barrel, the probe's point), and it lands on
/// Unity -Z after the loader's handedness flip, so every copy is turned round to face +Z, the way
/// the flashlight is. The copy's root origin is the model's origin: the taser's grip, the probe's
/// tail, the cuffs' lock block.
/// </summary>
public static class SecurityGearModels
{
    public const string TaserFile = "taser.glb";
    public const string ProbeFile = "taser-probe.glb";
    public const string CuffsFile = "handcuffs.glb";

    public const string TaserCartridge = "Taser_Cartridge";
    public const string TaserTrigger = "Taser_Trigger";
    public const string TaserDisplay = "Taser_DisplayQuad";
    public const string TaserMuzzle = "Taser_Muzzle";
    public const string TaserProbeTop = "Taser_ProbeTop";
    public const string TaserProbeBottom = "Taser_ProbeBottom";

    private static readonly Quaternion FaceForward = Quaternion.Euler(0f, 180f, 0f);

    private static readonly string[] TaserParts =
    {
        TaserCartridge,
        TaserTrigger,
        TaserDisplay,
    };

    private class Prototype
    {
        public GameObject Root;
        public Dictionary<string, Vector3> Anchors;
        public Dictionary<string, Vector3> PartOrigins;
    }

    private static readonly Dictionary<string, Prototype> _prototypes = new();
    private static readonly HashSet<string> _failed = new();
    private static Shader _litShader;

    private static Shader LitShader =>
        _litShader ??= Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

    /// <summary>
    /// A new copy of a model, facing +Z, with an empty child at each of the model's anchors (named
    /// after them). Null when the model could not be loaded.
    /// </summary>
    public static GameObject Build(string file, string name)
    {
        var prototype = Ensure(file);
        if (prototype == null) return null;

        var root = new GameObject(name);
        var model = Object.Instantiate(prototype.Root, root.transform, false);
        model.name = "Model";
        model.transform.localRotation = FaceForward;
        model.SetActive(true);

        foreach (var anchor in prototype.Anchors)
        {
            var marker = new GameObject(anchor.Key).transform;
            marker.SetParent(root.transform, false);
            marker.localPosition = FaceForward * anchor.Value;
            marker.localRotation = Quaternion.identity;
        }

        return root;
    }

    /// <summary>
    /// A split-off part's pivot (its node's origin in Blender), in the same space as the part's
    /// local position. Null when the model or the part isn't loaded.
    /// </summary>
    public static Vector3? PartPivot(string file, string node)
    {
        if (!_prototypes.TryGetValue(file, out var prototype) || prototype.PartOrigins == null) return null;
        if (!prototype.PartOrigins.TryGetValue(node, out var origin)) return null;
        return origin;
    }

    /// <summary>A split-off part of a built copy, by its node name.</summary>
    public static Transform Part(GameObject built, string node)
    {
        return built.transform.Find("Model/" + node);
    }

    private static Prototype Ensure(string file)
    {
        if (_prototypes.TryGetValue(file, out var cached) && cached.Root != null) return cached;
        if (_failed.Contains(file)) return null;

        string path = Path.Combine(PrefabHelper.PluginDataDirectory, "guns", "equipment", file);
        try
        {
            if (!File.Exists(path))
            {
                Plugin.LogError($"Equipment: {file} not found at {path}.");
                _failed.Add(file);
                return null;
            }

            var loaded = GlbLoader.Load(path, LitShader, partNodes: file == TaserFile ? TaserParts : null);
            Object.DontDestroyOnLoad(loaded.Root);

            var prototype = new Prototype
            {
                Root = loaded.Root,
                Anchors = loaded.Anchors ?? new Dictionary<string, Vector3>(),
                PartOrigins = loaded.PartOrigins ?? new Dictionary<string, Vector3>(),
            };
            _prototypes[file] = prototype;
            Plugin.Log($"Equipment loaded {file} ({loaded.Bounds.size.z:F2} m long)");
            return prototype;
        }
        catch (Exception e)
        {
            Plugin.LogError($"Equipment failed to load {file}: {e.Message}");
            _failed.Add(file);
            return null;
        }
    }

    /// <summary>Plugin disable: frees the prototypes with their meshes and materials.</summary>
    public static void Teardown()
    {
        foreach (var prototype in _prototypes.Values)
        {
            if (prototype.Root == null) continue;

            foreach (var filter in prototype.Root.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh != null) Object.Destroy(filter.sharedMesh);
            var textures = new HashSet<Texture>();
            foreach (var renderer in prototype.Root.GetComponentsInChildren<MeshRenderer>(true))
            foreach (var material in renderer.sharedMaterials)
            {
                if (material == null) continue;
                foreach (string property in material.GetTexturePropertyNames())
                {
                    var texture = material.GetTexture(property);
                    if (texture != null) textures.Add(texture);
                }

                Object.Destroy(material);
            }

            foreach (var texture in textures) Object.Destroy(texture);
            Object.Destroy(prototype.Root);
        }

        _prototypes.Clear();
        _failed.Clear();
    }
}
