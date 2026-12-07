using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace ToastersRinkCompanion;

public static class PrefabHelper
{
    /// <summary>
    /// The mod's root folder, where assetbundles and other data live. b1494+ loads the DLL
    /// from a B&lt;version&gt; sub-folder, so step out of it; data stays shared across builds.
    /// </summary>
    public static string PluginDataDirectory
    {
        get
        {
            string dllDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
            string name = Path.GetFileName(dllDirectory);
            bool isVersionFolder = name.Length > 1
                && (name[0] == 'B' || name[0] == 'b')
                && ushort.TryParse(name.Substring(1), out _);
            if (!isVersionFolder)
                return dllDirectory;
            return Path.GetDirectoryName(dllDirectory) ?? dllDirectory;
        }
    }

    public static AssetBundle LoadAssetBundle(string assetBundlePath)
    {
        try
        {
            // You'll need to figure out the actual path to your asset bundle.
            // It could be alongside your DLL, or in a specific mod data folder.
            string fullPath = Path.Combine(PluginDataDirectory, assetBundlePath);

            if (!File.Exists(fullPath))
            {
                Plugin.LogError($"[MeshReplacer] AssetBundle not found at: {fullPath}");
                return null;
            }

            AssetBundle loadedAssetBundle = AssetBundle.LoadFromFile(fullPath);
            if (loadedAssetBundle == null)
            {
                Plugin.LogError("[MeshReplacer] Failed to load AssetBundle.");
            }
            return loadedAssetBundle;
        }
        catch (System.Exception ex)
        {
            Plugin.LogError($"[MeshReplacer] Error loading AssetBundle: {ex.Message}");
            return null;
        }
    }
    
    public static GameObject LoadPrefab(AssetBundle assetBundle, string assetPath)
    {
        try
        {
            // string assetPath = "assets/teleporter.prefab";
            GameObject loadedObject = assetBundle.LoadAsset<GameObject>(assetPath);
            if (loadedObject == null)
            {
                Plugin.LogError($"[MeshReplacer] Custom mesh '{assetPath}' not found in AssetBundle.");
                return null;
            }

            return loadedObject;
        }

        catch (Exception ex)
        {
            Plugin.LogError($"[MeshReplacer] Error loading AssetBundle: {ex.Message}");
            return null;
        }
    }
    
    public static Texture2D LoadTexture2D(AssetBundle assetBundle, string assetPath)
    {
        try
        {
            // string assetPath = "assets/teleporter.prefab";
            Texture2D loadedObject = assetBundle.LoadAsset<Texture2D>(assetPath);
            if (loadedObject == null)
            {
                Plugin.LogError($"[MeshReplacer] Custom Texture2D '{assetPath}' not found in AssetBundle.");
                return null;
            }

            return loadedObject;
        }

        catch (Exception ex)
        {
            Plugin.LogError($"[MeshReplacer] Error loading AssetBundle: {ex.Message}");
            return null;
        }
    }
    
    public static AudioClip LoadAudioClip(AssetBundle assetBundle, string assetPath)
    {
        try
        {
            AudioClip loadedObject = assetBundle.LoadAsset<AudioClip>(assetPath);
            if (loadedObject == null)
            {
                Plugin.LogError($"[MeshReplacer] Custom AudioClip '{assetPath}' not found in AssetBundle.");
                return null;
            }

            return loadedObject;
        }

        catch (Exception ex)
        {
            Plugin.LogError($"[MeshReplacer] Error loading AssetBundle: {ex.Message}");
            return null;
        }
    }
    
    public static Material LoadMaterial(AssetBundle assetBundle, string assetPath)
    {
        try
        {
            Material loadedObject = assetBundle.LoadAsset<Material>(assetPath);
            if (loadedObject == null)
            {
                Plugin.LogError($"[MeshReplacer] Custom Material '{assetPath}' not found in AssetBundle.");
                return null;
            }

            return loadedObject;
        }

        catch (Exception ex)
        {
            Plugin.LogError($"[MeshReplacer] Error loading AssetBundle: {ex.Message}");
            return null;
        }
    }
}