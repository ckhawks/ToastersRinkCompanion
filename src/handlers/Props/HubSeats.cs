using System;
using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Sitting on the hub's benches and chairs, client half (Suite's gamemodes/hub/HubSeating.cs holds the
/// sitter in place).
///
/// Every seat HubSeatLayout finds gets a box collider on the game's Interactable layer with the game's
/// own Interactable on it, so the native use prompt works: hold free look, aim at a seat, press use.
/// Using a seat sends hub_sit with the seat's id and the point aimed at; using the seat you are on, or
/// use or jump without aiming at a seat, sends hub_stand. The server also stands you up for forward or
/// back input.
///
/// hub_seats lists who sits where. Each sitter's groin (Player Mesh's Player Groin, the pants) is
/// swung forward about the hip so it reads as thighs on the seat; the torso and head are left to the
/// game, so sitters still look around.
/// </summary>
public static class HubSeats
{
    public const string SitMessage = "hub_sit";
    public const string StandMessage = "hub_stand";
    public const string StateMessage = "hub_seats";

    private const string SitLabel = "SIT";
    private const string StandLabel = "STAND";

    /// <summary>Padding around each seat's mesh bounds, so the prompt's ray meets it before the seat's solid collider.</summary>
    private const float Padding = 0.05f;

    /// <summary>The interaction box round a Seat_&lt;n&gt; marker place, in metres: width, height, depth.</summary>
    private static readonly Vector3 MarkerBoxSize = new(0.6f, 0.5f, 0.6f);

    /// <summary>How far the marker box reaches above the seat surface.</summary>
    private const float MarkerBoxTop = 0.1f;

    [Serializable]
    public class SeatsPayload
    {
        public SeatEntry[] sitters;
    }

    [Serializable]
    public class SeatEntry
    {
        public ulong clientId;
        public string seat;
        public int slot;
    }

