using System;
using System.Collections.Generic;
using ToastersRinkCompanion.handlers.guns;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// The security staff's taser and cuffs (server half: Suite's equipment.SecurityGear). Both are
/// built from primitives, with no model file: a root whose origin is the grip and whose +Z points
/// down the aim, like the flashlight.
///
/// A taser shot arrives as <c>equip_fx</c> and is drawn as two jittering wires from the taser's
/// muzzle to where the dart stopped, with a short electric buzz.
/// </summary>
public static class SecurityGearView
{
    public const string FxMessageType = "equip_fx";

    private const float WireSeconds = 0.6f;
    private const float WireWidth = 0.012f;
    private const int WirePoints = 12;
    private const float WireJitter = 0.05f;

    private static readonly Color TaserBody = new(0.95f, 0.8f, 0.1f);
    private static readonly Color DarkGrip = new(0.06f, 0.06f, 0.06f);
    private static readonly Color Steel = new(0.72f, 0.74f, 0.78f);
    private static readonly Color WireColor = new(0.65f, 0.85f, 1f);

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

    private class Wire
    {
        public LineRenderer[] Lines;
        public Vector3 From;
        public Vector3 To;
        public float Born;
    }

    private static readonly Dictionary<Color, Material> _materials = new();
    private static readonly List<Wire> _wires = new();
    private static Material _wireMaterial;
    private static AudioClip _buzz;
    private static GameObject _fxRoot;

