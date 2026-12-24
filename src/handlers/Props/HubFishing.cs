using System;
using System.Collections.Generic;
using System.Linq;
using ToastersRinkCompanion.compat;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Fishing in the hub's pond, client half (Suite's gamemodes/hub/HubFishing.cs picks the fish and
/// keeps time).
///
/// The water gets an interaction box, so the game's own use prompt works on it: hold free look, aim
/// at the water, press use to cast where you are looking (fish_cast). When the bobber goes under, use
/// (aimed anywhere) hooks it (fish_hook); pressing it before then reels in empty. A hooked fish opens
/// the reel bar, which takes the mouse: hold the left button (or space) to lift the green zone and keep
/// the fish inside it until the catch meter fills (fish_land); let it drain and the fish is gone
/// (fish_lost). Escape lets go of the line.
///
/// Every angler's bobber and line are drawn from fish_state, so others can watch. A caught fish jumps
/// out of the water to its angler, tinted to its species (the hall's koi mesh).
/// </summary>
public static class HubFishing
{
    public const string CastMessage = "fish_cast";
    public const string HookMessage = "fish_hook";
    public const string LandMessage = "fish_land";
    public const string LostMessage = "fish_lost";
    public const string StopMessage = "fish_stop";
    public const string StateMessage = "fish_state";
    public const string HookedMessage = "fish_hooked";
    public const string ResultMessage = "fish_result";

    private const string CastLabel = "CAST";
    private const string WaitLabel = "REEL IN";
    private const string BiteLabel = "HOOK IT";
    private const float MaxCast = 9f;

    [Serializable]
    public class StatePayload
    {
        public AnglerEntry[] anglers;
    }

    [Serializable]
    public class AnglerEntry
    {
        public ulong clientId;
        public string phase;
        public float x;
        public float y;
        public float z;
    }

    [Serializable]
    public class HookedPayload
    {
        public float difficulty;
        public float minSeconds;
        public bool heavy;
    }

    [Serializable]
    public class ResultPayload
    {
        public string outcome;
        public string text;
        public string id;
        public string name;
        public string rarity;
        public string color;
        public float kg;
        public bool personalBest;
        public bool roomBest;
    }

    private static FishPond _pond;
    private static readonly List<Interactable> _waters = new();
    private static FishingRunner _runner;
    private static Mesh _koiMesh;
    private static Material[] _koiMaterials;
    private static Vector3 _koiScale = Vector3.one;

    /// <summary>Everyone with a line out, by client id.</summary>
    private static readonly Dictionary<ulong, AnglerEntry> _anglers = new();

    private static string LocalPhase
    {
        get
        {
            var local = PlayerRegistry.LocalPlayer;
            return local != null && _anglers.TryGetValue(local.OwnerClientId, out var a) ? a.phase : null;
        }
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<StatePayload>(StateMessage, (_, p) => OnState(p));
        JsonMessageRouter.RegisterTypedHandler<HookedPayload>(HookedMessage, (_, p) => ReelBar.Open(p));
        JsonMessageRouter.RegisterTypedHandler<ResultPayload>(ResultMessage, (_, p) => OnResult(p));
    }

    public static void Attach(GameObject hall)
    {
        Detach();
        _pond = FishPond.Find(hall);
        if (_pond == null) return;

        int layer = LayerMask.NameToLayer("Interactable");
        if (layer >= 0)
        {
            // A thin box on the water's surface for each area: under a dock or bridge the deck blocks it, as it should.
            foreach (var area in _pond.Areas)
            {
                var go = new GameObject("FishWaterInteract") { layer = layer };
                go.transform.SetPositionAndRotation(area.Centre, Quaternion.LookRotation(area.Y, Vector3.up));
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(area.Width, 0.1f, area.Depth);
                var water = go.AddComponent<Interactable>();
                water.SetLabel(CastLabel);
                water.UseRequested += w => OnUseWater(w);
                _waters.Add(water);
            }
        }

        foreach (var t in hall.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("Toy_Fish_Spot_", StringComparison.Ordinal))
                HubPrompts.Add(t, Vector3.up * 1.6f, "fish");

        // The hall's koi: the mesh a caught fish is drawn with.
        var koi = hall.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(f => f.name.StartsWith("Sway_Koi", StringComparison.Ordinal));
        if (koi != null)
        {
            _koiMesh = koi.sharedMesh;
            _koiMaterials = koi.GetComponent<MeshRenderer>()?.sharedMaterials;
            _koiScale = koi.transform.lossyScale;
        }

        if (_runner == null)
        {
            _runner = new GameObject("HubFishingRunner").AddComponent<FishingRunner>();
            UnityEngine.Object.DontDestroyOnLoad(_runner.gameObject);
        }
        Plugin.Log($"Hub fishing: pond found, koi mesh {(_koiMesh != null)}.");
    }