    private static Dictionary<string, HubSeatLayout.Seat> _seats = new();
    private static readonly Dictionary<string, Interactable> _interactables = new();
    private static readonly Dictionary<string, string> _labels = new();
    private static readonly Dictionary<ulong, string> _sitting = new();
    private static string _localSeat;
    private static SeatPoser _poser;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<SeatsPayload>(StateMessage, (_, payload) => Apply(payload));
    }

    /// <summary>Gives the hall's seats their interaction colliders. Call after the hall's own colliders are on their layers.</summary>
    public static void Attach(GameObject hall)
    {
        Detach();
        _seats = HubSeatLayout.Find(hall);
        int layer = LayerMask.NameToLayer("Interactable");
        if (layer < 0)
        {
            Plugin.LogError("Hub seats: the game has no Interactable layer; seats are off.");
            return;
        }

        foreach (var seat in _seats.Values)
        {
            var go = new GameObject("SeatInteract");
            go.layer = layer;
            var box = go.AddComponent<BoxCollider>();
            if (seat.IsMarker)
            {
                // A marker is a point on the seat surface: a box round the sitter's place, from just
                // above the seat down toward the floor, built in world space and then parented.
                Vector3 front = HubSeatLayout.Front(seat);
                go.transform.SetPositionAndRotation(
                    seat.Root.position + Vector3.up * (MarkerBoxTop - MarkerBoxSize.y / 2f),
                    Quaternion.LookRotation(front, Vector3.up));
                go.transform.SetParent(seat.Root, true);
                Vector3 s = go.transform.lossyScale;
                box.size = new Vector3(
                    MarkerBoxSize.x / Mathf.Max(Mathf.Abs(s.x), 1e-3f),
                    MarkerBoxSize.y / Mathf.Max(Mathf.Abs(s.y), 1e-3f),
                    MarkerBoxSize.z / Mathf.Max(Mathf.Abs(s.z), 1e-3f));
            }
            else
            {
                var mesh = seat.Root.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null)
                {
                    UnityEngine.Object.Destroy(go);
                    continue;
                }
                go.transform.SetParent(seat.Root, false);
                Vector3 scale = seat.Root.lossyScale;
                box.center = mesh.bounds.center;
                box.size = mesh.bounds.size + new Vector3(
                    2f * Padding / Mathf.Max(Mathf.Abs(scale.x), 1e-3f),
                    2f * Padding / Mathf.Max(Mathf.Abs(scale.y), 1e-3f),
                    2f * Padding / Mathf.Max(Mathf.Abs(scale.z), 1e-3f));
            }
            // Added after the box is sized: Interactable works out its centre in Awake.
            var interactable = go.AddComponent<Interactable>();
            // The game's prompt says the same as the floating hint: "PLAY BLACKJACK" on a casino stool, "SIT" elsewhere.
            _labels[seat.Id] = PromptVerb(seat.Root.name).ToUpperInvariant();
            interactable.SetLabel(_labels[seat.Id]);
            string id = seat.Id;
            interactable.UseRequested += _ => OnUse(id);
            _interactables[id] = interactable;
            HubPrompts.Add(seat.Root, Vector3.up * (seat.Root.name.StartsWith("Cas_Stool", StringComparison.Ordinal) ? 1.15f : 0.7f),
                PromptVerb(seat.Root.name), marker: seat.Root.name.StartsWith("Cas_Stool", StringComparison.Ordinal));
        }

        if (_poser == null)
        {
            _poser = new GameObject("HubSeatPoser").AddComponent<SeatPoser>();
            UnityEngine.Object.DontDestroyOnLoad(_poser.gameObject);
        }
        Plugin.Log($"Hub seats: {_interactables.Count} seats.");
    }

    private static string PromptVerb(string name)
    {
        if (name.StartsWith("Cas_Stool_BJ", StringComparison.Ordinal)) return "play blackjack";
        if (name.StartsWith("Cas_Stool_P", StringComparison.Ordinal)) return "play poker";
        return "sit";
    }

    /// <summary>The hall went: no seats, nobody sitting, poses put back.</summary>
    public static void Detach()
    {
        foreach (var interactable in _interactables.Values)
            if (interactable != null) UnityEngine.Object.Destroy(interactable.gameObject);
        _interactables.Clear();
        _seats = new Dictionary<string, HubSeatLayout.Seat>();
        _sitting.Clear();
        _localSeat = null;
        if (_poser != null)
        {
            _poser.RestoreAll();
            UnityEngine.Object.Destroy(_poser.gameObject);
            _poser = null;
        }
    }

    private static void Apply(SeatsPayload payload)
    {
        _sitting.Clear();
        if (payload?.sitters != null)
            foreach (var s in payload.sitters)
                if (s != null) _sitting[s.clientId] = s.seat;

        ulong local = PlayerRegistry.LocalPlayer != null ? PlayerRegistry.LocalPlayer.OwnerClientId : ulong.MaxValue;
        string was = _localSeat;
        _localSeat = _sitting.TryGetValue(local, out var seat) ? seat : null;
        if (was != _localSeat)
        {
            var body = PlayerRegistry.LocalPlayer != null ? PlayerRegistry.LocalPlayer.PlayerBody : null;
            Plugin.Log($"Hub seats: local now {(_localSeat ?? "standing")}, body at {(body != null ? body.transform.position.ToString() : "none")}.");
        }
        foreach (var kv in _interactables)
            if (kv.Value != null) kv.Value.SetLabel(kv.Key == _localSeat ? StandLabel : _labels.TryGetValue(kv.Key, out var l) ? l : SitLabel);
    }

    /// <summary>Whether this client id is sitting, for the poser.</summary>
    internal static bool IsSitting(ulong clientId) => _sitting.ContainsKey(clientId);

    internal static IEnumerable<ulong> Sitters => _sitting.Keys;

    internal static bool LocalIsSitting => _localSeat != null;

    private static void OnUse(string seatId)
    {
        if (seatId == _localSeat)
        {
            SendStand();
            return;
        }

        Vector3 aim = Vector3.zero;
        var player = PlayerRegistry.LocalPlayer;
        var cam = player != null && player.PlayerCamera != null ? player.PlayerCamera.transform : null;
        if (_interactables.TryGetValue(seatId, out var interactable) && interactable != null)
        {
            aim = interactable.Center;
            if (cam != null && interactable.Collider.Raycast(new Ray(cam.position, cam.forward), out var hit, 6f))
                aim = hit.point;
        }
        JsonMessageRouter.SendMessage(SitMessage, 0, new { seat = seatId, x = aim.x, y = aim.y, z = aim.z });
    }

    internal static void SendStand()
    {
        JsonMessageRouter.SendMessage(StandMessage, 0, new { });
    }
}

