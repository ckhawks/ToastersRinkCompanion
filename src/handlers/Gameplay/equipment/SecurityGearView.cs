using System;
using System.Collections.Generic;
using ToastersRinkCompanion.handlers.guns;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// The security staff's taser and cuffs (server half: Suite's equipment.SecurityGear), drawn with
/// the models from <see cref="SecurityGearModels"/>.
///
/// A taser shot arrives as <c>equip_fx</c>. The shooter's taser fires: the trigger pulls, the
/// cartridge is spent until the server's cooldown is over, and the rear display blinks while it
/// recharges. Two probes fly from the probe ports to where the shot stopped, trailing copper wires
/// that sag a little, and stay there a moment before they go.
/// </summary>
public static class SecurityGearView
{
    public const string FxMessageType = "equip_fx";

    /// <summary>Matches the server's taser cooldown: the cartridge comes back when the next shot is allowed.</summary>
    private const float ReloadSeconds = 2.5f;

    private const float TriggerPullSeconds = 0.25f;
    private const float TriggerPullDegrees = 25f;

    private const float ProbeSpeed = 45f;

    /// <summary>Seconds the probes and wires stay after the probes land.</summary>
    private const float ProbeLinger = 1.5f;

    /// <summary>Metres between the two probes where they land, like a real taser's spread.</summary>
    private const float ProbeSpread = 0.2f;

    private const float WireWidth = 0.004f;
    private const int WirePoints = 12;

    /// <summary>Sag in the middle of a wire, per metre of its length, and the most it sags.</summary>
    private const float WireSagPerMetre = 0.04f;
    private const float WireMaxSag = 0.4f;

    private static readonly Color WireColor = new(0.8f, 0.45f, 0.25f);
    /// <summary>Tints over the display's readout picture: as drawn when ready, amber while recharging.</summary>
    private static readonly Color DisplayReady = Color.white;
    private static readonly Color DisplayCharging = new(1f, 0.6f, 0.05f);

    [Serializable]
    public class FxPayload
    {
        public ulong c;
        public string i;
        public float x;
        public float y;
        public float z;
        public bool hit;
    }

    /// <summary>One held taser.</summary>
    public sealed class Taser
    {
        public readonly GameObject Root;

        private readonly Transform _cartridge;
        private readonly Transform _trigger;
        private readonly Vector3 _triggerRestPosition;
        private readonly Quaternion _triggerRest;
        private readonly Vector3 _triggerPivot;
        private readonly Material _display;
        private readonly Transform _probeTop;
        private readonly Transform _probeBottom;

        private float _firedAt = float.NegativeInfinity;

        public Taser(GameObject root)
        {
            Root = root;
            _cartridge = SecurityGearModels.Part(root, SecurityGearModels.TaserCartridge);
            _trigger = SecurityGearModels.Part(root, SecurityGearModels.TaserTrigger);
            if (_trigger != null)
            {
                _triggerRestPosition = _trigger.localPosition;
                _triggerRest = _trigger.localRotation;
                _triggerPivot = SecurityGearModels.PartPivot(SecurityGearModels.TaserFile, SecurityGearModels.TaserTrigger)
                                ?? _triggerRestPosition;
            }
            _probeTop = root.transform.Find(SecurityGearModels.TaserProbeTop);
            _probeBottom = root.transform.Find(SecurityGearModels.TaserProbeBottom);

            var display = SecurityGearModels.Part(root, SecurityGearModels.TaserDisplay);
            var renderer = display != null ? display.GetComponentInChildren<Renderer>() : null;
            if (renderer != null)
            {
                _display = renderer.material;
                _display.EnableKeyword("_EMISSION");
                _display.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                SetDisplay(DisplayReady);
            }
        }

        /// <summary>Where the probes leave from: the two ports, or the grip if the model has none.</summary>
        public Vector3 PortTop => _probeTop != null ? _probeTop.position : Root.transform.position;
        public Vector3 PortBottom => _probeBottom != null ? _probeBottom.position : Root.transform.position;
        public Transform PortTopTransform => _probeTop;
        public Transform PortBottomTransform => _probeBottom;

        public void Fire()
        {
            _firedAt = Time.time;
        }