    public static void Detach()
    {
        foreach (var w in _waters)
            if (w != null) UnityEngine.Object.Destroy(w.gameObject);
        _waters.Clear();
        _pond = null;
        _anglers.Clear();
        ReelBar.Close();
        if (_runner != null) _runner.Clear();
        _koiMesh = null;
        _koiMaterials = null;
    }

    private static void OnState(StatePayload p)
    {
        string was = LocalPhase;
        _anglers.Clear();
        if (p?.anglers != null)
            foreach (var a in p.anglers)
                if (a != null) _anglers[a.clientId] = a;
        if (_waters.Count > 0)
        {
            string phase = LocalPhase;
            foreach (var w in _waters)
                if (w != null) w.SetLabel(phase == null ? CastLabel : phase == "bite" ? BiteLabel : WaitLabel);
            if (phase == "bite" && was != "bite") Toast.Show("<b>Something's biting!</b> Press use to hook it.", 1.3f);
        }
        if (_runner != null) _runner.Sync(_anglers.Values);
    }

    private static void OnUseWater(Interactable used)
    {
        if (_pond == null) return;
        string phase = LocalPhase;
        if (phase != null)
        {
            JsonMessageRouter.SendMessage(HookMessage, 0, new { });
            return;
        }
        var player = PlayerRegistry.LocalPlayer;
        var cam = player != null && player.PlayerCamera != null ? player.PlayerCamera.transform : null;
        if (player == null || cam == null || player.PlayerBody == null) return;

        // Where the look ray meets the water's plane, at most MaxCast out; the server clamps it to open water.
        Vector3 at = used != null ? used.Center : _pond.Areas[0].Centre;
        float waterY = _pond.WaterYNear(at);
        var ray = new Ray(cam.position, cam.forward);
        if (Mathf.Abs(ray.direction.y) > 1e-3f)
        {
            float t = (waterY - ray.origin.y) / ray.direction.y;
            if (t > 0f) at = ray.GetPoint(t);
        }
        Vector3 body = player.PlayerBody.transform.position;
        Vector3 flat = at - body;
        flat.y = 0f;
        if (flat.magnitude > MaxCast) at = body + flat.normalized * MaxCast;
        at = _pond.ClampToWater(at, 0.3f);
        JsonMessageRouter.SendMessage(CastMessage, 0, new { x = at.x, y = at.y, z = at.z });
    }

    /// <summary>Use pressed while not aiming at anything: hooks (or reels in) while your line is out.</summary>
    internal static void CheckHookKey()
    {
        if (LocalPhase == null || ReelBar.IsOpen) return;
        if (ChatCompat.IsChatFocused || ModInputCapture.IsHeld) return;
        bool use = InputManager.UseAction != null && InputManager.UseAction.WasPressedThisFrame()
            && !GlobalStateManager.InteractionTarget.HasInteractable;
        if (use) JsonMessageRouter.SendMessage(HookMessage, 0, new { });
    }

    private static void OnResult(ResultPayload r)
    {
        if (r?.outcome == null) return;
        switch (r.outcome)
        {
            case "caught":
                ReelBar.Close();
                string best = r.roomBest ? " <color=#ffd34a>Biggest in the hub!</color>" : r.personalBest ? " <color=#9fe39f>Your best!</color>" : "";
                string what = r.rarity == "junk" ? $"You fished up <b>{r.name}</b>." : $"You caught a <b><color={r.color}>{r.name}</color></b>, {r.kg:0.##} kg.";
                Toast.Show(what + best, 4.5f);
                var local = PlayerRegistry.LocalPlayer;
                if (local != null && _runner != null) _runner.Jump(local.OwnerClientId, r);
                break;
            case "lost":
                ReelBar.Close();
                Toast.Show("It got away.", 2.5f);
                break;
            case "missed":
                Toast.Show("Too slow, it let go. Wait for the next bite.", 2.5f);
                break;
            case "early":
                Toast.Show("Too early: nothing was biting yet.", 2.5f);
                break;
            case "snapped":
                ReelBar.Close();
                Toast.Show("You walked off and the line snapped.", 2.5f);
                break;
            case "notice":
                Toast.Show(r.text, 2.5f);
                break;
        }
    }