/// <summary>Folds sitters' groins forward, eases them back when they stand, and watches the local sitter's stand-up keys.</summary>
public class SeatPoser : MonoBehaviour
{
    /// <summary>
    /// How far the groin swings forward about the hip, in degrees. The pants' pivot is at their bottom
    /// (they rise from the groin bone to the torso), so they turn about their top instead: the hip.
    /// </summary>
    private const float Tilt = 85f;

    /// <summary>Seconds to sit down or stand up.</summary>
    private const float Ease = 0.25f;

    private class Pose
    {
        public Transform Groin;
        public Transform Body;
        public Quaternion Rest;
        public Vector3 RestPosition;
        /// <summary>The hip (the pants' top) in the groin's own space and in its parent's.</summary>
        public Vector3 PivotOwn;
        public Vector3 PivotParent;
        public float Amount;
        /// <summary>When to log where the folded pants ended up, once (0 once done).</summary>
        public float CheckAt;
    }

    private readonly Dictionary<ulong, Pose> _poses = new();
    private readonly List<ulong> _done = new();

    private void Update()
    {
        if (!HubSeats.LocalIsSitting) return;
        if (!InputUtils.IsGameplayInputAllowed()) return;
        bool jump = InputManager.JumpAction != null && InputManager.JumpAction.WasPressedThisFrame();
        // Use while aiming at a seat goes through that seat's Interactable instead.
        bool use = InputManager.UseAction != null && InputManager.UseAction.WasPressedThisFrame()
            && !GlobalStateManager.InteractionTarget.HasInteractable;
        if (jump || use) HubSeats.SendStand();
    }

    /// <summary>Sitters' sticks, hidden while they sit (a stick lying across the table got in the way), with what each renderer was.</summary>
    private readonly Dictionary<ulong, (Stick Stick, Renderer[] Renderers, bool[] WasEnabled)> _hiddenSticks = new();
    private readonly List<ulong> _shown = new();

    private void HideSticks()
    {
        foreach (var clientId in HubSeats.Sitters)
        {
            var player = PlayerRegistry.GetPlayerByClientId(clientId);
            var stick = player != null ? player.Stick : null;
            if (stick == null) continue;
            if (_hiddenSticks.TryGetValue(clientId, out var had) && had.Stick == stick) continue;
            var renderers = stick.GetComponentsInChildren<Renderer>(true);
            var was = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
            {
                was[i] = renderers[i].enabled;
                renderers[i].enabled = false;
            }
            _hiddenSticks[clientId] = (stick, renderers, was);
        }
        _shown.Clear();
        foreach (var kv in _hiddenSticks)
            if (!HubSeats.IsSitting(kv.Key)) _shown.Add(kv.Key);
        foreach (var clientId in _shown) ShowStick(clientId);
    }

    private void ShowStick(ulong clientId)
    {
        if (!_hiddenSticks.TryGetValue(clientId, out var entry)) return;
        for (int i = 0; i < entry.Renderers.Length; i++)
            if (entry.Renderers[i] != null) entry.Renderers[i].enabled = entry.WasEnabled[i];
        _hiddenSticks.Remove(clientId);
    }