        /// <summary>Per frame: the trigger springs back, the cartridge returns, the display blinks until then.</summary>
        public void Tick()
        {
            float since = Time.time - _firedAt;
            bool charging = since < ReloadSeconds;

            if (_cartridge != null && _cartridge.gameObject.activeSelf == charging) _cartridge.gameObject.SetActive(!charging);

            if (_trigger != null)
            {
                // Turned about the trigger's hinge, its bottom swinging back toward the grip.
                float pull = since < TriggerPullSeconds ? 1f - since / TriggerPullSeconds : 0f;
                var turn = Quaternion.Euler(-TriggerPullDegrees * pull, 0f, 0f);
                _trigger.localPosition = _triggerPivot + turn * (_triggerRestPosition - _triggerPivot);
                _trigger.localRotation = turn * _triggerRest;
            }

            if (_display != null)
            {
                bool lit = !charging || Mathf.Repeat(since, 0.3f) < 0.15f;
                SetDisplay(charging ? (lit ? DisplayCharging : Color.black) : DisplayReady);
            }
        }

        private void SetDisplay(Color color)
        {
            if (_display.HasProperty("_BaseColor")) _display.SetColor("_BaseColor", color);
            if (_display.HasProperty("_EmissionColor")) _display.SetColor("_EmissionColor", color);
        }

        public void Destroy()
        {
            if (_display != null) Object.Destroy(_display);
            if (Root != null) Object.Destroy(Root);
        }
    }

    private class Probe
    {
        public GameObject Model;
        public Transform Port;
        public Vector3 PortPosition;
        public Vector3 From;
        public Vector3 To;
        public LineRenderer Wire;
    }

    private class Shot
    {
        public readonly List<Probe> Probes = new();
        public float Born;
        public float FlightSeconds;
    }

    private static readonly List<Shot> _shots = new();
    private static Material _wireMaterial;
    private static AudioClip _buzz;
    private static GameObject _fxRoot;