    internal static Player PlayerById(ulong clientId) =>
        PlayerRegistry.GetPlayers().FirstOrDefault(p => p != null && p.OwnerClientId == clientId);

    internal static bool TryKoi(out Mesh mesh, out Material[] materials, out Vector3 scale)
    {
        mesh = _koiMesh;
        materials = _koiMaterials;
        scale = _koiScale;
        return mesh != null;
    }

    // ------------------------------------------------------------------ the reel bar

    /// <summary>
    /// The fight: a tall bar, a fish that darts about inside it, and a green zone the player lifts by
    /// holding the left mouse button or space (it sinks otherwise). The catch meter fills while the fish
    /// is in the zone and drains while it isn't; full lands it, empty loses it. Harder fish dart more and
    /// get a smaller zone. The meter can fill no faster than the server's minimum time for that fish.
    /// </summary>
    internal static class ReelBar
    {
        private const float BarHeight = 320f;
        private const float BarWidth = 46f;

        private static VisualElement _root;
        private static VisualElement _zone;
        private static VisualElement _fish;
        private static VisualElement _meter;
        private static HookedPayload _hooked;
        private static float _zonePos;
        private static float _zoneVel;
        private static float _fishPos;
        private static float _fishTarget;
        private static float _fishTimer;
        private static float _progress;
        private static float _zoneSize;
        private static bool _sent;

        public static bool IsOpen => _root != null;

        public static void Open(HookedPayload p)
        {
            Close();
            var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
            if (ui == null || p == null) return;
            _hooked = p;
            _zoneSize = Mathf.Lerp(0.34f, 0.17f, p.difficulty);
            _zonePos = 0.1f;
            _zoneVel = 0f;
            _fishPos = 0.3f;
            _fishTarget = 0.5f;
            _fishTimer = 0f;
            _progress = 0.3f;
            _sent = false;

            _root = new VisualElement { name = "TRC_FishReel" };
            _root.style.position = Position.Absolute;
            _root.style.right = 260;
            _root.style.top = 0;
            _root.style.bottom = 0;
            _root.style.justifyContent = Justify.Center;
            _root.pickingMode = PickingMode.Ignore;

            var frame = new VisualElement();
            frame.style.flexDirection = FlexDirection.Row;
            frame.style.paddingLeft = 10;
            frame.style.paddingRight = 10;
            frame.style.paddingTop = 10;
            frame.style.paddingBottom = 10;
            frame.style.backgroundColor = new Color(0.05f, 0.09f, 0.1f, 0.9f);
            Round(frame, 10);
            _root.Add(frame);

            var bar = new VisualElement();
            bar.style.width = BarWidth;
            bar.style.height = BarHeight;
            bar.style.backgroundColor = new Color(0.1f, 0.25f, 0.3f);
            Round(bar, 6);
            bar.style.overflow = Overflow.Hidden;
            frame.Add(bar);

            _zone = new VisualElement();
            _zone.style.position = Position.Absolute;
            _zone.style.left = 0;
            _zone.style.right = 0;
            _zone.style.height = BarHeight * _zoneSize;
            _zone.style.backgroundColor = new Color(0.35f, 0.85f, 0.4f, 0.65f);
            Round(_zone, 4);
            bar.Add(_zone);

            _fish = new VisualElement();
            _fish.style.position = Position.Absolute;
            _fish.style.left = 9;
            _fish.style.width = BarWidth - 18;
            _fish.style.height = 16;
            _fish.style.backgroundColor = new Color(1f, 0.55f, 0.15f);
            Round(_fish, 8);
            bar.Add(_fish);

            var meterTrack = new VisualElement();
            meterTrack.style.width = 12;
            meterTrack.style.height = BarHeight;
            meterTrack.style.marginLeft = 8;
            meterTrack.style.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            meterTrack.style.justifyContent = Justify.FlexEnd;
            Round(meterTrack, 4);
            _meter = new VisualElement();
            _meter.style.backgroundColor = new Color(1f, 0.85f, 0.3f);
            Round(_meter, 4);
            meterTrack.Add(_meter);
            frame.Add(meterTrack);

            var hint = new Label(p.heavy ? "Heavy one! Hold left mouse or space to reel." : "Hold left mouse or space to reel.");
            hint.style.color = Color.white;
            hint.style.fontSize = 14;
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.width = 120;
            hint.style.marginLeft = 10;
            hint.style.alignSelf = Align.Center;
            frame.Add(hint);

            ui.Add(_root);
            ModInputCapture.Acquire(typeof(ReelBar));
            Layout();
        }