    /// <summary>Taser muzzles by client id, kept up to date by the runner, so a shot starts at the gun.</summary>
    public static readonly Dictionary<ulong, Transform> Muzzles = new();

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<FxPayload>(FxMessageType, (_, payload) => OnFx(payload));
    }

    // ------------------------------------------------------------------ models

    /// <summary>A new held item. muzzle is the taser's dart exit, null for the cuffs.</summary>
    public static GameObject Build(string item, out Transform muzzle)
    {
        muzzle = null;
        var root = new GameObject(item == Equipment.Cuffs ? "Cuffs" : "Taser");

        if (item == Equipment.Cuffs)
        {
            // Two rings side by side across the aim, joined by a short chain.
            Part(root, PrimitiveType.Cylinder, Steel, new Vector3(-0.045f, 0f, 0.06f), Quaternion.identity, new Vector3(0.07f, 0.006f, 0.07f));
            Part(root, PrimitiveType.Cylinder, Steel, new Vector3(0.045f, 0f, 0.06f), Quaternion.identity, new Vector3(0.07f, 0.006f, 0.07f));
            Part(root, PrimitiveType.Cylinder, DarkGrip, new Vector3(-0.045f, 0.001f, 0.06f), Quaternion.identity, new Vector3(0.05f, 0.007f, 0.05f));
            Part(root, PrimitiveType.Cylinder, DarkGrip, new Vector3(0.045f, 0.001f, 0.06f), Quaternion.identity, new Vector3(0.05f, 0.007f, 0.05f));
            Part(root, PrimitiveType.Cube, Steel, new Vector3(0f, 0f, 0.06f), Quaternion.identity, new Vector3(0.03f, 0.008f, 0.008f));
            return root;
        }

        // Grip down from the origin, the body forward along +Z, a dark cartridge at the front.
        Part(root, PrimitiveType.Cube, DarkGrip, new Vector3(0f, -0.04f, -0.01f), Quaternion.Euler(-15f, 0f, 0f), new Vector3(0.03f, 0.09f, 0.035f));
        Part(root, PrimitiveType.Cube, TaserBody, new Vector3(0f, 0.01f, 0.06f), Quaternion.identity, new Vector3(0.04f, 0.045f, 0.16f));
        Part(root, PrimitiveType.Cube, DarkGrip, new Vector3(0f, 0.01f, 0.155f), Quaternion.identity, new Vector3(0.045f, 0.05f, 0.04f));

        var tip = new GameObject("Muzzle");
        tip.transform.SetParent(root.transform, false);
        tip.transform.localPosition = new Vector3(0f, 0.01f, 0.18f);
        muzzle = tip.transform;
        return root;
    }

    private static void Part(GameObject root, PrimitiveType type, Color color, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        var part = GameObject.CreatePrimitive(type);
        Object.Destroy(part.GetComponent<Collider>());
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localRotation = rotation;
        part.transform.localScale = scale;

        var renderer = part.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = MaterialFor(color);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    private static Material MaterialFor(Color color)
    {
        if (_materials.TryGetValue(color, out var material) && material != null) return material;

        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        material = new Material(shader) { name = "TRC_SecurityGear" };
        material.color = color;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        _materials[color] = material;
        return material;
    }

    // ------------------------------------------------------------------ taser shot

    private static void OnFx(FxPayload payload)
    {
        if (payload == null || payload.i != Equipment.Taser) return;

        Vector3 to = new Vector3(payload.x, payload.y, payload.z);
        Vector3 from = to;
        if (Muzzles.TryGetValue(payload.c, out var muzzle) && muzzle != null) from = muzzle.position;
        else
        {
            var player = PlayerRegistry.GetPlayerByClientId(payload.c);
            if (player != null && player.PlayerBody != null) from = player.PlayerBody.transform.position + Vector3.up * 1.2f;
        }

        if ((to - from).sqrMagnitude < 0.01f) return;

        EnsureFxRoot();
        var wire = new Wire
        {
            Lines = new[]
            {
                NewLine(),
                NewLine(),
            },
            From = from,
            To = to,
            Born = Time.time,
        };
        _wires.Add(wire);
        Place(wire);

        _buzz ??= BuildBuzz();
        GunAudio.Play(_buzz, from, 1f, 0.5f, 45f);
        if (payload.hit) GunAudio.Play(_buzz, to, 0.8f, 0.6f, 45f);
    }

    /// <summary>Called every frame by the runner: re-jitters the wires and drops the old ones.</summary>
    public static void Tick()
    {
        for (int i = _wires.Count - 1; i >= 0; i--)
        {
            var wire = _wires[i];
            if (Time.time - wire.Born < WireSeconds)
            {
                Place(wire);
                continue;
            }

            foreach (var line in wire.Lines)
                if (line != null) Object.Destroy(line.gameObject);
            _wires.RemoveAt(i);
        }
    }

    /// <summary>Two wires a few centimetres apart, each with a slight sag and fresh jitter.</summary>
    private static void Place(Wire wire)
    {
        Vector3 along = wire.To - wire.From;
        Vector3 side = Vector3.Cross(along.normalized, Vector3.up);
        if (side.sqrMagnitude < 0.0001f) side = Vector3.right;
        side.Normalize();

        float fade = 1f - (Time.time - wire.Born) / WireSeconds;
        for (int l = 0; l < wire.Lines.Length; l++)
        {
            var line = wire.Lines[l];
            if (line == null) continue;

            Vector3 offset = side * (l == 0 ? -0.025f : 0.025f);
            for (int p = 0; p < WirePoints; p++)
            {
                float t = p / (WirePoints - 1f);
                Vector3 point = wire.From + along * t + offset * (1f - t);
                point += Vector3.down * (Mathf.Sin(t * Mathf.PI) * 0.08f);
                if (p > 0 && p < WirePoints - 1) point += Random.insideUnitSphere * WireJitter;
                line.SetPosition(p, point);
            }

            line.widthMultiplier = WireWidth * Mathf.Max(0.2f, fade);
        }
    }

    private static LineRenderer NewLine()
    {
        var go = new GameObject("TaserWire");
        go.transform.SetParent(_fxRoot.transform, false);

        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = WireMaterial();
        line.positionCount = WirePoints;
        line.useWorldSpace = true;
        line.widthMultiplier = WireWidth;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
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

    /// <summary>Drops the wires in flight. The runner calls this when it goes away.</summary>
    public static void ClearFx()
    {
        foreach (var wire in _wires)
        foreach (var line in wire.Lines)
            if (line != null) Object.Destroy(line.gameObject);
        _wires.Clear();
        Muzzles.Clear();
    }

    /// <summary>Plugin disable: frees the shared materials, the clip and the fx root.</summary>
    public static void Teardown()
    {
        ClearFx();

        foreach (var material in _materials.Values)
            if (material != null) Object.Destroy(material);
        _materials.Clear();

        if (_wireMaterial != null) Object.Destroy(_wireMaterial);
        _wireMaterial = null;

        if (_buzz != null) Object.Destroy(_buzz);
        _buzz = null;

        if (_fxRoot != null) Object.Destroy(_fxRoot);
        _fxRoot = null;
    }
}