    /// <summary>Held tasers by client id, kept up to date by the runner, so a shot fires the right one.</summary>
    public static readonly Dictionary<ulong, Taser> Tasers = new();

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<FxPayload>(FxMessageType, (_, payload) => OnFx(payload));
    }

    // ------------------------------------------------------------------ held items

    public static Taser BuildTaser()
    {
        var root = SecurityGearModels.Build(SecurityGearModels.TaserFile, "Taser") ?? Fallback("Taser", new Color(0.95f, 0.7f, 0.04f));
        return new Taser(root);
    }

    public static GameObject BuildCuffs()
    {
        return SecurityGearModels.Build(SecurityGearModels.CuffsFile, "Cuffs") ?? Fallback("Cuffs", new Color(0.75f, 0.76f, 0.78f));
    }

    /// <summary>A plain box in the item's colour, for when its model is missing, so the item still shows.</summary>
    private static GameObject Fallback(string name, Color color)
    {
        var root = new GameObject(name);
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(box.GetComponent<Collider>());
        box.transform.SetParent(root.transform, false);
        box.transform.localPosition = new Vector3(0f, 0f, 0.08f);
        box.transform.localScale = new Vector3(0.04f, 0.05f, 0.16f);
        box.GetComponent<MeshRenderer>().material.color = color;
        return root;
    }

    // ------------------------------------------------------------------ taser shot

    private static void OnFx(FxPayload payload)
    {
        if (payload == null || payload.i != Equipment.Taser) return;

        Vector3 to = new Vector3(payload.x, payload.y, payload.z);
        Tasers.TryGetValue(payload.c, out var taser);
        if (taser != null && taser.Root == null) taser = null;

        Vector3 from;
        if (taser != null)
        {
            taser.Fire();
            from = (taser.PortTop + taser.PortBottom) * 0.5f;
        }
        else
        {
            var player = PlayerRegistry.GetPlayerByClientId(payload.c);
            if (player == null || player.PlayerBody == null) return;
            from = player.PlayerBody.transform.position + Vector3.up * 1.2f;
        }

        float distance = Vector3.Distance(from, to);
        if (distance < 0.05f) return;

        EnsureFxRoot();
        Vector3 spread = Vector3.up * (ProbeSpread * 0.5f);
        var shot = new Shot
        {
            Born = Time.time,
            FlightSeconds = distance / ProbeSpeed,
        };
        shot.Probes.Add(NewProbe(taser?.PortTopTransform, taser != null ? taser.PortTop : from, to + spread));
        shot.Probes.Add(NewProbe(taser?.PortBottomTransform, taser != null ? taser.PortBottom : from, to - spread));
        _shots.Add(shot);
        Place(shot);

        _buzz ??= BuildBuzz();
        GunAudio.Play(_buzz, from, 1f, 0.5f, 45f);
        if (payload.hit) GunAudio.Play(_buzz, to, 0.8f, 0.6f, 45f);
    }

    private static Probe NewProbe(Transform port, Vector3 from, Vector3 to)
    {
        var model = SecurityGearModels.Build(SecurityGearModels.ProbeFile, "TaserProbe");
        if (model != null) model.transform.SetParent(_fxRoot.transform, false);

        var go = new GameObject("TaserWire");
        go.transform.SetParent(_fxRoot.transform, false);
        var wire = go.AddComponent<LineRenderer>();
        wire.sharedMaterial = WireMaterial();
        wire.positionCount = WirePoints;
        wire.useWorldSpace = true;
        wire.widthMultiplier = WireWidth;
        wire.shadowCastingMode = ShadowCastingMode.Off;
        wire.receiveShadows = false;

        return new Probe
        {
            Model = model,
            Port = port,
            PortPosition = from,
            From = from,
            To = to,
            Wire = wire,
        };
    }

    /// <summary>Called every frame by the runner: flies the probes, redraws the wires, drops finished shots.</summary>
    public static void Tick()
    {
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var shot = _shots[i];
            if (Time.time - shot.Born < shot.FlightSeconds + ProbeLinger)
            {
                Place(shot);
                continue;
            }

            DestroyShot(shot);
            _shots.RemoveAt(i);
        }
    }

    private static void Place(Shot shot)
    {
        float t = shot.FlightSeconds > 0f ? Mathf.Clamp01((Time.time - shot.Born) / shot.FlightSeconds) : 1f;

        foreach (var probe in shot.Probes)
        {
            // The wire stays on the port as the officer moves; the probe flies on from where it left.
            if (probe.Port != null) probe.PortPosition = probe.Port.position;

            Vector3 direction = probe.To - probe.From;
            Vector3 tail = probe.From + direction * t;
            if (probe.Model != null && direction.sqrMagnitude > 0.0001f)
                probe.Model.transform.SetPositionAndRotation(tail, Quaternion.LookRotation(direction.normalized));

            Vector3 span = tail - probe.PortPosition;
            float sag = Mathf.Min(WireMaxSag, span.magnitude * WireSagPerMetre);
            for (int p = 0; p < WirePoints; p++)
            {
                float u = p / (WirePoints - 1f);
                probe.Wire.SetPosition(p, probe.PortPosition + span * u + Vector3.down * (4f * sag * u * (1f - u)));
            }
        }
    }

    private static void DestroyShot(Shot shot)
    {
        foreach (var probe in shot.Probes)
        {
            if (probe.Model != null) Object.Destroy(probe.Model);
            if (probe.Wire != null) Object.Destroy(probe.Wire.gameObject);
        }
    }

    private static Material WireMaterial()
    {
        if (_wireMaterial != null) return _wireMaterial;

        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        _wireMaterial = new Material(shader) { name = "TRC_TaserWire" };
        _wireMaterial.color = WireColor;
        if (_wireMaterial.HasProperty("_BaseColor")) _wireMaterial.SetColor("_BaseColor", WireColor);
        return _wireMaterial;
    }

    private static void EnsureFxRoot()
    {
        if (_fxRoot != null) return;

        _fxRoot = new GameObject("TRC_TaserFx");
        Object.DontDestroyOnLoad(_fxRoot);
    }

    /// <summary>A rough electric crackle: a 120 Hz buzz under clicks of noise, half a second long.</summary>
    private static AudioClip BuildBuzz()
    {
        const int sampleRate = 44100;
        int length = (int)(sampleRate * 0.5f);
        var data = new float[length];
        var random = new System.Random(7);

        for (int i = 0; i < length; i++)
        {
            float t = (float)i / sampleRate;
            float envelope = Mathf.Exp(-t * 4f);
            float buzz = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 120f * t)) * 0.25f;
            float crackle = random.NextDouble() < 0.04 ? (float)(random.NextDouble() * 2.0 - 1.0) : 0f;
            data[i] = (buzz + crackle * 0.8f) * envelope * 0.6f;
        }

        int fade = (int)(sampleRate * 0.005f);
        for (int i = 0; i < fade; i++) data[length - 1 - i] *= (float)i / fade;

        var clip = AudioClip.Create("TRC_TaserBuzz", length, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    /// <summary>Drops the shots in flight. The runner calls this when it goes away.</summary>
    public static void ClearFx()
    {
        foreach (var shot in _shots) DestroyShot(shot);
        _shots.Clear();
        Tasers.Clear();
    }

    /// <summary>Plugin disable: frees the models, the wire material, the clip and the fx root.</summary>
    public static void Teardown()
    {
        ClearFx();
        SecurityGearModels.Teardown();

        if (_wireMaterial != null) Object.Destroy(_wireMaterial);
        _wireMaterial = null;

        if (_buzz != null) Object.Destroy(_buzz);
        _buzz = null;

        if (_fxRoot != null) Object.Destroy(_fxRoot);
        _fxRoot = null;
    }
}
