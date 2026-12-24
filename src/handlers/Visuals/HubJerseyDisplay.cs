using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Hub jerseys: in a Toaster's Rink hub, each player can wear a jersey kit they picked on PuckStats
/// (/hub/jersey). The hub server sends who wears what (hub_jersey_state on hello, hub_jersey_set and
/// hub_jersey_clear after); this downloads the textures, keeps them on disk by id, and puts them on
/// the player's torso and groin, the same property-block slot the game and Reskin Loader use.
///
/// Reskin Loader repaints jerseys on spawn, on scene load and on menu changes. A Reskin Loader that
/// knows <c>ToasterReskinLoaderAPI.SetJerseyOverride</c> is told to leave these players alone; an older
/// one is followed by a postfix on its <c>JerseySwapper.SetJerseyForPlayer</c> that puts ours back.
/// Female bodies (a Reskin Loader feature) render a copy of the jersey block, so after applying ours
/// that copy is refreshed through Reskin Loader's own <c>GenderSwapper.SyncJerseyBlocks</c>.
///
/// Textures are 1024px JPEG or PNG, loaded with LoadImage and compressed to DXT on the GPU (about
/// 0.7 MB each), one per frame so a busy hub does not hitch on join.
/// </summary>
public static class HubJerseyDisplay
{
    private const string StateMessage = "hub_jersey_state";
    private const string SetMessage = "hub_jersey_set";
    private const string ClearMessage = "hub_jersey_clear";
    private static readonly TimeSpan CacheKeep = TimeSpan.FromDays(60);

    public class TextureRef
    {
        public string id;
        public string url;
    }

    public class Jersey
    {
        public ulong clientId;
        public string steamId;
        public string label;
        public TextureRef torso;
        public TextureRef groin;
    }

    private class StatePayload
    {
        public List<Jersey> jerseys;
    }

    private class ClearPayload
    {
        public ulong clientId;
    }

    private class Entry
    {
        public Texture2D Texture;
        public bool Loading;
        public bool Failed;
    }

    /// <summary>What each player should wear, by client id.</summary>
    private static readonly Dictionary<ulong, Jersey> _wanted = new Dictionary<ulong, Jersey>();

    /// <summary>Players we have dressed, so a clear knows whom to give back to the game.</summary>
    private static readonly HashSet<ulong> _dressed = new HashSet<ulong>();

