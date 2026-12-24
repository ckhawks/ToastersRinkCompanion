using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Client half of the gun mode prototype (server half: Suite's Guns).
///
/// <list type="bullet">
/// <item>Mirrors <c>gun_state</c>: whether the mode is on, the gun table, who holds what.</item>
/// <item>For each player who has drawn a gun (/gun), hides their stick and draws the gun along
/// the stick's aim ray, so the mouse aims it exactly the way it moves the stick.</item>
/// <item>Sends trigger edges and reload requests (<c>gun_input</c>). Everything about a
/// shot, including ammo, is decided by the server.</item>
/// <item>Renders <c>gun_shots</c>: tracer, muzzle flash, impact, sound, the gun's visual
/// kick, and for your own shots an upward kick to your real aim and a hit marker.</item>
/// <item>Renders <c>gun_reload</c> for everyone (gun dips, reload sounds), and your own
/// ammo, damage taken and kills on the HUD.</item>
/// </list>
///
/// Shots are rendered when the server reports them, so your own gun reacts one round
/// trip after you click. Fine for a prototype; prediction is the obvious next step.
/// </summary>
public static class GunMode
{
    public const string InputMessageType = "gun_input";
    public const string SelectMessageType = "gun_select";
    public const string StateMessageType = "gun_state";
    public const string ShotsMessageType = "gun_shots";
    public const string HealthMessageType = "gun_health";
    public const string KillMessageType = "gun_kill";
    public const string ReloadMessageType = "gun_reload";
    public const string AmmoMessageType = "gun_ammo";
    public const string HurtMessageType = "gun_hurt";

    /// <summary>Distance from the stick's raycast origin to the gun's grip, along the aim.</summary>
    private const float HoldDistance = 0.2f;

    /// <summary>Fraction of the model length, from the stock, where the grip pivot sits.</summary>
    private const float GripFraction = 0.3f;

    /// <summary>
    /// How much of the way from the stick's raycast origin (out at the stick hand) to the
    /// body's centre line the gun is pulled sideways. Only the drawn gun moves; shots still
    /// leave from the raycast origin, and at range the difference vanishes.
    /// </summary>
    private const float CentrePull = 0.6f;

    public static bool FeatureEnabled { get; private set; }

    /// <summary>
    /// Whether this player has drawn a gun. An admin turns gun mode on for the server, then
    /// each player picks one with /gun; everyone else keeps their stick but can still be shot.
    /// </summary>
    public static bool IsArmed(ulong clientId)
    {
        return FeatureEnabled && _held.TryGetValue(clientId, out var id) && id != null && _guns.ContainsKey(id);
    }

    public static bool LocalArmed => IsArmed(LocalClientId);

    private static readonly Dictionary<string, GunPayload> _guns = new();
    private static readonly Dictionary<ulong, string> _held = new();
    private static string _defaultGun;

    private static bool _triggerDown;
    private static bool _reloadHeld;

    /// <summary>The fire button went down over a menu; ignore it until released.</summary>
    private static bool _swallowFire;

    /// <summary>Your rounds left as the server last reported, or -1 before it has.</summary>
    private static int _ammo = -1;

    /// <summary>Gun the HUD's ammo counter was last filled for, so a gun switch resets it.</summary>
    private static string _ammoGunId;

    private static GameObject _runnerObject;

    private static readonly AccessTools.FieldRef<StickPositioner, GameObject> RaycastOriginRef =
        AccessTools.FieldRefAccess<StickPositioner, GameObject>("raycastOrigin");

    private static readonly AccessTools.FieldRef<PlayerInput, Vector2> MinStickAngleRef =
        AccessTools.FieldRefAccess<PlayerInput, Vector2>("minimumStickRaycastOriginAngle");

    private static readonly AccessTools.FieldRef<PlayerInput, Vector2> MaxStickAngleRef =
        AccessTools.FieldRefAccess<PlayerInput, Vector2>("maximumStickRaycastOriginAngle");

    // ------------------------------------------------------------------ payloads

    [Serializable]
    public class GunInputPayload
    {
        public bool down;
        public bool reload;
    }

    [Serializable]
    public class GunReloadPayload
    {
        public ulong c;
        public float t;
        public int n;
    }

    [Serializable]
    public class GunAmmoPayload
    {
        public int ammo;
        public int mag;
    }

    [Serializable]
    public class GunHurtPayload
    {
        public float d;
        public float x;
        public float z;
    }

    [Serializable]
    public class GunPayload
    {
        public string id;
        public string name;
        public string model;
        public float length;
        public float aimKick;
        public float soundPitch;
        public float range;

        /// <summary>Damage per pellet; a shotgun fires several.</summary>
        public float damage;
        public int pellets;
        public float fireInterval;
        public bool automatic;
        public float spread;
        public string sound;
        public string actionSound;
        public float actionDelay;
        public string casing;
        public float casingLength;
        public float flashSize;
        public int magSize;
        public float reloadTime;
        public string reloadCues;
        public float shellTime;
        public float reloadIntro;
        public float reloadOutro;
        public string shellSound;
        public string finishSound;
        public string magNode;
        public string hideNodes;
        public string soundSet;
        public float soundGainDb;
        public float tailGainDb;
    }

    [Serializable]
    public class HealthPayload
    {
        public ulong c;
        public int hp;
        public bool dead;
        public float respawnIn;

        /// <summary>Seconds of spawn protection left.</summary>
        public float prot;
    }

    [Serializable]
    public class GunKillPayload
    {
        public string killer;
        public bool killerRed;
        public string victim;
        public bool victimRed;
        public string gun;
    }

    [Serializable]
    public class GunHealthPayload
    {
        public float max;
        public HealthPayload[] players;
    }

    [Serializable]
    public class HeldPayload
    {
        public ulong c;
        public string g;
    }

    [Serializable]
    public class GunStatePayload
    {
        public bool enabled;
        public bool swapOnRespawn;
        public string defaultGun;
        public GunPayload[] guns;
        public HeldPayload[] held;
    }

    [Serializable]
    public class ShotPayload
    {
        public ulong c;
        public float[] e;
        public int[] h;
    }

    [Serializable]
    public class GunShotsPayload
    {
        public ShotPayload[] shots;
    }

    // ------------------------------------------------------------------ lifecycle

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<GunStatePayload>(StateMessageType, (_, payload) => ApplyState(payload));
        JsonMessageRouter.RegisterTypedHandler<GunShotsPayload>(ShotsMessageType, (_, payload) => ApplyShots(payload));
        JsonMessageRouter.RegisterTypedHandler<GunHealthPayload>(HealthMessageType, (_, payload) => ApplyHealth(payload));
        JsonMessageRouter.RegisterTypedHandler<GunKillPayload>(KillMessageType, (_, payload) => ApplyKill(payload));
        JsonMessageRouter.RegisterTypedHandler<GunReloadPayload>(ReloadMessageType, (_, payload) => ApplyReload(payload));
        JsonMessageRouter.RegisterTypedHandler<GunAmmoPayload>(AmmoMessageType, (_, payload) => ApplyAmmo(payload));
        JsonMessageRouter.RegisterTypedHandler<GunHurtPayload>(HurtMessageType, (_, payload) => ApplyHurt(payload));
    }

    private static ulong LocalClientId => NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

    private static void ApplyReload(GunReloadPayload payload)
    {
        if (!FeatureEnabled) return;

        var runner = _runnerObject != null ? _runnerObject.GetComponent<GunRunner>() : null;
        runner?.OnReload(payload.c, payload.t, payload.n, GunFor(payload.c));

        if (payload.c == LocalClientId) GunHud.SetReload(payload.t);
    }

    private static void ApplyAmmo(GunAmmoPayload payload)
    {
        if (!FeatureEnabled) return;

        _ammo = payload.ammo;
        _ammoGunId = GunFor(LocalClientId)?.id;
        GunHud.SetAmmo(payload.ammo, payload.mag);
    }

    /// <summary>
    /// Until the server reports, the counter shows a full magazine of whatever you hold;
    /// that is what the server gives you on a switch or a fresh start anyway.
    /// </summary>
    private static void ResetAmmoForHeldGun()
    {
        if (!LocalArmed)
        {
            _ammoGunId = null;
            _ammo = -1;
            return;
        }

        var gun = GunFor(LocalClientId);
        if (gun == null || gun.id == _ammoGunId) return;

        _ammoGunId = gun.id;
        _ammo = gun.magSize;
        GunHud.SetAmmo(gun.magSize, gun.magSize);
    }

    private static void ApplyHurt(GunHurtPayload payload)
    {
        if (!FeatureEnabled) return;

        var source = new Vector3(payload.x, 0f, payload.z);
        GunHud.Hurt(payload.d, source);

        // A dull knock from the side the shot came from, close to the camera.
        var camera = Camera.main;
        if (camera == null) return;

        Vector3 eye = camera.transform.position;
        Vector3 flat = new Vector3(source.x - eye.x, 0f, source.z - eye.z);
        Vector3 at = flat.sqrMagnitude > 0.0001f ? eye + flat.normalized * 1.5f : eye;
        GunAudio.Play(GunAssets.Clip("impact_hard.wav"), at, 0.7f, 0.8f, 20f);
    }

    private static void ApplyKill(GunKillPayload payload)
    {
        if (!FeatureEnabled) return;

        _guns.TryGetValue(payload.gun ?? "", out var gun);
        string localName = PlayerManagerLocal()?.Username;

        if (localName != null && payload.killer == localName && payload.victim != localName)
        {
            GunHud.KillMarker();
            GunAudio.PlayUi(GunAudio.KillChime, 0.5f);
        }

        if (localName != null && payload.victim == localName)
            GunHud.SetKiller(payload.killer == localName ? null : payload.killer, payload.killerRed, gun?.name);

        GunKillfeed.Add(payload.killer, payload.killerRed, payload.victim, payload.victimRed, Silhouette(gun),
            gun?.name ?? payload.gun, localName);
    }

    private static readonly Dictionary<string, Texture2D> _silhouettes = new();

    /// <summary>Killfeed icon for a gun, rasterized from its model the first time it is asked for.</summary>
    private static Texture2D Silhouette(GunPayload gun) => Silhouette(gun, 96, 28);

    private class SilhouetteJob
    {
        public GunPayload Gun;
        public int Width;
        public int Height;
        public string Key;
        public System.Threading.Tasks.Task<GunSilhouette.Raster> Task;
        public readonly List<Action<Texture2D>> Callbacks = new();
    }

    private static readonly Dictionary<string, SilhouetteJob> _silhouetteJobs = new();
    private static readonly List<SilhouetteJob> _silhouetteDone = new();

    /// <summary>
    /// A gun's silhouette without stalling a frame: a cached one comes back at once; otherwise
    /// the model loads on a later frame (one per frame), the drawing runs on a worker thread, and
    /// onReady gets the texture when it's done. Null if it failed.
    /// </summary>
    public static void SilhouetteAsync(GunPayload gun, int width, int height, Action<Texture2D> onReady)
    {
        if (gun?.model == null)
        {
            onReady(null);
            return;
        }

        string key = $"{gun.model}@{width}x{height}";
        if (_silhouettes.TryGetValue(key, out var cached))
        {
            onReady(cached);
            return;
        }

        if (!_silhouetteJobs.TryGetValue(key, out var job))
        {
            job = new SilhouetteJob
            {
                Gun = gun,
                Width = width,
                Height = height,
                Key = key,
            };
            _silhouetteJobs[key] = job;
        }

        job.Callbacks.Add(onReady);
    }

    /// <summary>Moves silhouette jobs along. Called every frame by the gun runner.</summary>
    private static void PumpSilhouettes()
    {
        if (_silhouetteJobs.Count == 0) return;

        bool startedOne = false;
        _silhouetteDone.Clear();

        foreach (var job in _silhouetteJobs.Values)
        {
            if (job.Task == null)
            {
                // Loading a model builds GameObjects, so it stays on this thread: one a frame.
                if (startedOne) continue;
                startedOne = true;

                try
                {
                    var entry = LoadModel(job.Gun);
                    if (entry == null)
                    {
                        _silhouetteDone.Add(job);
                        continue;
                    }

                    var shape = GunSilhouette.Prepare(entry.Prototype, entry.Flipped);
                    int w = job.Width;
                    int h = job.Height;
                    job.Task = System.Threading.Tasks.Task.Run(() => GunSilhouette.Rasterize(shape, w, h));
                }
                catch (Exception e)
                {
                    Plugin.LogError($"GunMode silhouette for {job.Gun.model} failed: {e.Message}");
                    _silhouetteDone.Add(job);
                }

                continue;
            }

            if (job.Task.IsCompleted) _silhouetteDone.Add(job);
        }

        foreach (var job in _silhouetteDone)
        {
            _silhouetteJobs.Remove(job.Key);

            Texture2D texture = null;
            if (job.Task != null && job.Task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
                texture = GunSilhouette.ToTexture(job.Task.Result);
            else if (job.Task?.Exception != null)
                Plugin.LogError($"GunMode silhouette for {job.Gun.model} failed: {job.Task.Exception.GetBaseException().Message}");

            _silhouettes[job.Key] = texture;
            foreach (var callback in job.Callbacks)
            {
                try { callback(texture); }
                catch (Exception e) { Plugin.LogError($"GunMode silhouette callback failed: {e.Message}"); }
            }
        }
    }

    /// <summary>A gun's silhouette at any size, cached per model and size.</summary>
    public static Texture2D Silhouette(GunPayload gun, int width, int height)
    {
        if (gun?.model == null) return null;
        string key = $"{gun.model}@{width}x{height}";
        if (_silhouettes.TryGetValue(key, out var cached)) return cached;

        Texture2D texture = null;
        try
        {
            var entry = LoadModel(gun);
            if (entry != null) texture = GunSilhouette.Build(entry.Prototype, entry.Flipped, width, height);
        }
        catch (Exception e)
        {
            Plugin.LogError($"GunMode silhouette for {gun.model} failed: {e.Message}");
        }

        _silhouettes[key] = texture;
        return texture;
    }

    private static void ApplyHealth(GunHealthPayload payload)
    {
        if (!FeatureEnabled || payload.players == null || NetworkManager.Singleton == null) return;

        ulong localId = NetworkManager.Singleton.LocalClientId;
        float now = Time.time;
        foreach (var entry in payload.players)
        {
            if (entry == null) continue;

            if (entry.prot > 0f) _protectedUntil[entry.c] = now + entry.prot;
            else _protectedUntil.Remove(entry.c);

            if (entry.c != localId) continue;

            GunHud.SetHealth(entry.hp, payload.max, entry.dead, entry.respawnIn);
            GunHud.SetProtected(entry.prot);
        }
    }

    /// <summary>When each skater's spawn protection runs out, as the server last reported.</summary>
    private static readonly Dictionary<ulong, float> _protectedUntil = new();

    /// <summary>Seconds of spawn protection this skater has left, 0 when none.</summary>
    public static float ProtectionLeft(ulong clientId)
    {
        return _protectedUntil.TryGetValue(clientId, out float until) ? Mathf.Max(0f, until - Time.time) : 0f;
    }

    // ------------------------------------------------------------------ weapon menu

    /// <summary>Every gun the server offers, in its order.</summary>
    public static IEnumerable<GunPayload> Guns => _guns.Values;

    /// <summary>Whether a pick made mid-fight waits for the next respawn.</summary>
    public static bool SwapOnRespawn { get; private set; }

    /// <summary>The gun you hold, or null.</summary>
    public static string LocalHeldId => _held.TryGetValue(LocalClientId, out var id) ? id : null;

    /// <summary>Asks the server for a gun. It draws it now or on your next respawn.</summary>
    public static void RequestGun(string gunId)
    {
        try
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsConnectedClient) return;

            JsonMessageRouter.SendMessage(SelectMessageType, NetworkManager.ServerClientId,
                new GunSelectPayload { gun = gunId });
        }
        catch (Exception e)
        {
            Plugin.LogError($"GunMode select send failed: {e.Message}");
        }
    }

    [Serializable]
    public class GunSelectPayload
    {
        public string gun;
    }

    /// <summary>Drops all gun state and puts every stick back. Called on disconnect.</summary>
    public static void Clear()
    {
        FeatureEnabled = false;
        _triggerDown = false;
        _reloadHeld = false;
        _ammo = -1;
        _ammoGunId = null;
        _guns.Clear();
        _held.Clear();
        _protectedUntil.Clear();
        _silhouetteJobs.Clear();
        SwapOnRespawn = false;

        if (_runnerObject != null) Object.Destroy(_runnerObject);
        _runnerObject = null;

        GunAudio.Teardown();
        GunHud.Hide();
        GunKillfeed.Hide();
        GunMenu.Hide();
        SpawnShields.Clear();
        StickModifiers.Reapply();
    }

    /// <summary>
    /// Plugin disable. Lets go of the trigger (telling the server, so run it while the message
    /// router is up), destroys the runner at once (which puts every stick back and removes
    /// held guns, dropped magazines, effects and the HUD), then everything <see cref="Clear"/>
    /// keeps across sessions: the loaded GLB prototypes with their meshes and materials, the
    /// silhouette textures, the shared assets and generated textures.
    /// </summary>
    public static void Teardown()
    {
        try { ForceRelease(); }
        catch (Exception e) { Plugin.LogError($"GunMode release failed: {e.Message}"); }

        // Deactivated first so its LateUpdate cannot run again this frame against torn-down
        // state; its OnDestroy (sticks back, held guns and effects gone) still runs at frame end.
        if (_runnerObject != null)
        {
            try
            {
                _runnerObject.SetActive(false);
                Object.Destroy(_runnerObject);
            }
            catch (Exception e) { Plugin.LogError($"GunMode runner destroy failed: {e.Message}"); }
        }

        _runnerObject = null;

        try { Clear(); }
        catch (Exception e) { Plugin.LogError($"GunMode clear failed: {e.Message}"); }

        _defaultGun = null;
        _swallowFire = false;
        _silhouetteDone.Clear();

        // In-flight silhouette tasks finish on their worker thread and are dropped: nothing
        // pumps them once the jobs are cleared.
        foreach (var texture in _silhouettes.Values)
            if (texture != null) Object.Destroy(texture);
        _silhouettes.Clear();

        foreach (var entry in _models.Values)
        {
            if (entry?.Prototype == null) continue;
            DestroyModelAssets(entry.Prototype);
            Object.Destroy(entry.Prototype);
        }

        _models.Clear();
        _failedModels.Clear();

        if (_placeholderMaterial != null) Object.Destroy(_placeholderMaterial);
        _placeholderMaterial = null;
        _litShader = null;
        _unlitShader = null;

        try { GunHud.Teardown(); }
        catch (Exception e) { Plugin.LogError($"GunHud teardown failed: {e.Message}"); }

        try { GunMenu.Teardown(); }
        catch (Exception e) { Plugin.LogError($"GunMenu teardown failed: {e.Message}"); }

        try { GunKillfeed.Hide(); }
        catch (Exception e) { Plugin.LogError($"GunKillfeed teardown failed: {e.Message}"); }

        try { SpawnShields.Clear(); }
        catch (Exception e) { Plugin.LogError($"SpawnShields teardown failed: {e.Message}"); }

        try { GunAudio.Teardown(); }
        catch (Exception e) { Plugin.LogError($"GunAudio teardown failed: {e.Message}"); }

        try { GunAssets.Teardown(); }
        catch (Exception e) { Plugin.LogError($"GunAssets teardown failed: {e.Message}"); }
    }

    /// <summary>The meshes and materials GlbLoader built for a prototype; destroying the GameObject leaves them.</summary>
    private static void DestroyModelAssets(GameObject prototype)
    {
        foreach (var filter in prototype.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh != null) Object.Destroy(filter.sharedMesh);

        foreach (var renderer in prototype.GetComponentsInChildren<MeshRenderer>(true))
            foreach (var material in renderer.sharedMaterials)
                if (material != null) Object.Destroy(material);
    }

    private static void ApplyState(GunStatePayload payload)
    {
        FeatureEnabled = payload.enabled;

        _guns.Clear();
        if (payload.guns != null)
            foreach (var gun in payload.guns)
                if (gun?.id != null) _guns[gun.id] = gun;

        _held.Clear();
        if (payload.held != null)
            foreach (var held in payload.held)
                if (held?.g != null) _held[held.c] = held.g;

        _defaultGun = payload.defaultGun;
        SwapOnRespawn = payload.swapOnRespawn;

        // Shot sound sets are a few MB of WAVs each; read them now rather than on the first shot.
        // The weapon menu's silhouettes start drawing now too, a model a frame.
        if (FeatureEnabled)
            foreach (var gun in _guns.Values)
            {
                GunAssets.Set(gun.soundSet);
                GunMenu.Warm(gun);
            }

        if (FeatureEnabled && _runnerObject == null)
        {
            _runnerObject = new GameObject("TRC_GunMode");
            Object.DontDestroyOnLoad(_runnerObject);
            _runnerObject.AddComponent<GunRunner>();
        }
        else if (!FeatureEnabled && _runnerObject != null)
        {
            // The runner restores the sticks in OnDestroy.
            Object.Destroy(_runnerObject);
            _runnerObject = null;
            GunMenu.Hide();
            SpawnShields.Clear();
        }

        if (!LocalArmed)
        {
            ForceRelease();
            _ammo = -1;
            _ammoGunId = null;
        }
        else
        {
            ResetAmmoForHeldGun();
        }

        if (FeatureEnabled) GunHud.SetArmed(LocalArmed);

        // Drawing a gun raises that player's stick aim limits on the server; ours must match
        // or the compressed aim angle decodes wrong on one side. Who is armed can change with
        // any state, so always re-apply.
        StickModifiers.Reapply();
    }

    private static GunPayload GunFor(ulong clientId)
    {
        if (_held.TryGetValue(clientId, out var id) && _guns.TryGetValue(id, out var gun)) return gun;
        if (_defaultGun != null && _guns.TryGetValue(_defaultGun, out var fallback)) return fallback;
        return null;
    }

    // ------------------------------------------------------------------ input

    public static void ForceRelease()
    {
        if (!_triggerDown) return;
        SetTrigger(false);
    }

    private static void SetTrigger(bool down)
    {
        _triggerDown = down;
        SendInput(false);

        // Clicking on an empty or reloading gun gets the click of a dry hammer. A gun that
        // loads shell by shell with a round in is not dry: the click stops the reload and fires.
        bool shellByShell = GunFor(LocalClientId)?.shellTime > 0f;
        bool dry = _ammo == 0 || (GunHud.Reloading && !shellByShell);
        if (down && dry) GunAudio.PlayUi(GunAssets.Clip("CHAS_dryfire.wav"), 0.6f);
    }

    private static void SendInput(bool reload)
    {
        try
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsConnectedClient) return;

            JsonMessageRouter.SendMessage(InputMessageType, NetworkManager.ServerClientId,
                new GunInputPayload
                {
                    down = _triggerDown,
                    reload = reload,
                });
        }
        catch (Exception e)
        {
            Plugin.LogError($"GunMode trigger send failed: {e.Message}");
        }
    }

    [HarmonyPatch(typeof(PlayerInput), "Update")]
    public static class GunInputUpdatePatch
    {
        [HarmonyPostfix]
        public static void Postfix(PlayerInput __instance)
        {
            try
            {
                if (!FeatureEnabled) return;
                if (NetworkManager.Singleton == null) return;
                if (__instance.OwnerClientId != NetworkManager.Singleton.LocalClientId) return;
                if (!MessagingHandler.connectedToToastersRink) return;
                if (Plugin.fireAction == null) return;

                // No gun drawn: the fire and reload binds stay the game's (Track, Respawn Puck).
                if (!LocalArmed)
                {
                    ForceRelease();
                    _reloadHeld = false;
                    return;
                }

                // Any menu, chat, the scoreboard cursor or one of our panels: clicks belong to
                // the UI. A press that started there stays ignored until it is let go, so
                // closing a menu with the button still down does not open fire.
                var ui = GlobalStateManager.UIState;
                bool uiOpen = ChatCompat.IsChatFocused
                              || ToastersRinkCompanion.modifiers.ModifierPanelUI.IsVisible
                              || ui.IsMouseRequired
                              || ui.IsGameInputBlocked;

                if (uiOpen)
                {
                    ForceRelease();
                    _swallowFire = Plugin.fireAction.IsPressed();
                    _reloadHeld = Plugin.reloadAction != null && Plugin.reloadAction.IsPressed();
                    return;
                }

                if (_swallowFire)
                {
                    if (Plugin.fireAction.IsPressed()) return;
                    _swallowFire = false;
                }

                // Reload is sent on the press only; the server ignores it on a full magazine.
                bool reload = Plugin.reloadAction != null && Plugin.reloadAction.IsPressed();
                if (reload && !_reloadHeld) SendInput(true);
                _reloadHeld = reload;

                bool pressed = Plugin.fireAction.IsPressed();
                if (pressed == _triggerDown) return;

                SetTrigger(pressed);
            }
            catch (Exception e)
            {
                Plugin.LogError($"GunMode input update failed: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Left click is the game's Track bind, which swings the camera onto the puck. With
    /// the fire bind on the same button that would yank the view every time you shoot,
    /// so Track is held off while the trigger is pressed.
    /// </summary>
    [HarmonyPatch(typeof(PlayerInput), "UpdateInputs")]
    public static class GunSuppressTrackPatch
    {
        [HarmonyPostfix]
        public static void Postfix(PlayerInput __instance)
        {
            if (!LocalArmed) return;
            if (Plugin.fireAction == null || !Plugin.fireAction.IsPressed()) return;
            if (NetworkManager.Singleton == null) return;
            if (__instance.OwnerClientId != NetworkManager.Singleton.LocalClientId) return;

            __instance.TrackInput.ClientValue = false;
        }
    }

    // ------------------------------------------------------------------ shots

    private static void ApplyShots(GunShotsPayload payload)
    {
        if (!FeatureEnabled || payload.shots == null) return;

        var runner = _runnerObject != null ? _runnerObject.GetComponent<GunRunner>() : null;
        if (runner == null) return;

        ulong localId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

        foreach (var shot in payload.shots)
        {
            if (shot?.e == null) continue;

            var gun = GunFor(shot.c);
            runner.RenderShot(shot, gun);

            if (shot.c != localId) continue;

            if (gun != null) KickLocalAim(gun.aimKick);

            int hit = shot.h != null ? Array.IndexOf(shot.h, 3) : -1;
            if (hit >= 0 && hit * 3 + 2 < shot.e.Length)
            {
                GunHud.HitMarker(new Vector3(shot.e[hit * 3], shot.e[hit * 3 + 1], shot.e[hit * 3 + 2]));
                GunAudio.PlayUi(GunAudio.HitTick, 0.45f);
            }
        }
    }

    /// <summary>
    /// Recoil that actually moves your aim: the stick angle is client-authoritative, so
    /// nudging it here is sent to the server like any other mouse movement.
    /// </summary>
    private static void KickLocalAim(float degrees)
    {
        try
        {
            var player = PlayerManagerLocal();
            var input = player?.PlayerInput;
            if (input == null) return;

            Vector2 angle = input.StickRaycastOriginAngleInput.ClientValue;
            angle.x -= degrees;
            angle.y += Random.Range(-0.35f, 0.35f) * degrees;

            Vector2 min = MinStickAngleRef(input);
            Vector2 max = MaxStickAngleRef(input);
            angle.x = Mathf.Clamp(angle.x, min.x, max.x);
            angle.y = Mathf.Clamp(angle.y, min.y, max.y);

            input.StickRaycastOriginAngleInput.ClientValue = angle;
        }
        catch (Exception e)
        {
            Plugin.LogError($"GunMode aim kick failed: {e.Message}");
        }
    }

    private static Player PlayerManagerLocal()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return null;

        foreach (var player in PlayerRegistry.GetPlayers(false))
            if (player != null && player.OwnerClientId == nm.LocalClientId) return player;

        return null;
    }

    // ------------------------------------------------------------------ models

    private class ModelEntry
    {
        public GameObject Prototype;
        public Vector3 Pivot;
        public Vector3 Muzzle;
        public Vector3 Ejection;
        public float SourceLength;

        /// <summary>Model is turned 180 degrees about Y so its barrel faces +Z.</summary>
        public bool Flipped;

        /// <summary>The magazine was split off as the prototype's "Part" child.</summary>
        public bool HasMagazine;
    }

    private static readonly Dictionary<string, ModelEntry> _models = new();
    private static readonly HashSet<string> _failedModels = new();

    private static Shader _litShader;
    private static Shader _unlitShader;

    /// <summary>Shared by every placeholder box drawn for a gun whose model failed to load.</summary>
    private static Material _placeholderMaterial;

    private static Shader LitShader =>
        _litShader ??= Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

    private static Shader UnlitShader =>
        _unlitShader ??= Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? LitShader;

    /// <summary>
    /// Builds a held gun: a root whose +Z is the barrel and whose origin is the grip,
    /// with a "Muzzle" child at the barrel tip. Falls back to a plain box if the model
    /// file is missing or unreadable, so the mode still plays.
    /// </summary>
    /// <param name="magazine">The magazine child, when the model has one split off.</param>
    /// <param name="metresToModel">Multiply a distance in metres by this to get model-local units.</param>
    private static GameObject BuildGun(GunPayload gun, out Transform muzzle, out Transform ejection, out Transform magazine,
        out float metresToModel)
    {
        var root = new GameObject($"Gun_{gun?.id ?? "unknown"}");
        float length = gun != null && gun.length > 0f ? gun.length : 0.9f;

        var entry = gun != null ? LoadModel(gun) : null;
        magazine = null;
        metresToModel = 1f;

        Vector3 muzzleLocal;
        Vector3 ejectionLocal;
        if (entry != null)
        {
            float scale = length / entry.SourceLength;

            var model = Object.Instantiate(entry.Prototype, root.transform, false);
            model.transform.localScale = Vector3.one * scale;
            model.transform.localRotation = entry.Flipped ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
            model.transform.localPosition = -entry.Pivot * scale;
            model.SetActive(true);

            if (entry.HasMagazine) magazine = model.transform.Find("Part");
            metresToModel = 1f / scale;

            muzzleLocal = (entry.Muzzle - entry.Pivot) * scale;
            ejectionLocal = (entry.Ejection - entry.Pivot) * scale;
        }
        else
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(box.GetComponent<Collider>());
            box.transform.SetParent(root.transform, false);
            box.transform.localScale = new Vector3(0.06f, 0.12f, length);
            box.transform.localPosition = new Vector3(0f, 0f, length * (0.5f - GripFraction));

            var renderer = box.GetComponent<MeshRenderer>();
            if (_placeholderMaterial == null)
            {
                _placeholderMaterial = new Material(LitShader);
                if (_placeholderMaterial.HasProperty("_BaseColor"))
                    _placeholderMaterial.SetColor("_BaseColor", new Color(0.12f, 0.12f, 0.12f));
            }

            renderer.sharedMaterial = _placeholderMaterial;

            muzzleLocal = new Vector3(0f, 0.03f, length * (1f - GripFraction));
            ejectionLocal = new Vector3(0.03f, 0.05f, length * 0.1f);
        }

        var muzzleObject = new GameObject("Muzzle");
        muzzleObject.transform.SetParent(root.transform, false);
        muzzleObject.transform.localPosition = muzzleLocal;
        muzzle = muzzleObject.transform;

        var ejectionObject = new GameObject("Ejection");
        ejectionObject.transform.SetParent(root.transform, false);
        ejectionObject.transform.localPosition = ejectionLocal;
        ejection = ejectionObject.transform;

        return root;
    }

    private static ModelEntry LoadModel(GunPayload gun)
    {
        string file = gun?.model;
        if (string.IsNullOrEmpty(file)) return null;

        // The same file can be loaded with a different part split off or hidden.
        string key = $"{file}|{gun.magNode}|{gun.hideNodes}";
        if (_models.TryGetValue(key, out var cached)) return cached;
        if (_failedModels.Contains(key)) return null;

        string path = Path.Combine(PrefabHelper.PluginDataDirectory, "guns", file);

        try
        {
            if (!File.Exists(path))
            {
                Plugin.LogError($"GunMode model not found at {path}; using a placeholder.");
                _failedModels.Add(key);
                return null;
            }

            var hidden = string.IsNullOrEmpty(gun.hideNodes) ? null : new HashSet<string>(gun.hideNodes.Split(';'));
            var loaded = GlbLoader.Load(path, LitShader, gun.magNode, hidden);
            if (!string.IsNullOrEmpty(gun.magNode) && loaded.Part == null)
                Plugin.LogError($"GunMode: {file} has no node called {gun.magNode}; its magazine will not move.");
            Object.DontDestroyOnLoad(loaded.Root);

            // Most exports point the barrel down glTF -Z (Unity +Z after the handedness
            // flip), but not all: the AS Val's points the other way. A Muzzle node behind
            // the middle of the gun gives that away, and the model is turned round. Every
            // point below is then measured in the turned frame.
            bool flipped = loaded.Muzzle.HasValue && loaded.Muzzle.Value.z < loaded.Bounds.center.z;
            Vector3 Turn(Vector3 v) => flipped ? new Vector3(-v.x, v.y, -v.z) : v;

            var b = new Bounds(Turn(loaded.Bounds.center), loaded.Bounds.size);
            var pivot = new Vector3(b.center.x, b.center.y, b.min.z + b.size.z * GripFraction);

            // No Muzzle node: assume the bore sits a little above the middle of the gun,
            // which is where a grip and magazine hanging underneath put it.
            var muzzle = loaded.Muzzle.HasValue ? Turn(loaded.Muzzle.Value) : new Vector3(b.center.x, b.center.y + b.size.y * 0.15f, b.max.z);

            // No Ejection node: the right side of the receiver, just ahead of the grip.
            var ejection = loaded.Ejection.HasValue ? Turn(loaded.Ejection.Value) : new Vector3(b.max.x, b.center.y + b.size.y * 0.15f, pivot.z + b.size.z * 0.12f);

            var entry = new ModelEntry
            {
                Prototype = loaded.Root,
                Pivot = pivot,
                Muzzle = muzzle,
                Ejection = ejection,
                SourceLength = Mathf.Max(0.001f, b.size.z),
                Flipped = flipped,
                HasMagazine = loaded.Part != null,
            };

            _models[key] = entry;
            Plugin.Log($"GunMode loaded {file} ({b.size.z:F2} units long{(flipped ? ", turned round" : "")})");
            return entry;
        }
        catch (Exception e)
        {
            Plugin.LogError($"GunMode failed to load {file}: {e.Message}");
            _failedModels.Add(key);
            return null;
        }
    }

    // ------------------------------------------------------------------ runner

    /// <summary>
    /// Per-frame driver: keeps sticks hidden, keeps a gun on every player, poses it, draws
    /// your crosshair, and runs the shot effects. Destroying it puts every stick back.
    /// </summary>
    private sealed class GunRunner : MonoBehaviour
    {
        private class Held
        {
            public GameObject Root;
            public Transform Muzzle;
            public Transform Ejection;
            public string GunId;
            public bool Local;
            public float Kick;
            public float ReloadStart;
            public float ReloadEnd;

            /// <summary>Shell-by-shell guns keep their magazine; nothing drops.</summary>
            public bool ShellByShell;

            public Transform Magazine;
            public Vector3 MagazineRest;
            public Quaternion MagazineRestRotation;
            public float MetresToModel;

            /// <summary>The old magazine has fallen out during the current reload.</summary>
            public bool MagazineDropped;

            // Sway: the gun's lag behind the body, in the body's frame (x right, y up, z forward).
            public bool HasMotion;
            public Vector3 LastBodyPosition;
            public Vector3 BodyVelocity;
            public Vector3 SwayOffset;
            public Vector3 SwayVelocity;
        }

        /// <summary>A spent magazine falling to the ice and lying there for a while.</summary>
        private class DroppedMag
        {
            public GameObject Object;
            public Vector3 Velocity;
            public Vector3 Spin;
            public bool Resting;
            public int Bounces;
            public float Born;
        }

        private readonly List<DroppedMag> _droppedMags = new();

        // Reload progress (0 to 1) at which the old magazine falls out, and the span over
        // which the new one slides up into the well. Matches the cue timings in Suite: the
        // action sound at about 0.12, the mag-in click at 0.55 to 0.6.
        private const float MagDropAt = 0.12f;
        private const float MagInsertStart = 0.36f;
        private const float MagInsertEnd = 0.57f;

        /// <summary>How far below the well the new magazine starts, in metres.</summary>
        private const float MagInsertDistance = 0.22f;

        private const float DroppedMagLife = 15f;
        private const int MaxDroppedMags = 24;

        /// <summary>A reload sound waiting for its moment. Dropped if that reload is cut short.</summary>
        private class Cue
        {
            public ulong Key;
            public float ReloadStart;
            public float At;
            public AudioClip Clip;
        }

        private readonly List<Cue> _cues = new();

        /// <summary>Degrees the gun pitches down and rolls over at the middle of a reload.</summary>
        private const float ReloadPitch = 28f;
        private const float ReloadRoll = 35f;

        private const float KickRecovery = 9f;

        // Sway: a spring that lets the gun lag the skater's acceleration, then settles. Visual
        // only; shots and the crosshair follow the real aim ray, never the drawn gun.
        // Turn SwayStrength down to soften all of it at once.
        private const float SwayStrength = 1f;
        private const float SwayStiffness = 120f;
        private const float SwayDamping = 12f;
        private const float SwayAccelGain = 0.7f;
        private const float SwayMaxAccel = 40f;
        private const float SwayMaxOffset = 0.07f;

        /// <summary>Jumps and landings move the gun this much less than skating does.</summary>
        private const float SwayVerticalScale = 0.3f;
        private const float SwayRollPerMetre = 160f;
        private const float SwayPitchPerMetre = 120f;

        /// <summary>Bob height per m/s of speed, and how fast it cycles. Small: skating glides.</summary>
        private const float BobPerSpeed = 0.0012f;
        private const float BobFrequency = 9f;

        /// <summary>
        /// Moves the spring one frame from the body's motion. Acceleration pushes the gun the other
        /// way: speeding up pulls it back, braking throws it forward, carving swings it outward,
        /// and a jump lifts it until the landing dips it.
        /// </summary>
        private static void TickSway(Held held, PlayerBody body, float dt)
        {
            Vector3 position = body.transform.position;

            // Respawns and the first frame teleport the body; start over instead of whipping.
            if (!held.HasMotion || dt <= 0f || (position - held.LastBodyPosition).sqrMagnitude > 4f)
            {
                held.HasMotion = true;
                held.LastBodyPosition = position;
                held.BodyVelocity = Vector3.zero;
                held.SwayOffset = Vector3.zero;
                held.SwayVelocity = Vector3.zero;
                return;
            }

            // Smoothed, since other skaters' positions arrive in network steps.
            Vector3 rawVelocity = (position - held.LastBodyPosition) / dt;
            Vector3 velocity = Vector3.Lerp(held.BodyVelocity, rawVelocity, 1f - Mathf.Exp(-dt * 20f));
            Vector3 acceleration = (velocity - held.BodyVelocity) / dt;
            held.LastBodyPosition = position;
            held.BodyVelocity = velocity;

            // Raw acceleration already carries the jump: up on take-off, gravity in the air (the
            // gun floats up), a hard stop on landing (it dips).
            acceleration = Vector3.ClampMagnitude(acceleration, SwayMaxAccel);
            Vector3 local = body.transform.InverseTransformDirection(acceleration);
            local.y *= SwayVerticalScale;

            Vector3 force = -SwayStiffness * held.SwayOffset - SwayDamping * held.SwayVelocity
                            - SwayAccelGain * SwayStrength * local;
            held.SwayVelocity += force * dt;
            held.SwayOffset += held.SwayVelocity * dt;
        }

        /// <summary>
        /// The offset as drawn: eases toward the limit instead of stopping dead at it, so a big
        /// shove reads as the gun straining, not hitting a wall.
        /// </summary>
        private static Vector3 SoftLimit(Vector3 offset)
        {
            float max = SwayMaxOffset * SwayStrength;
            float length = offset.magnitude;
            if (length < 0.0001f || max <= 0f) return Vector3.zero;

            return offset * (max * (float)Math.Tanh(length / max) / length);
        }

        /// <summary>
        /// Other players' guns are drawn this much bigger than your own. At true size they
        /// read as toys from across the rink, while your own looks right in your hands.
        /// </summary>
        private const float RemoteGunScale = 1.4f;

        private readonly Dictionary<ulong, Held> _heldGuns = new();
        private readonly Dictionary<Stick, (Renderer[] Renderers, bool[] WasEnabled)> _hiddenSticks = new();
        private readonly HashSet<ulong> _seen = new();
        private readonly List<ulong> _stale = new();
        private readonly List<Stick> _deadSticks = new();

        private GunCrosshair _crosshair;
        private GunFx _fx;

        private void Awake()
        {
            _crosshair = new GunCrosshair(transform, UnlitShader);
            _fx = new GunFx(transform, UnlitShader, LitShader);
            GunHud.Show();
        }

        private void LateUpdate()
        {
            _seen.Clear();
            bool crosshairShown = false;
            ulong localId = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

            foreach (var player in PlayerRegistry.GetPlayers(true))
            {
                if (player == null || player.Stick == null || player.StickPositioner == null) continue;

                // Only players who drew a gun swap their stick for it. Their held gun, if they
                // just put it away, is cleaned up below as unseen.
                if (!IsArmed(player.OwnerClientId))
                {
                    ShowStick(player.Stick);
                    continue;
                }

                HideStick(player.Stick);

                // Replay clones share the real player's client id; key them apart.
                ulong key = player.IsReplay ? player.OwnerClientId | (1UL << 63) : player.OwnerClientId;
                _seen.Add(key);

                bool isLocal = player.OwnerClientId == localId && !player.IsReplay;
                var gun = GunFor(player.OwnerClientId);
                var held = EnsureHeld(key, gun, isLocal);
                if (held == null) continue;

                if (!Pose(player, held, isLocal, out Vector3 origin, out Vector3 aim)) continue;

                if (isLocal && gun != null)
                {
                    _crosshair.Show(origin, aim, held.Muzzle.position, gun.range > 0f ? gun.range : 60f, gun.spread,
                        player.PlayerBody);
                    crosshairShown = true;
                }
            }

            if (!crosshairShown) _crosshair.Hide();

            ResetAmmoForHeldGun();
            TickCues();
            TickDroppedMags(Time.deltaTime);

            _stale.Clear();
            foreach (var kvp in _heldGuns)
                if (!_seen.Contains(kvp.Key)) _stale.Add(kvp.Key);

            foreach (var key in _stale)
            {
                if (_heldGuns[key].Root != null) Destroy(_heldGuns[key].Root);
                _heldGuns.Remove(key);
            }

            // Sticks that despawned leave dead keys behind.
            _deadSticks.Clear();
            foreach (var kvp in _hiddenSticks)
                if (kvp.Key == null) _deadSticks.Add(kvp.Key);
            foreach (var stick in _deadSticks) _hiddenSticks.Remove(stick);

            _fx.Tick(Time.deltaTime);
            GunHud.Tick();
            GunKillfeed.Tick();
            GunMenu.Tick();
            PumpSilhouettes();
            SpawnShields.Tick(localId, UnlitShader);
        }

        private void HideStick(Stick stick)
        {
            if (!_hiddenSticks.TryGetValue(stick, out var entry))
            {
                var renderers = stick.GetComponentsInChildren<Renderer>(true);
                var wasEnabled = new bool[renderers.Length];
                for (int i = 0; i < renderers.Length; i++) wasEnabled[i] = renderers[i].enabled;

                entry = (renderers, wasEnabled);
                _hiddenSticks[stick] = entry;
            }

            // Re-checked every frame: skin and tape changes can switch renderers back on.
            foreach (var renderer in entry.Renderers)
                if (renderer != null && renderer.enabled) renderer.enabled = false;
        }

        /// <summary>Puts back a stick hidden by <see cref="HideStick"/>, for a player who put their gun away.</summary>
        private void ShowStick(Stick stick)
        {
            if (!_hiddenSticks.TryGetValue(stick, out var entry)) return;

            var (renderers, wasEnabled) = entry;
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null && wasEnabled[i]) renderers[i].enabled = true;

            _hiddenSticks.Remove(stick);
        }

        private Held EnsureHeld(ulong key, GunPayload gun, bool isLocal)
        {
            string gunId = gun?.id;

            if (_heldGuns.TryGetValue(key, out var held))
            {
                if (held.GunId == gunId && held.Local == isLocal && held.Root != null) return held;
                if (held.Root != null) Destroy(held.Root);
            }

            var root = BuildGun(gun, out var muzzle, out var ejection, out var magazine, out float metresToModel);
            root.transform.localScale = Vector3.one * (isLocal ? 1f : RemoteGunScale);

            held = new Held
            {
                Root = root,
                Muzzle = muzzle,
                Ejection = ejection,
                GunId = gunId,
                Local = isLocal,
                ShellByShell = gun != null && gun.shellTime > 0f,
                Magazine = magazine,
                MagazineRest = magazine != null ? magazine.localPosition : Vector3.zero,
                MagazineRestRotation = magazine != null ? magazine.localRotation : Quaternion.identity,
                MetresToModel = metresToModel,
            };

            _heldGuns[key] = held;
            return held;
        }

        public void OnReload(ulong clientId, float seconds, int shells, GunPayload gun)
        {
            if (!_heldGuns.TryGetValue(clientId, out var held)) return;

            float now = Time.time;

            if (seconds <= 0f)
            {
                held.ReloadEnd = 0f;
                _cues.RemoveAll(cue => cue.Key == clientId);
                return;
            }

            held.ReloadStart = now;
            held.ReloadEnd = now + seconds;
            held.MagazineDropped = false;

            // Shell by shell: one sound per shell actually loaded, then the finish (the pump).
            if (gun != null && gun.shellTime > 0f)
            {
                for (int i = 0; i < shells; i++)
                    AddCue(clientId, now, now + gun.reloadIntro + (i + 1) * gun.shellTime - 0.05f, gun.shellSound);

                AddCue(clientId, now, now + seconds - gun.reloadOutro + 0.05f, gun.finishSound);
                return;
            }

            if (string.IsNullOrEmpty(gun?.reloadCues)) return;

            foreach (var entry in gun.reloadCues.Split(';'))
            {
                int at = entry.LastIndexOf('@');
                if (at <= 0) continue;
                if (!float.TryParse(entry.Substring(at + 1), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float fraction)) continue;

                AddCue(clientId, now, now + seconds * fraction, entry.Substring(0, at).Trim());
            }
        }

        private void AddCue(ulong clientId, float reloadStart, float at, string sound)
        {
            if (string.IsNullOrEmpty(sound)) return;

            _cues.Add(new Cue
            {
                Key = clientId,
                ReloadStart = reloadStart,
                At = at,
                Clip = GunAssets.Clip(sound),
            });
        }

        private void TickCues()
        {
            float now = Time.time;

            for (int i = _cues.Count - 1; i >= 0; i--)
            {
                var cue = _cues[i];
                if (now < cue.At) continue;

                _cues.RemoveAt(i);

                // The holder left, switched guns or restarted the reload since.
                if (!_heldGuns.TryGetValue(cue.Key, out var held) || held.Root == null) continue;
                if (held.ReloadStart != cue.ReloadStart || held.ReloadEnd <= 0f) continue;
                if (cue.Clip == null) continue;

                GunAudio.Play(cue.Clip, held.Root.transform.position, 1f, held.Local ? 0.75f : 0.55f, 25f);
            }
        }

        /// <summary>Poses the gun and reports the shot ray it implies. False when the player has no aim yet.</summary>
        private bool Pose(Player player, Held held, bool isLocal, out Vector3 rayOrigin, out Vector3 aim)
        {
            rayOrigin = Vector3.zero;
            aim = Vector3.forward;

            GameObject origin = RaycastOriginRef(player.StickPositioner);
            var input = player.PlayerInput;
            if (origin == null || origin.transform.parent == null || input == null)
            {
                held.Root.SetActive(false);
                return false;
            }

            if (!held.Root.activeSelf) held.Root.SetActive(true);

            // Your own gun follows the raw local input so it tracks the mouse with no
            // network delay. b1676 no longer relays stick aim to other clients, so everyone
            // else's points from the raycast origin at their replicated blade handle, which
            // the server placed along the same ray it shoots down.
            rayOrigin = origin.transform.position;
            Transform parent = origin.transform.parent;
            if (isLocal || player.Stick == null)
            {
                aim = parent.rotation * Quaternion.Euler(input.StickRaycastOriginAngleInput.ClientValue) * Vector3.forward;
            }
            else
            {
                Vector3 toBlade = player.Stick.BladeHandlePosition - rayOrigin;
                aim = toBlade.sqrMagnitude > 0.0001f ? toBlade.normalized : parent.forward;
            }

            held.Kick = Mathf.MoveTowards(held.Kick, 0f, Time.deltaTime * KickRecovery * Mathf.Max(0.2f, held.Kick));

            Vector3 position = rayOrigin + aim * HoldDistance - aim * (held.Kick * 0.08f);

            // The raycast origin sits out at the stick hand; bring the gun in toward the
            // middle of the body so it reads as held in front, not off to one side.
            var body = player.PlayerBody;
            if (body != null)
            {
                Vector3 right = body.transform.right;
                position += right * (Vector3.Dot(body.transform.position - rayOrigin, right) * CentrePull);
            }

            // Reload: dip the nose and roll the gun over, easing in and out at the ends.
            float dip = 0f;
            if (held.ReloadEnd > Time.time)
            {
                float progress = Mathf.InverseLerp(held.ReloadStart, held.ReloadEnd, Time.time);
                dip = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(progress, 1f - progress) / 0.15f));
                position -= parent.up * (0.08f * dip);
            }

            float swayPitch = 0f;
            float swayRoll = 0f;
            if (body != null)
            {
                TickSway(held, body, Time.deltaTime);

                Vector3 sway = SoftLimit(held.SwayOffset);
                float speed = new Vector3(held.BodyVelocity.x, 0f, held.BodyVelocity.z).magnitude;
                sway.y += Mathf.Sin(Time.time * BobFrequency) * speed * BobPerSpeed * SwayStrength;

                position += body.transform.right * sway.x + body.transform.up * sway.y + body.transform.forward * sway.z;
                swayPitch = -sway.y * SwayPitchPerMetre;
                swayRoll = -sway.x * SwayRollPerMetre;
            }

            Quaternion rotation = Quaternion.LookRotation(aim, parent.up)
                                  * Quaternion.Euler(-held.Kick * 10f + ReloadPitch * dip + swayPitch, 0f,
                                      -ReloadRoll * dip + swayRoll);

            held.Root.transform.SetPositionAndRotation(position, rotation);
            PoseMagazine(held);
            return true;
        }

        /// <summary>
        /// The magazine through a reload: in place, then it falls out (a loose copy drops to
        /// the ice), the well stays empty a moment, and a fresh one slides up into it tilted
        /// slightly, seating as the mag-in sound plays.
        /// </summary>
        private void PoseMagazine(Held held)
        {
            var magazine = held.Magazine;
            if (magazine == null) return;

            bool reloading = held.ReloadEnd > Time.time && !held.ShellByShell;
            float progress = reloading ? Mathf.InverseLerp(held.ReloadStart, held.ReloadEnd, Time.time) : 1f;

            Vector3 offset = Vector3.zero;
            float tilt = 0f;
            bool visible = true;

            if (reloading && progress >= MagDropAt)
            {
                if (!held.MagazineDropped)
                {
                    held.MagazineDropped = true;
                    DropMagazine(held);
                }

                if (progress < MagInsertStart)
                {
                    visible = false;
                }
                else if (progress < MagInsertEnd)
                {
                    float t = (progress - MagInsertStart) / (MagInsertEnd - MagInsertStart);
                    float eased = 1f - (1f - t) * (1f - t);
                    offset = Vector3.down * (MagInsertDistance * held.MetresToModel * (1f - eased));
                    tilt = 18f * (1f - eased);
                }
            }

            if (magazine.gameObject.activeSelf != visible) magazine.gameObject.SetActive(visible);
            magazine.localPosition = held.MagazineRest + offset;
            magazine.localRotation = held.MagazineRestRotation * Quaternion.Euler(tilt, 0f, 0f);
        }

        private void DropMagazine(Held held)
        {
            var magazine = held.Magazine;
            if (magazine == null || !magazine.gameObject.activeInHierarchy) return;

            var copy = Instantiate(magazine.gameObject, magazine.position, magazine.rotation);
            copy.name = "DroppedMag";
            copy.transform.localScale = magazine.lossyScale;

            // Out of the bottom of the well with a little sideways scatter.
            Vector3 down = -held.Root.transform.up;
            Vector3 velocity = down * 1.4f + Random.insideUnitSphere * 0.4f;

            _droppedMags.Add(new DroppedMag
            {
                Object = copy,
                Velocity = velocity,
                Spin = Random.insideUnitSphere * 240f,
                Born = Time.time,
            });

            while (_droppedMags.Count > MaxDroppedMags)
            {
                if (_droppedMags[0].Object != null) Destroy(_droppedMags[0].Object);
                _droppedMags.RemoveAt(0);
            }
        }

        private int _floorMask;

        private int FloorMask
        {
            get
            {
                if (_floorMask != 0) return _floorMask;

                int mask = 1 << 0;
                foreach (var name in new[]
                         {
                             "Ice",
                             "Boards",
                             "Goal Post",
                             "Goal Net",
                         })
                {
                    int layer = LayerMask.NameToLayer(name);
                    if (layer >= 0) mask |= 1 << layer;
                }

                _floorMask = mask;
                return _floorMask;
            }
        }

        /// <summary>Gravity, a couple of dull bounces, then it lies on its side until it expires.</summary>
        private void TickDroppedMags(float dt)
        {
            float now = Time.time;

            for (int i = _droppedMags.Count - 1; i >= 0; i--)
            {
                var mag = _droppedMags[i];
                if (mag.Object == null || now - mag.Born > DroppedMagLife)
                {
                    if (mag.Object != null) Destroy(mag.Object);
                    _droppedMags.RemoveAt(i);
                    continue;
                }

                if (mag.Resting) continue;

                var t = mag.Object.transform;
                mag.Velocity += Physics.gravity * dt;
                Vector3 step = mag.Velocity * dt;

                if (Physics.Raycast(t.position, step.normalized, out RaycastHit hit, step.magnitude + 0.03f, FloorMask,
                        QueryTriggerInteraction.Ignore))
                {
                    if (mag.Bounces < 2 && mag.Velocity.magnitude > 1.5f)
                    {
                        mag.Bounces++;
                        mag.Velocity = Vector3.Reflect(mag.Velocity, hit.normal) * 0.3f;
                        mag.Spin *= 0.5f;
                        t.position = hit.point + hit.normal * 0.03f;
                        GunAudio.Play(GunAssets.Clip("impact_metal.wav"), hit.point, 1.6f, 0.25f, 18f);
                    }
                    else
                    {
                        // Lie on its side: turn its side axis to face up, keep its heading.
                        mag.Resting = true;
                        t.rotation = Quaternion.FromToRotation(t.right, hit.normal) * t.rotation;
                        t.position = hit.point + hit.normal * 0.015f;
                    }

                    continue;
                }

                t.position += step;
                t.rotation = Quaternion.Euler(mag.Spin * dt) * t.rotation;
            }
        }

        public void RenderShot(ShotPayload shot, GunPayload gun)
        {
            int pellets = shot.e.Length / 3;
            if (pellets == 0) return;

            var ends = new Vector3[pellets];
            for (int i = 0; i < pellets; i++) ends[i] = new Vector3(shot.e[i * 3], shot.e[i * 3 + 1], shot.e[i * 3 + 2]);

            _heldGuns.TryGetValue(shot.c, out var held);

            if (held?.Muzzle != null && held.Root != null && held.Root.activeSelf)
            {
                held.Kick = Mathf.Min(1.5f, held.Kick + 0.7f);
                _fx.Shot(held.Muzzle, held.Ejection, held.Muzzle.position, held.Muzzle.forward, gun, ends, shot.h, held.Local);
                return;
            }

            // Shooter not drawn here: start the tracer a little back from the first hit so
            // it still reads as a shot.
            Vector3 from = ends[0] + Vector3.up * 0.5f;
            _fx.Shot(null, null, from, (ends[0] - from).normalized, gun, ends, shot.h, shot.c == LocalClientId);
        }

        private void OnDestroy()
        {
            foreach (var kvp in _hiddenSticks)
            {
                if (kvp.Key == null) continue;

                var (renderers, wasEnabled) = kvp.Value;
                for (int i = 0; i < renderers.Length; i++)
                    if (renderers[i] != null && wasEnabled[i]) renderers[i].enabled = true;
            }

            _hiddenSticks.Clear();

            foreach (var kvp in _heldGuns)
                if (kvp.Value.Root != null) Destroy(kvp.Value.Root);

            _heldGuns.Clear();

            foreach (var mag in _droppedMags)
                if (mag.Object != null) Destroy(mag.Object);

            _droppedMags.Clear();

            _crosshair?.Destroy();
            _fx?.Destroy();
            GunHud.Hide();
            GunKillfeed.Hide();
        }
    }
}
