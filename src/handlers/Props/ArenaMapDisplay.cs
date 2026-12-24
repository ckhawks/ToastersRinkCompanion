using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Shows the arena map the server has loaded (arena_map, { name }): the prefab from
/// assetbundles/arena_&lt;name&gt;, at the origin. An empty name removes it.
/// </summary>
public static class ArenaMapDisplay
{
    public const string MessageType = "arena_map";

    [Serializable]
    public class MapPayload
    {
        public string name;
    }

    private static GameObject _instance;
    private static string _shown = "";
    private static readonly Dictionary<string, AssetBundle> _bundles = new();

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<MapPayload>(MessageType, (_, payload) => Show(payload.name));
    }

    public static void Show(string name)
    {
        name = (name ?? "").Trim().ToLowerInvariant();
        if (name == _shown && (_instance != null || name.Length == 0)) return;

        Clear();
        if (name.Length == 0) return;

        if (!_bundles.TryGetValue(name, out var bundle) || bundle == null)
        {
            bundle = PrefabHelper.LoadAssetBundle($"assetbundles/arena_{name}");
            if (bundle == null) return;
            _bundles[name] = bundle;
        }

        var prefabs = bundle.LoadAllAssets<GameObject>();
        var prefab = prefabs.FirstOrDefault(p => string.Equals(p.name, name, StringComparison.OrdinalIgnoreCase))
            ?? prefabs.FirstOrDefault();
        if (prefab == null)
        {
            Plugin.LogError($"Arena map bundle arena_{name} has no prefab in it.");
            return;
        }

        _instance = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        PrefabSpawner.ApplyUrpShader(_instance);
        _shown = name;
    }

    public static void Clear()
    {
        if (_instance != null) UnityEngine.Object.Destroy(_instance);
        _instance = null;
        _shown = "";
    }

    /// <summary>Plugin disable: remove the map and unload every arena bundle.</summary>
    public static void Teardown()
    {
        Clear();
        foreach (var bundle in _bundles.Values)
            if (bundle != null) bundle.Unload(true);
        _bundles.Clear();
    }
}