        public static void Close()
        {
            if (_root == null) return;
            _root.RemoveFromHierarchy();
            _root = null;
            ModInputCapture.Release(typeof(ReelBar));
        }

        public static void Tick(float dt)
        {
            if (_root == null || _hooked == null) return;
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                JsonMessageRouter.SendMessage(LostMessage, 0, new { });
                Close();
                return;
            }
            bool hold = (mouse != null && mouse.leftButton.isPressed) || (keyboard != null && keyboard.spaceKey.isPressed);

            // The zone: lifted while held, falling otherwise, bouncing a little off the ends.
            _zoneVel += (hold ? 2.6f : -2.2f) * dt;
            _zoneVel = Mathf.Clamp(_zoneVel, -1.6f, 1.6f);
            _zonePos += _zoneVel * dt;
            if (_zonePos < 0f)
            {
                _zonePos = 0f;
                _zoneVel = -_zoneVel * 0.3f;
            }
            if (_zonePos > 1f - _zoneSize)
            {
                _zonePos = 1f - _zoneSize;
                _zoneVel = -_zoneVel * 0.3f;
            }

            // The fish: picks a new spot every so often, harder fish more often and further.
            float d = _hooked.difficulty;
            _fishTimer -= dt;
            if (_fishTimer <= 0f)
            {
                _fishTimer = UnityEngine.Random.Range(0.35f, 1.4f) * Mathf.Lerp(1.3f, 0.45f, d);
                float reach = Mathf.Lerp(0.25f, 0.9f, d);
                _fishTarget = Mathf.Clamp(_fishPos + UnityEngine.Random.Range(-reach, reach), 0.03f, 0.97f);
            }
            _fishPos = Mathf.MoveTowards(_fishPos, _fishTarget, Mathf.Lerp(0.35f, 1.4f, d) * dt);

            bool inside = _fishPos >= _zonePos && _fishPos <= _zonePos + _zoneSize;
            float fill = 1f / Mathf.Max(0.5f, _hooked.minSeconds);
            _progress += (inside ? fill : -fill * 0.55f) * dt;
            if (!_sent && _progress >= 1f)
            {
                _sent = true;
                JsonMessageRouter.SendMessage(LandMessage, 0, new { });
            }
            else if (!_sent && _progress <= 0f)
            {
                _sent = true;
                JsonMessageRouter.SendMessage(LostMessage, 0, new { });
                Close();
                return;
            }
            _progress = Mathf.Clamp01(_progress);
            Layout();
        }

        private static void Layout()
        {
            if (_root == null) return;
            _zone.style.bottom = BarHeight * _zonePos;
            _fish.style.bottom = BarHeight * _fishPos - 8f;
            _meter.style.height = BarHeight * _progress;
        }
    }

    // ------------------------------------------------------------------ toast

    internal static class Toast
    {
        private static Label _label;
        private static float _until;

        public static void Show(string text, float seconds)
        {
            var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
            if (ui == null || string.IsNullOrEmpty(text)) return;
            if (_label == null)
            {
                _label = new Label { name = "TRC_FishToast", pickingMode = PickingMode.Ignore };
                _label.style.position = Position.Absolute;
                _label.style.top = 140;
                _label.style.left = 0;
                _label.style.right = 0;
                _label.style.unityTextAlign = TextAnchor.MiddleCenter;
                _label.style.fontSize = 20;
                _label.style.color = Color.white;
                _label.enableRichText = true;
            }
            if (_label.parent == null) ui.Add(_label);
            _label.text = text;
            _label.style.display = DisplayStyle.Flex;
            _until = Time.unscaledTime + seconds;
        }

        public static void Tick()
        {
            if (_label != null && _label.style.display == DisplayStyle.Flex && Time.unscaledTime > _until)
                _label.style.display = DisplayStyle.None;
        }
    }

    private static void Round(VisualElement e, float r)
    {
        e.style.borderTopLeftRadius = r;
        e.style.borderTopRightRadius = r;
        e.style.borderBottomLeftRadius = r;
        e.style.borderBottomRightRadius = r;
    }
}