    private void LateUpdate()
    {
        HideSticks();
        foreach (var clientId in HubSeats.Sitters)
        {
            if (_poses.ContainsKey(clientId)) continue;
            var groin = GroinOf(clientId);
            if (groin == null) continue;
            var r = groin.GetComponentInChildren<Renderer>();
            // Taken while the body is still upright: the top centre of the pants.
            Vector3 hip = r != null
                ? new Vector3(r.bounds.center.x, r.bounds.max.y, r.bounds.center.z)
                : groin.position;
            _poses[clientId] = new Pose
            {
                Groin = groin,
                Body = BodyOf(clientId),
                Rest = groin.localRotation,
                RestPosition = groin.localPosition,
                PivotOwn = groin.InverseTransformPoint(hip),
                PivotParent = groin.parent != null ? groin.parent.InverseTransformPoint(hip) : hip,
                CheckAt = Time.time + 1f,
            };
            Plugin.Log($"Hub seats: posing {clientId}: groin at {groin.position}, hip {hip}, pants bounds {(r != null ? r.bounds.ToString() : "none")}.");
        }

        float step = Time.deltaTime / Ease;
        _done.Clear();
        foreach (var kv in _poses)
        {
            var pose = kv.Value;
            // The body was replaced (respawn): the old groin is gone, start over with the new one.
            if (pose.Groin == null || pose.Groin != GroinOf(kv.Key))
            {
                _done.Add(kv.Key);
                continue;
            }
            float target = HubSeats.IsSitting(kv.Key) ? 1f : 0f;
            pose.Amount = Mathf.MoveTowards(pose.Amount, target, step);
            float t = Mathf.SmoothStep(0f, 1f, pose.Amount);
            // Turned in world space about the body's own right, so the bones' axes do not matter:
            // the pants' bottom swings toward where the body faces, about the hip.
            var parent = pose.Groin.parent;
            Quaternion restWorld = parent != null ? parent.rotation * pose.Rest : pose.Rest;
            Vector3 hipWorld = parent != null ? parent.TransformPoint(pose.PivotParent) : pose.PivotParent;
            Vector3 right = pose.Body != null ? pose.Body.right : Vector3.right;
            pose.Groin.rotation = Quaternion.AngleAxis(-Tilt * t, right) * restWorld;
            pose.Groin.position += hipWorld - pose.Groin.TransformPoint(pose.PivotOwn);
            if (pose.CheckAt > 0f && Time.time >= pose.CheckAt)
            {
                pose.CheckAt = 0f;
                var r = pose.Groin.GetComponentInChildren<Renderer>();
                Plugin.Log($"Hub seats: {kv.Key} posed: body {(pose.Body != null ? pose.Body.position.ToString() : "none")}, hip {hipWorld}, pants bounds {(r != null ? r.bounds.ToString() : "none")}.");
            }
            if (pose.Amount <= 0f && target <= 0f)
            {
                pose.Groin.localRotation = pose.Rest;
                pose.Groin.localPosition = pose.RestPosition;
                _done.Add(kv.Key);
            }
        }
        foreach (var clientId in _done) _poses.Remove(clientId);
    }

    private static Transform BodyOf(ulong clientId)
    {
        var player = PlayerRegistry.GetPlayerByClientId(clientId);
        return player != null && player.IsCharacterSpawned && player.PlayerBody != null ? player.PlayerBody.transform : null;
    }

    private static Transform GroinOf(ulong clientId)
    {
        var player = PlayerRegistry.GetPlayerByClientId(clientId);
        if (player == null || !player.IsCharacterSpawned || player.PlayerBody == null) return null;
        var mesh = player.PlayerBody.PlayerMesh;
        return mesh != null && mesh.PlayerGroin != null ? mesh.PlayerGroin.transform : null;
    }

    /// <summary>Puts every groin back as it was.</summary>
    public void RestoreAll()
    {
        foreach (var clientId in new List<ulong>(_hiddenSticks.Keys)) ShowStick(clientId);
        foreach (var pose in _poses.Values)
        {
            if (pose.Groin == null) continue;
            pose.Groin.localRotation = pose.Rest;
            pose.Groin.localPosition = pose.RestPosition;
        }
        _poses.Clear();
    }
}
