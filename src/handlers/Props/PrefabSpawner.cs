// PrefabSpawner.cs

using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Shared implementation for the many "load a prefab from an asset bundle, spawn
/// one or more copies where they go on the rink (<see cref="RinkProps"/>), force URP shaders on every mesh, and
/// despawn on disable" prop handlers (Pillars, BigWalls, CenterWall, Tarps,
/// SpeedBumps, DummyX2, Ramps, GoalRamps, Portals, ...).
///
/// Feature classes own a single static instance of this type and just forward
/// the server's enable/disable messages to <see cref="SetEnabled"/>.
/// </summary>
public sealed class PrefabSpawner
{
    private readonly string _bundlePath;
    private readonly string _assetPath;
    private readonly Func<RinkPlan, PropSpot[]> _spots;
    private bool _enabled;

    private AssetBundle _loadedBundle;
    private GameObject _prefab;
    private readonly List<GameObject> _spawned = new();

    /// <summary>Every spawner constructed so far, so plugin disable can reach them all.</summary>
    private static readonly List<PrefabSpawner> _all = new();

    public PrefabSpawner(string bundlePath, string assetPath, Func<RinkPlan, PropSpot[]> spots)
    {
        _bundlePath = bundlePath;
        _assetPath = assetPath;
        _spots = spots;
        _all.Add(this);
    }

    /// <summary>
    /// Plugin disable: despawn every prop set and unload every bundle. A bundle left
    /// loaded makes the next AssetBundle.LoadFromFile of the same file fail, so a
    /// re-enable could never spawn that prop again.
    /// </summary>
    public static void TeardownAll()
    {
        foreach (var spawner in _all)
        {
            try
            {
                spawner.Teardown();
            }
            catch (System.Exception e)
            {
                Plugin.LogError($"PrefabSpawner teardown ({spawner._bundlePath}): {e.Message}");
            }
        }
    }

    /// <summary>The rink changed size: whatever is out goes where it belongs on the new one.</summary>
    public static void OnRinkChanged()
    {
        foreach (var spawner in _all)
            if (spawner._enabled) spawner.SetEnabled(true);
    }

    public void Teardown()
    {
        Clear();
        _prefab = null;
        if (_loadedBundle != null) _loadedBundle.Unload(true);
        _loadedBundle = null;
    }

    public IReadOnlyList<GameObject> SpawnedObjects => _spawned;

    /// <summary>
    /// Enable or disable the prop set. Idempotent: always clears existing
    /// instances first, so receiving the same "enabled=true" twice does not
    /// double-spawn.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        Clear();
        _enabled = enabled;
        if (!enabled) return;

        if (_prefab == null) LoadPrefab();
        if (_prefab == null) return; // load failed; already logged

        foreach (var spot in _spots(RinkSize.Plan))
        {
            var go = Object.Instantiate(_prefab);
            ApplyUrpShader(go);
            go.transform.position = spot.Position;
            go.transform.rotation = spot.Rotation;
            go.transform.localScale = Vector3.Scale(go.transform.localScale, spot.Scale);
            _spawned.Add(go);
        }
    }

    /// <summary>
    /// One more copy that the caller owns and destroys, for another feature using the same prop (the
    /// bundle can only be loaded once). Null if the prefab won't load.
    /// </summary>
    public GameObject SpawnExtra(Vector3 position, Quaternion rotation)
    {
        if (_prefab == null) LoadPrefab();
        if (_prefab == null) return null;
        var go = Object.Instantiate(_prefab);
        ApplyUrpShader(go);
        go.transform.position = position;
        go.transform.rotation = rotation;
        return go;
    }

    public void Clear()
    {
        foreach (var go in _spawned)
            if (go != null) Object.Destroy(go);
        _spawned.Clear();
        _enabled = false;
    }

    private void LoadPrefab()
    {
        if (_prefab != null) return;
        if (_loadedBundle == null) _loadedBundle = PrefabHelper.LoadAssetBundle(_bundlePath);
        if (_loadedBundle == null) return;
        _prefab = PrefabHelper.LoadPrefab(_loadedBundle, _assetPath);
    }

    /// <summary>
    /// Every prop prefab in this project ships with Standard shaders and has to
    /// be re-pointed at URP/Lit at runtime. Centralizing that here means the
    /// dozen prop handlers don't each copy-paste the loop.
    /// </summary>
    public static void ApplyUrpShader(GameObject go)
    {
        var urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null) return;
        foreach (var renderer in go.GetComponentsInChildren<MeshRenderer>(true))
        foreach (var mat in renderer.sharedMaterials)
            if (mat != null)
                mat.shader = urpLit;
    }
}