    private static readonly Dictionary<string, Entry> _textures = new Dictionary<string, Entry>();
    private static readonly Queue<(string id, string url)> _queue = new Queue<(string, string)>();
    private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    private static bool _loading;
    // Bumped by Cleanup, so a download that finishes after the session ended is dropped.
    private static int _generation;
    private static bool _cachePruned;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterHandler(StateMessage, (_, json) => Guard(StateMessage, () =>
        {
            var payload = JsonConvert.DeserializeObject<StatePayload>(json);
            var incoming = (payload?.jerseys ?? new List<Jersey>()).Where(Valid).ToList();
            foreach (ulong clientId in _wanted.Keys.ToList())
                if (incoming.All(j => j.clientId != clientId)) Clear(clientId);
            foreach (var jersey in incoming) Want(jersey);
        }));
        JsonMessageRouter.RegisterHandler(SetMessage, (_, json) => Guard(SetMessage, () =>
        {
            var jersey = JsonConvert.DeserializeObject<Jersey>(json);
            if (Valid(jersey)) Want(jersey);
        }));
        JsonMessageRouter.RegisterHandler(ClearMessage, (_, json) => Guard(ClearMessage, () =>
        {
            var payload = JsonConvert.DeserializeObject<ClearPayload>(json);
            if (payload != null) Clear(payload.clientId);
        }));
    }

    private static void Guard(string what, Action run)
    {
        if (!MessagingHandler.connectedToToastersRink) return;
        try
        {
            run();
        }
        catch (Exception e)
        {
            Plugin.LogError($"[HubJerseys] {what} failed: {e}");
        }
    }

    private static bool Valid(Jersey j) => j != null && j.torso != null && IsSafeId(j.torso.id) && !string.IsNullOrEmpty(j.torso.url)
        && (j.groin == null || (IsSafeId(j.groin.id) && !string.IsNullOrEmpty(j.groin.url)));

    // Ids become file names in the cache.
    private static bool IsSafeId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_');

    private static void Want(Jersey jersey)
    {
        _wanted[jersey.clientId] = jersey;
        Request(jersey.torso);
        if (jersey.groin != null) Request(jersey.groin);
        TryDress(jersey.clientId);
        ReleaseUnused();
    }

    private static void Clear(ulong clientId)
    {
        _wanted.Remove(clientId);
        if (_dressed.Remove(clientId))
        {
            TrlCompat.SetOverride(clientId, false);
            // Give the player back to the game: vanilla jersey, then Reskin Loader's on top.
            var player = PlayerRegistry.GetPlayerByClientId(clientId);
            if (player?.PlayerBody != null) player.PlayerBody.ApplyCustomizations();
        }
        ReleaseUnused();
    }

    /// <summary>Session over (left the server or plugin disabled): forget and free everything.</summary>
    public static void Cleanup()
    {
        foreach (ulong clientId in _dressed) TrlCompat.SetOverride(clientId, false);
        _wanted.Clear();
        _dressed.Clear();
        _queue.Clear();
        foreach (var entry in _textures.Values)
            if (entry.Texture != null) UnityEngine.Object.Destroy(entry.Texture);
        _textures.Clear();
        // The running loader sees the new generation and stops; the next session starts its own.
        _generation++;
        _loading = false;
    }

    // ---- Dressing ----

    private static Texture2D Ready(TextureRef r) =>
        r != null && _textures.TryGetValue(r.id, out var e) && e.Texture != null ? e.Texture : null;

    /// <summary>Puts the player's kit on them if they are spawned and its textures are loaded.</summary>
    private static void TryDress(ulong clientId)
    {
        if (!_wanted.TryGetValue(clientId, out var jersey)) return;
        var torso = Ready(jersey.torso);
        if (torso == null) return;
        var groin = jersey.groin != null ? Ready(jersey.groin) : null;
        if (jersey.groin != null && groin == null && !Failed(jersey.groin)) return;

        var player = PlayerRegistry.GetPlayerByClientId(clientId);
        var mesh = player?.PlayerBody?.PlayerMesh;
        if (mesh == null || mesh.PlayerTorso == null) return;

        if (_dressed.Add(clientId))
        {
            TrlCompat.SetOverride(clientId, true);
            Plugin.Log($"[HubJerseys] Dressed {player.Username} in {jersey.label}");
        }
        SetJersey(mesh.PlayerTorso, torso);
        if (groin != null && mesh.PlayerGroin != null) SetJersey(mesh.PlayerGroin, groin);
        TrlCompat.SyncFemaleCopies(player);
    }

    private static bool Failed(TextureRef r) => _textures.TryGetValue(r.id, out var e) && e.Failed;

    private static void SetJersey(Component part, Texture texture)
    {
        var texturer = part.GetComponent<MeshRendererTexturer>();
        if (texturer != null) texturer.SetTexture(texture);
    }

    private static void Redress(Player player)
    {
        if (player == null || !_wanted.ContainsKey(player.OwnerClientId)) return;
        TryDress(player.OwnerClientId);
    }

    /// <summary>The game re-applies a player's look on spawn and team or role change; put the kit back on.</summary>
    [HarmonyPatch(typeof(PlayerBody), nameof(PlayerBody.ApplyCustomizations))]
    public static class ApplyCustomizationsPatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(PlayerBody __instance)
        {
            try
            {
                if (_wanted.Count > 0) Redress(__instance?.Player);
            }
            catch (Exception e)
            {
                Plugin.LogError($"[HubJerseys] ApplyCustomizations postfix failed: {e.Message}");
            }
        }
    }

    // ---- Textures ----

    private static string CacheDir => Path.Combine(Path.GetFullPath("."), "cache", "hub-jerseys");

    private static void Request(TextureRef r)
    {
        if (_textures.TryGetValue(r.id, out var entry) && (entry.Texture != null || entry.Loading || entry.Failed)) return;
        _textures[r.id] = new Entry { Loading = true };
        _queue.Enqueue((r.id, r.url));
        if (!_loading) LoadQueue();
    }

    private static void ReleaseUnused()
    {
        var used = new HashSet<string>();
        foreach (var j in _wanted.Values)
        {
            used.Add(j.torso.id);
            if (j.groin != null) used.Add(j.groin.id);
        }
        foreach (string id in _textures.Keys.ToList())
        {
            var entry = _textures[id];
            if (used.Contains(id) || entry.Loading) continue;
            if (entry.Texture != null) UnityEngine.Object.Destroy(entry.Texture);
            _textures.Remove(id);
        }
    }

    /// <summary>
    /// Works through the queue: disk cache, else download, then decode. Continuations run on Unity's
    /// main thread (its synchronization context), one texture per frame. Nothing here may throw out of
    /// the loop, or later jerseys would never load.
    /// </summary>
    private static async void LoadQueue()
    {
        _loading = true;
        int generation = _generation;
        try
        {
            PruneCache();
            while (_queue.Count > 0 && generation == _generation)
            {
                var (id, url) = _queue.Dequeue();
                if (!_textures.ContainsKey(id)) continue;

                byte[] bytes = ReadCache(id);
                if (bytes == null)
                {
                    try
                    {
                        bytes = await _http.GetByteArrayAsync(url);
                        WriteCache(id, bytes);
                    }
                    catch (Exception e)
                    {
                        Plugin.LogError($"[HubJerseys] Download of {id} failed: {e.Message}");
                    }
                }

                // The session may have ended while we waited.
                if (generation != _generation || !_textures.TryGetValue(id, out var entry)) continue;
                entry.Loading = false;
                entry.Texture = bytes != null ? Decode(id, bytes) : null;
                entry.Failed = entry.Texture == null;

                foreach (var pair in _wanted.ToList())
                    if (pair.Value.torso.id == id || pair.Value.groin?.id == id) TryDress(pair.Key);

                // One decode per frame.
                await Task.Yield();
            }
        }
        catch (Exception e)
        {
            Plugin.LogError($"[HubJerseys] Loader stopped: {e}");
        }
        finally
        {
            if (generation == _generation) _loading = false;
        }
        // Anything queued while the last item finished.
        if (generation == _generation && _queue.Count > 0) LoadQueue();
    }

    private static Texture2D Decode(string id, byte[] bytes)
    {
        try
        {
            return DecodeUnsafe(id, bytes);
        }
        catch (Exception e)
        {
            Plugin.LogError($"[HubJerseys] Decode of {id} failed: {e.Message}");
            return null;
        }
    }

    private static Texture2D DecodeUnsafe(string id, byte[] bytes)
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = $"hub-jersey-{id}" };
        if (!tex.LoadImage(bytes, false))
        {
            UnityEngine.Object.Destroy(tex);
            DeleteCache(id);
            Plugin.LogError($"[HubJerseys] {id} is not an image.");
            return null;
        }
        tex.filterMode = FilterMode.Trilinear;
        tex.anisoLevel = 4;
        // DXT1 for JPEG (no alpha), DXT5 for PNG, then drop the CPU copy.
        tex.Compress(false);
        tex.Apply(false, true);
        return tex;
    }

    private static string CachePath(string id) => Path.Combine(CacheDir, id + ".img");

    private static byte[] ReadCache(string id)
    {
        try
        {
            string path = CachePath(id);
            if (!File.Exists(path)) return null;
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return File.ReadAllBytes(path);
        }
        catch (Exception e)
        {
            Plugin.LogError($"[HubJerseys] Cache read of {id} failed: {e.Message}");
            return null;
        }
    }

    private static void WriteCache(string id, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            string path = CachePath(id);
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }
        catch (Exception e)
        {
            Plugin.LogError($"[HubJerseys] Cache write of {id} failed: {e.Message}");
        }
    }

    private static void DeleteCache(string id)
    {
        try
        {
            File.Delete(CachePath(id));
        }
        catch
        {
            // Not worth more than the decode error already logged.
        }
    }

    /// <summary>Once per run: drop cached textures nobody has worn for a while.</summary>
    private static void PruneCache()
    {
        if (_cachePruned) return;
        _cachePruned = true;
        try
        {
            if (!Directory.Exists(CacheDir)) return;
            foreach (string file in Directory.GetFiles(CacheDir))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > CacheKeep) File.Delete(file);
        }
        catch (Exception e)
        {
            Plugin.LogError($"[HubJerseys] Cache prune failed: {e.Message}");
        }
    }

    // ---- Reskin Loader ----

    /// <summary>Reskin Loader hooks, all found by reflection; every one is optional.</summary>
    private static class TrlCompat
    {
        private static bool _resolved;
        private static MethodInfo _setOverride;
        private static MethodInfo _syncFemale;

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var api = asm.GetType("ToasterReskinLoader.ToasterReskinLoaderAPI");
                if (api != null)
                    _setOverride = api.GetMethod("SetJerseyOverride", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(ulong), typeof(bool) }, null);
                var gender = asm.GetType("ToasterReskinLoader.swappers.GenderSwapper");
                if (gender != null)
                    _syncFemale = gender.GetMethod("SyncJerseyBlocks", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Player) }, null);
            }
        }

        public static void SetOverride(ulong clientId, bool on)
        {
            Resolve();
            if (_setOverride == null) return;
            try
            {
                _setOverride.Invoke(null, new object[] { clientId, on });
            }
            catch (Exception e)
            {
                Plugin.LogError($"[HubJerseys] Reskin Loader SetJerseyOverride failed: {e.Message}");
            }
        }

        public static void SyncFemaleCopies(Player player)
        {
            Resolve();
            if (_syncFemale == null) return;
            try
            {
                _syncFemale.Invoke(null, new object[] { player });
            }
            catch (Exception e)
            {
                Plugin.LogError($"[HubJerseys] Reskin Loader SyncJerseyBlocks failed: {e.Message}");
            }
        }
    }

    /// <summary>
    /// For a Reskin Loader without SetJerseyOverride: after it paints a player's jersey, put ours back.
    /// Called once at plugin start; a no-op without Reskin Loader.
    /// </summary>
    public static void TryPatchTRLJerseys(Harmony harmony)
    {
        try
        {
            Type swapper = null;
            Type api = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                swapper ??= asm.GetType("ToasterReskinLoader.swappers.JerseySwapper");
                api ??= asm.GetType("ToasterReskinLoader.ToasterReskinLoaderAPI");
            }
            if (swapper == null) return;
            if (api?.GetMethod("SetJerseyOverride", BindingFlags.Public | BindingFlags.Static) != null)
            {
                Plugin.Log("[HubJerseys] Reskin Loader has SetJerseyOverride; no jersey patch needed.");
                return;
            }
            var target = swapper.GetMethod("SetJerseyForPlayer", BindingFlags.Public | BindingFlags.Static);
            if (target == null) return;
            var postfix = new HarmonyMethod(typeof(HubJerseyDisplay).GetMethod(nameof(TrlJerseyPostfix), BindingFlags.Public | BindingFlags.Static))
            {
                priority = Priority.Last,
            };
            harmony.Patch(target, postfix: postfix);
            Plugin.Log("[HubJerseys] Patched Reskin Loader JerseySwapper.SetJerseyForPlayer.");
        }
        catch (Exception e)
        {
            Plugin.LogError($"[HubJerseys] Reskin Loader jersey patch failed: {e.Message}");
        }
    }

    public static void TrlJerseyPostfix(Player player)
    {
        try
        {
            if (_wanted.Count > 0) Redress(player);
        }
        catch (Exception e)
        {
            Plugin.LogError($"[HubJerseys] Reskin Loader jersey postfix failed: {e.Message}");
        }
    }
}