/// <summary>Draws every bobber and line, dips them on a bite, and throws caught fish to their anglers.</summary>
public class FishingRunner : MonoBehaviour
{
    private class Line
    {
        public GameObject Bobber;
        public LineRenderer Renderer;
        public Vector3 Rest;
        public string Phase;
        public float Seed;
    }

    private class Jumper
    {
        public GameObject Go;
        public Vector3 From;
        public ulong Angler;
        public float Start;
    }

    private const int LinePoints = 10;
    private readonly Dictionary<ulong, Line> _lines = new();
    private readonly List<Jumper> _jumpers = new();
    private Material _lineMat;
    private Material _red;
    private Material _white;

    public void Sync(IEnumerable<HubFishing.AnglerEntry> anglers)
    {
        var keep = new HashSet<ulong>();
        foreach (var a in anglers)
        {
            keep.Add(a.clientId);
            if (!_lines.TryGetValue(a.clientId, out var line))
            {
                line = Make();
                _lines[a.clientId] = line;
            }
            line.Rest = new Vector3(a.x, a.y, a.z);
            line.Phase = a.phase;
        }
        foreach (var id in _lines.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            Destroy(_lines[id].Bobber);
            _lines.Remove(id);
        }
    }

    public void Clear()
    {
        foreach (var l in _lines.Values)
            if (l.Bobber != null) Destroy(l.Bobber);
        _lines.Clear();
        foreach (var j in _jumpers)
            if (j.Go != null) Destroy(j.Go);
        _jumpers.Clear();
    }

    private Line Make()
    {
        EnsureMaterials();
        var bobber = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bobber.name = "FishBobber";
        Destroy(bobber.GetComponent<Collider>());
        bobber.transform.localScale = Vector3.one * 0.09f;
        bobber.GetComponent<MeshRenderer>().sharedMaterial = _red;
        var band = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(band.GetComponent<Collider>());
        band.transform.SetParent(bobber.transform, false);
        band.transform.localPosition = new Vector3(0f, -0.25f, 0f);
        band.transform.localScale = new Vector3(0.9f, 0.6f, 0.9f);
        band.GetComponent<MeshRenderer>().sharedMaterial = _white;

        var lr = bobber.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = LinePoints;
        lr.widthMultiplier = 0.008f;
        lr.sharedMaterial = _lineMat;
        lr.startColor = lr.endColor = new Color(0.9f, 0.9f, 0.85f, 0.9f);
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return new Line { Bobber = bobber, Renderer = lr, Seed = UnityEngine.Random.value * 10f };
    }

    private void EnsureMaterials()
    {
        if (_red != null) return;
        var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        _red = new Material(lit) { name = "FishBobberRed", color = new Color(0.85f, 0.08f, 0.06f) };
        _white = new Material(lit) { name = "FishBobberWhite", color = new Color(0.95f, 0.95f, 0.92f) };
        var unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
        _lineMat = new Material(unlit) { name = "FishLine", color = new Color(0.9f, 0.9f, 0.85f) };
    }

    /// <summary>Where the line leaves the angler: the stick's blade, or their chest without one.</summary>
    private static Vector3? RodTip(ulong clientId)
    {
        var p = HubFishing.PlayerById(clientId);
        if (p == null || p.PlayerBody == null) return null;
        if (p.Stick != null && p.Stick.gameObject.activeInHierarchy) return p.Stick.BladeHandlePosition + Vector3.up * 0.1f;
        return p.PlayerBody.transform.position + Vector3.up * 1.4f;
    }

    public void Jump(ulong angler, HubFishing.ResultPayload r)
    {
        if (!_lines.TryGetValue(angler, out var line) && RodTip(angler) == null) return;
        Vector3 from = line != null ? line.Bobber.transform.position : RodTip(angler).Value;
        GameObject go;
        if (r.id == "puck")
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.transform.localScale = new Vector3(0.3f, 0.05f, 0.3f);
        }
        else if (r.id == "toast" || r.id == "boot")
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.localScale = r.id == "toast" ? new Vector3(0.12f, 0.12f, 0.02f) : new Vector3(0.12f, 0.15f, 0.3f);
        }
        else if (HubFishing.TryKoi(out var mesh, out var mats, out var scale))
        {
            go = new GameObject("CaughtFish");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            // Bigger fish, bigger model: about a koi at 2 kg, growing with the cube root of the weight.
            go.transform.localScale = scale * Mathf.Clamp(Mathf.Pow(Mathf.Max(r.kg, 0.1f) / 2f, 1f / 3f), 0.6f, 2.6f);
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.transform.localScale = new Vector3(0.12f, 0.2f, 0.12f);
        }
        go.name = "CaughtFish";
        var col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        if (!string.IsNullOrEmpty(r.color) && ColorUtility.TryParseHtmlString(r.color, out var tint))
        {
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", tint);
            block.SetColor("_Color", tint);
            go.GetComponent<MeshRenderer>().SetPropertyBlock(block);
        }
        go.transform.position = from;
        _jumpers.Add(new Jumper { Go = go, From = from, Angler = angler, Start = Time.time });
    }

    private void Update()
    {
        try
        {
            HubFishing.CheckHookKey();
            HubFishing.ReelBar.Tick(Time.deltaTime);
            HubFishing.Toast.Tick();
            DrawLines();
            MoveJumpers();
        }
        catch (Exception e)
        {
            Plugin.LogError($"Hub fishing tick threw: {e}");
        }
    }

    private void DrawLines()
    {
        float t = Time.time;
        foreach (var kv in _lines)
        {
            var line = kv.Value;
            Vector3 pos = line.Rest;
            switch (line.Phase)
            {
                case "bite":
                    // Pulled under in jerks.
                    pos += Vector3.down * (0.06f + 0.04f * Mathf.Abs(Mathf.Sin(t * 17f + line.Seed)));
                    break;
                case "reel":
                    pos += new Vector3(Mathf.Sin(t * 9f + line.Seed), 0f, Mathf.Cos(t * 7f + line.Seed)) * 0.12f + Vector3.down * 0.03f;
                    break;
                default:
                    // Riding the ripples, with now and then a nibble.
                    pos += Vector3.up * (0.012f * Mathf.Sin(t * 2.1f + line.Seed));
                    if (Mathf.Sin(t * 0.7f + line.Seed * 3f) > 0.97f) pos += Vector3.down * 0.025f;
                    break;
            }
            line.Bobber.transform.position = pos;

            var tip = RodTip(kv.Key);
            if (tip == null)
            {
                line.Renderer.enabled = false;
                continue;
            }
            line.Renderer.enabled = true;
            Vector3 a = tip.Value;
            float sag = line.Phase == "reel" ? 0.02f : Mathf.Clamp(Vector3.Distance(a, pos) * 0.08f, 0.05f, 0.5f);
            for (int i = 0; i < LinePoints; i++)
            {
                float f = i / (float)(LinePoints - 1);
                line.Renderer.SetPosition(i, Vector3.Lerp(a, pos, f) + Vector3.down * (sag * 4f * f * (1f - f)));
            }
        }
    }

    private void MoveJumpers()
    {
        for (int i = _jumpers.Count - 1; i >= 0; i--)
        {
            var j = _jumpers[i];
            float age = Time.time - j.Start;
            var tip = RodTip(j.Angler);
            Vector3 to = tip ?? j.From;
            const float flight = 0.9f;
            const float hold = 1.6f;
            if (j.Go == null || age > flight + hold)
            {
                if (j.Go != null) Destroy(j.Go);
                _jumpers.RemoveAt(i);
                continue;
            }
            if (age < flight)
            {
                float f = age / flight;
                j.Go.transform.position = Vector3.Lerp(j.From, to + Vector3.up * 0.4f, f) + Vector3.up * (1.6f * 4f * f * (1f - f));
                j.Go.transform.rotation = Quaternion.Euler(f * 540f, f * 200f, 0f);
            }
            else
            {
                j.Go.transform.position = to + Vector3.up * (0.4f + 0.03f * Mathf.Sin(age * 12f));
                j.Go.transform.rotation = Quaternion.Euler(0f, age * 90f, 15f * Mathf.Sin(age * 14f));
            }
        }
    }
}
