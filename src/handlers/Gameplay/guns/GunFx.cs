using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Shot effects for gun mode, ported in spirit from boxfps (scripts/fx): a star-and-plume
/// muzzle flash with a light pop, muzzle smoke, a tracer streak that travels, sparks and
/// dust at the impact, bullet holes that stay stuck to whatever they hit, and spent casings
/// that fly from the ejection port, bounce on the ice and tinkle.
///
/// Everything is pooled and capped. Casings are not rigidbodies: a lobby spraying throws out
/// dozens a second, so they are integrated by hand and bounce off a raycast, as in boxfps.
/// </summary>
public sealed class GunFx
{
    // ---------------------------------------------------------------- tuning

    private const float FlashLife = 0.055f;
    private const float FlashGrow = 0.5f;
    private const float FlashStarSize = 0.3f;
    private const float FlashPlumeWidth = 0.15f;
    private const float FlashPlumeLength = 0.42f;
    private const float FlashLightIntensity = 4f;
    private const float FlashLightRange = 5f;

    private const float TracerSpeed = 380f;
    private const float TracerLength = 4f;
    private const float TracerWidth = 0.035f;

    private const int CasingCap = 96;
    private const float CasingLife = 12f;

    /// <summary>Brass is drawn bigger than life so it reads beside Puck's oversized players.</summary>
    private const float CasingDrawnScale = 2f;

    private const float CasingBounce = 0.38f;
    private const float CasingFriction = 0.55f;
    private const float CasingRestSpeed = 0.35f;
    private const int CasingHeardBounces = 2;

    private const int DecalCap = 200;
    private const float DecalSize = 0.07f;
    private const float DecalLife = 45f;

    private static readonly string[] BrassSounds =
    {
        "brass_1.wav",
        "brass_2.wav",
        "brass_3.wav",
    };

    private static readonly string[] ShellSounds =
    {
        "shell_1.wav",
        "shell_2.wav",
        "shell_3.wav",
        "shell_4.wav",
    };

    private static readonly string[] ImpactSounds =
    {
        "impact_hard.wav",
        "impact_hard_2.wav",
    };

    // ---------------------------------------------------------------- state

    private class Flash
    {
        public GameObject Root;
        public MeshRenderer Star;
        public MeshRenderer[] Plumes;
        public Light Light;
        public float Born;
        public float Size;
        public float Intensity;
    }

    private class Tracer
    {
        public LineRenderer Line;
        public Vector3 From;
        public Vector3 Direction;
        public float Distance;
        public float Born;
    }

    private class Casing
    {
        public GameObject Object;
        public MeshFilter Filter;
        public MeshRenderer Renderer;
        public Vector3 Velocity;
        public Vector3 SpinAxis;
        public float SpinSpeed;
        public float Age;
        public int Bounces;
        public bool Resting;
        public bool Shell;
        public float Radius;
    }

    private class Decal
    {
        public GameObject Object;
        public float Born;
    }

    private class Delayed
    {
        public float At;
        public Action Run;
    }

    private readonly Transform _root;
    private readonly Shader _unlit;
    private readonly Shader _lit;
    private readonly Mesh _quad;

    private readonly List<Flash> _flashes = new();
    private readonly Stack<Flash> _flashPool = new();
    private readonly List<Tracer> _tracers = new();
    private readonly Stack<Tracer> _tracerPool = new();
    private readonly List<Casing> _casings = new();
    private readonly Queue<Decal> _decals = new();
    private readonly List<Delayed> _delayed = new();

    private readonly Material[] _starMaterials;
    private readonly Material _plumeMaterial;
    private readonly Material _tracerMaterial;
    private readonly Material _holeMaterial;

    private readonly ParticleSystem _sparks;
    private readonly ParticleSystem _smoke;
    private Material _sparkMaterial;
    private Material _smokeMaterial;

    private readonly MaterialPropertyBlock _block = new();
    private readonly RaycastHit[] _hits = new RaycastHit[16];

    private int _surfaceMask;

    public GunFx(Transform parent, Shader unlit, Shader lit)
    {
        _root = new GameObject("GunFx").transform;
        _root.SetParent(parent, false);
        _unlit = unlit;
        _lit = lit;

        var temp = GameObject.CreatePrimitive(PrimitiveType.Quad);
        _quad = temp.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(temp);

        _starMaterials = new Material[GunAssets.StarCount];
        for (int i = 0; i < _starMaterials.Length; i++)
            _starMaterials[i] = GunAssets.Additive(unlit, GunAssets.Star(i), Color.white);

        _plumeMaterial = GunAssets.Additive(unlit, GunAssets.Plume, Color.white);
        _tracerMaterial = GunAssets.Additive(unlit, GunAssets.Streak, Color.white);
        _holeMaterial = GunAssets.AlphaBlended(unlit, GunAssets.Hole, Color.white);

        _sparks = BuildSparks();
        _smoke = BuildSmoke();
    }

    public void Destroy()
    {
        if (_root != null) Object.Destroy(_root.gameObject);

        foreach (var decal in _decals)
            if (decal.Object != null) Object.Destroy(decal.Object);

        _decals.Clear();
        _delayed.Clear();
        _flashes.Clear();
        _flashPool.Clear();
        _tracers.Clear();
        _tracerPool.Clear();
        _casings.Clear();

        // Materials made in the constructor; each runner builds its own set.
        foreach (var material in _starMaterials)
            if (material != null) Object.Destroy(material);
        if (_plumeMaterial != null) Object.Destroy(_plumeMaterial);
        if (_tracerMaterial != null) Object.Destroy(_tracerMaterial);
        if (_holeMaterial != null) Object.Destroy(_holeMaterial);
        if (_sparkMaterial != null) Object.Destroy(_sparkMaterial);
        if (_smokeMaterial != null) Object.Destroy(_smokeMaterial);
    }

    // ---------------------------------------------------------------- shot

    /// <param name="muzzle">Muzzle transform of the drawn gun; +Z is the bore.</param>
    /// <param name="ejection">Ejection port on the drawn gun, or null when not drawn.</param>
    /// <param name="local">Your own shot: plays the shooter's-ear layer of a sound set.</param>
    public void Shot(Transform muzzle, Transform ejection, Vector3 muzzlePosition, Vector3 bore, GunMode.GunPayload gun,
        Vector3[] ends, int[] kinds, bool local)
    {
        float flashSize = gun != null && gun.flashSize > 0f ? gun.flashSize : 1f;

        SpawnFlash(muzzlePosition, bore, flashSize);
        EmitSmoke(muzzlePosition + bore * 0.05f, bore, flashSize);

        for (int i = 0; i < ends.Length; i++)
        {
            SpawnTracer(muzzlePosition, ends[i]);

            int kind = kinds != null && i < kinds.Length ? kinds[i] : 0;
            if (kind != 0) Impact(muzzlePosition, ends[i], kind, i == 0);
        }

        PlayShotSound(gun, muzzlePosition, local);

        if (gun == null) return;

        float delay = gun.actionDelay;
        if (!string.IsNullOrEmpty(gun.actionSound))
        {
            var actionClip = GunAssets.Clip(gun.actionSound);
            Later(delay, () =>
            {
                Vector3 at = muzzle != null ? muzzle.position : muzzlePosition;
                GunAudio.Play(actionClip, at, 1f, 0.6f, 30f);
            });
        }

        if (!string.IsNullOrEmpty(gun.casing) && ejection != null)
        {
            bool shell = gun.casing.StartsWith("shell", StringComparison.OrdinalIgnoreCase);
            Later(delay, () =>
            {
                if (ejection != null) EjectCasing(ejection, gun.casing, gun.casingLength, shell);
            });
        }
    }

    private void Impact(Vector3 from, Vector3 point, int kind, bool audible)
    {
        Vector3 direction = point - from;
        if (direction.sqrMagnitude < 0.0001f) return;
        direction.Normalize();

        Vector3 normal = -direction;
        Transform surface = null;

        // The server only sends where the pellet stopped. Re-cast a short ray across that
        // point to find what it stopped on, for the surface normal and something to stick
        // the hole to.
        int count = Physics.RaycastNonAlloc(point - direction * 0.4f, direction, _hits, 0.8f, SurfaceMask,
            QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var hit = _hits[i];
            if (hit.distance >= best) continue;
            if (hit.collider.GetComponentInParent<Stick>() != null) continue;

            best = hit.distance;
            normal = hit.normal;
            surface = hit.collider.transform;
            point = hit.point;
        }

        // 4 is a player the shot couldn't hurt (teammate, spawn protected): same impact, no hit marker.
        bool player = kind == 3 || kind == 4;
        EmitSparks(point, normal, player ? 3 : 8);
        EmitDust(point, normal, player ? 4 : 3, player ? new Color(0.55f, 0.15f, 0.12f, 0.8f) : new Color(0.8f, 0.82f, 0.85f, 0.7f));

        // Not on your own body: the first-person camera sits inside it, so a hole stuck there
        // floats in front of your view.
        bool onLocalPlayer = surface != null && surface.GetComponentInParent<PlayerBody>() is { } body
                             && body.Player != null && body.Player.IsLocalPlayer;
        if (surface != null && !onLocalPlayer) SpawnDecal(point, normal, surface, player ? 0.75f : 1f);

        if (audible)
            GunAudio.Play(GunAssets.Clip(ImpactSounds[Random.Range(0, ImpactSounds.Length)]), point, Random.Range(0.9f, 1.1f), 0.35f, 25f);
    }

    private int SurfaceMask
    {
        get
        {
            if (_surfaceMask != 0) return _surfaceMask;

            int mask = 1 << 0;
            foreach (var name in new[]
                     {
                         "Puck",
                         "Player",
                         "Player Mesh",
                         "Ice",
                         "Boards",
                         "Goal Post",
                         "Goal Net",
                     })
            {
                int layer = LayerMask.NameToLayer(name);
                if (layer >= 0) mask |= 1 << layer;
            }

            _surfaceMask = mask;
            return _surfaceMask;
        }
    }

    private const float ShotVolume = 0.9f;

    /// <summary>Room tails overlap heavily under automatic fire; one this often is plenty.</summary>
    private const float TailInterval = 0.12f;

    private float _lastTail = -999f;

    /// <summary>
    /// The gun's gunsynth set when it has one: the shot layer for your ear or everyone
    /// else's, plus the room tail. Otherwise the single shot file.
    /// </summary>
    private void PlayShotSound(GunMode.GunPayload gun, Vector3 position, bool local)
    {
        var set = GunAssets.Set(gun?.soundSet);
        var shot = set != null ? GunAssets.Pick(local && set.Fp.Length > 0 ? set.Fp : set.Tp.Length > 0 ? set.Tp : set.Fp) : null;

        if (shot == null)
        {
            GunAudio.Play(GunAssets.Clip(gun?.sound), position, gun != null && gun.soundPitch > 0f ? gun.soundPitch : 1f, ShotVolume, 140f);
            return;
        }

        GunAudio.Play(shot, position, 1f, ShotVolume * Decibels(gun.soundGainDb), 140f);

        if (Time.time - _lastTail < TailInterval) return;

        var tail = GunAssets.Pick(set.Tail);
        if (tail == null) return;

        _lastTail = Time.time;
        GunAudio.Play(tail, position, 1f, Mathf.Min(1f, ShotVolume * Decibels(gun.tailGainDb)), 200f);
    }

    private static float Decibels(float db) => Mathf.Pow(10f, db / 20f);

    private void Later(float delay, Action run)
    {
        if (delay <= 0f)
        {
            run();
            return;
        }

        _delayed.Add(new Delayed
        {
            At = Time.time + delay,
            Run = run,
        });
    }

    // ---------------------------------------------------------------- flash

    private void SpawnFlash(Vector3 position, Vector3 bore, float size)
    {
        var flash = _flashPool.Count > 0 ? _flashPool.Pop() : NewFlash();

        flash.Root.transform.SetPositionAndRotation(position, Quaternion.LookRotation(bore) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
        flash.Star.sharedMaterial = _starMaterials[Random.Range(0, _starMaterials.Length)];

        float stretch = Random.Range(0.8f, 1.25f);
        foreach (var plume in flash.Plumes)
        {
            plume.transform.localScale = new Vector3(FlashPlumeWidth, FlashPlumeLength * stretch, 1f);
            plume.transform.localPosition = new Vector3(0f, 0f, FlashPlumeLength * stretch * 0.5f);
        }

        flash.Size = size * Random.Range(0.8f, 1.2f);
        flash.Intensity = FlashLightIntensity * Mathf.Min(1.5f, size);
        flash.Light.enabled = size > 0.5f;
        flash.Born = Time.time;
        flash.Root.SetActive(true);

        AgeFlash(flash, 0f);
        _flashes.Add(flash);
    }

    private Flash NewFlash()
    {
        var root = new GameObject("GunFlash");
        root.transform.SetParent(_root, false);

        var flash = new Flash
        {
            Root = root,
            Star = Sprite(root.transform, "Star", null),
            Plumes = new[]
            {
                Sprite(root.transform, "Plume", _plumeMaterial),
                Sprite(root.transform, "Plume", _plumeMaterial),
            },
        };

        flash.Star.transform.localScale = new Vector3(FlashStarSize, FlashStarSize, 1f);
        flash.Star.transform.localPosition = new Vector3(0f, 0f, 0.02f);

        // Two quads crossed along the bore: the quad's long side (local Y) laid down +Z.
        flash.Plumes[0].transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        flash.Plumes[1].transform.localRotation = Quaternion.Euler(0f, 0f, 90f) * Quaternion.Euler(90f, 0f, 0f);

        var lightObject = new GameObject("Light");
        lightObject.transform.SetParent(root.transform, false);
        lightObject.transform.localPosition = new Vector3(0f, 0f, 0.15f);
        flash.Light = lightObject.AddComponent<Light>();
        flash.Light.type = LightType.Point;
        flash.Light.color = new Color(1f, 0.72f, 0.42f);
        flash.Light.range = FlashLightRange;
        flash.Light.shadows = LightShadows.None;

        return flash;
    }

    private MeshRenderer Sprite(Transform parent, string name, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = _quad;

        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return renderer;
    }

    /// <summary><paramref name="t"/> 0 on the shot's frame to 1 at the end: it swells and cools.</summary>
    private void AgeFlash(Flash flash, float t)
    {
        float heat = 1f - t;
        flash.Root.transform.localScale = Vector3.one * flash.Size * (1f + t * FlashGrow);

        _block.SetColor("_BaseColor", new Color(heat, heat * heat, heat * heat, 1f));
        flash.Star.SetPropertyBlock(_block);
        foreach (var plume in flash.Plumes) plume.SetPropertyBlock(_block);

        // A sharp pop that falls off fast, not a lamp dimming.
        flash.Light.intensity = flash.Intensity * heat * heat;
    }

    // ---------------------------------------------------------------- tracer

    private void SpawnTracer(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance < 0.05f) return;

        var tracer = _tracerPool.Count > 0 ? _tracerPool.Pop() : NewTracer();
        tracer.From = from;
        tracer.Direction = delta / distance;
        tracer.Distance = distance;
        tracer.Born = Time.time;
        tracer.Line.gameObject.SetActive(true);

        PlaceTracer(tracer, 0f);
        _tracers.Add(tracer);
    }

    private Tracer NewTracer()
    {
        var go = new GameObject("GunTracer");
        go.transform.SetParent(_root, false);

        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = _tracerMaterial;
        line.positionCount = 2;
        line.useWorldSpace = true;
        line.textureMode = LineTextureMode.Stretch;
        line.widthMultiplier = TracerWidth;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;

        return new Tracer { Line = line };
    }

    /// <returns>False once the streak has reached the end and faded.</returns>
    private bool PlaceTracer(Tracer tracer, float age)
    {
        float head = Mathf.Min(tracer.Distance, age * TracerSpeed + TracerLength * 0.5f);
        float tail = Mathf.Max(0f, head - TracerLength);
        if (age * TracerSpeed - TracerLength > tracer.Distance) return false;

        tracer.Line.SetPosition(0, tracer.From + tracer.Direction * tail);
        tracer.Line.SetPosition(1, tracer.From + tracer.Direction * head);
        return true;
    }

    // ---------------------------------------------------------------- particles

    private ParticleSystem BuildSparks()
    {
        var go = new GameObject("GunSparks");
        go.transform.SetParent(_root, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.3f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.045f);
        main.startColor = new Color(1f, 0.75f, 0.35f);
        main.gravityModifier = 1.2f;
        main.maxParticles = 600;

        var emission = ps.emission;
        emission.enabled = false;

        var shape = ps.shape;
        shape.enabled = false;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.035f;
        renderer.lengthScale = 1f;
        _sparkMaterial = GunAssets.Additive(_unlit, GunAssets.Puff, Color.white);
        renderer.sharedMaterial = _sparkMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        ps.Play();
        return ps;
    }

    private ParticleSystem BuildSmoke()
    {
        var go = new GameObject("GunSmoke");
        go.transform.SetParent(_root, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.03f;
        main.maxParticles = 600;

        var emission = ps.emission;
        emission.enabled = false;

        var shape = ps.shape;
        shape.enabled = false;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.4f));

        var color = ps.colorOverLifetime;
        color.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = gradient;

        var velocity = ps.limitVelocityOverLifetime;
        velocity.enabled = true;
        velocity.limit = 0.3f;
        velocity.dampen = 0.15f;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        _smokeMaterial = GunAssets.AlphaBlended(_unlit, GunAssets.Puff, Color.white);
        renderer.sharedMaterial = _smokeMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        ps.Play();
        return ps;
    }

    private void EmitSparks(Vector3 point, Vector3 normal, int count)
    {
        var emit = new ParticleSystem.EmitParams();
        for (int i = 0; i < count; i++)
        {
            Vector3 direction = (normal + Random.insideUnitSphere * 0.8f).normalized;
            emit.position = point + normal * 0.01f;
            emit.velocity = direction * Random.Range(2f, 5f);
            _sparks.Emit(emit, 1);
        }
    }

    private void EmitDust(Vector3 point, Vector3 normal, int count, Color color)
    {
        var emit = new ParticleSystem.EmitParams { startColor = color };
        for (int i = 0; i < count; i++)
        {
            emit.position = point + normal * 0.03f;
            emit.velocity = (normal + Random.insideUnitSphere * 0.6f) * Random.Range(0.4f, 1.2f);
            _smoke.Emit(emit, 1);
        }
    }

    private void EmitSmoke(Vector3 point, Vector3 bore, float size)
    {
        var emit = new ParticleSystem.EmitParams { startColor = new Color(0.85f, 0.85f, 0.85f, 0.35f) };
        int count = size > 0.5f ? 2 : 1;
        for (int i = 0; i < count; i++)
        {
            emit.position = point;
            emit.velocity = bore * Random.Range(0.6f, 1.6f) + Random.insideUnitSphere * 0.2f;
            emit.startSize = Random.Range(0.06f, 0.12f) * Mathf.Max(0.6f, size);
            _smoke.Emit(emit, 1);
        }
    }

    // ---------------------------------------------------------------- casings

    private void EjectCasing(Transform port, string file, float length, bool shell)
    {
        var model = GunAssets.Casing(file, _lit);
        if (model == null) return;

        Casing casing;
        if (_casings.Count >= CasingCap)
        {
            casing = _casings[0];
            _casings.RemoveAt(0);
        }
        else
        {
            var go = new GameObject("GunCasing");
            go.transform.SetParent(_root, false);
            casing = new Casing
            {
                Object = go,
                Filter = go.AddComponent<MeshFilter>(),
                Renderer = go.AddComponent<MeshRenderer>(),
            };
            casing.Renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        float scale = (length > 0f ? length : 0.04f) * CasingDrawnScale / model.SourceLength;
        casing.Filter.sharedMesh = model.Mesh;
        casing.Renderer.sharedMaterials = model.Materials;
        casing.Object.transform.localScale = Vector3.one * scale;
        casing.Object.transform.SetPositionAndRotation(port.position, port.rotation);
        casing.Object.SetActive(true);

        // Out to the right, up and a little back, with real ejection's scatter.
        Vector3 local = new Vector3(1f, Random.Range(0.25f, 0.9f), Random.Range(-0.5f, 0.1f)).normalized;
        float speed = shell ? Random.Range(1.3f, 2.4f) : Random.Range(1.8f, 3.4f);

        casing.Velocity = port.rotation * local * speed;
        casing.SpinAxis = Random.onUnitSphere;
        casing.SpinSpeed = Random.Range(15f, 30f) * Mathf.Rad2Deg;
        casing.Age = 0f;
        casing.Bounces = 0;
        casing.Resting = false;
        casing.Shell = shell;
        casing.Radius = model.Mesh.bounds.extents.x * scale;

        _casings.Add(casing);
    }

    private void TickCasings(float deltaTime)
    {
        Vector3 gravity = Physics.gravity;

        for (int i = _casings.Count - 1; i >= 0; i--)
        {
            var c = _casings[i];
            if (c.Object == null)
            {
                _casings.RemoveAt(i);
                continue;
            }

            c.Age += deltaTime;
            if (c.Age >= CasingLife)
            {
                c.Object.SetActive(false);
                _casings.RemoveAt(i);
                Object.Destroy(c.Object);
                continue;
            }

            if (c.Resting) continue;

            var t = c.Object.transform;
            c.Velocity += gravity * deltaTime;

            Vector3 from = t.position;
            Vector3 step = c.Velocity * deltaTime;
            Vector3 to = from + step;

            if (step.sqrMagnitude > 0f && Physics.Raycast(from, step.normalized, out RaycastHit hit, step.magnitude + 0.005f,
                    CasingMask, QueryTriggerInteraction.Ignore))
            {
                Vector3 n = hit.normal;
                float into = Vector3.Dot(c.Velocity, n);
                Vector3 tangent = c.Velocity - n * into;

                // A tumbling case lands on a rim or an end, never flat, so each bounce kicks
                // it sideways by a random amount and keeps a random share of its spring.
                Vector3 kick = Random.insideUnitSphere;
                kick = (kick - n * Vector3.Dot(kick, n)) * -into * 0.3f;
                c.Velocity = tangent * CasingFriction - n * into * CasingBounce * Random.Range(0.6f, 1.4f) + kick;
                to = hit.point + n * 0.004f;
                c.SpinSpeed *= 0.5f;

                if (c.Bounces < CasingHeardBounces && -into > 0.8f)
                {
                    var set = c.Shell ? ShellSounds : BrassSounds;
                    GunAudio.Play(GunAssets.Clip(set[Random.Range(0, set.Length)]), hit.point, Random.Range(0.9f, 1.12f),
                        0.3f * (c.Bounces == 0 ? 1f : 0.5f), 18f);
                }

                c.Bounces++;

                if (c.Velocity.magnitude < CasingRestSpeed && n.y > 0.6f)
                {
                    // On its side, at whatever heading it landed.
                    c.Resting = true;
                    float yaw = t.eulerAngles.y;
                    t.SetPositionAndRotation(hit.point + n * c.Radius, Quaternion.Euler(0f, yaw, 0f));
                    continue;
                }
            }

            t.position = to;
            if (c.SpinSpeed > 0.01f) t.rotation = Quaternion.AngleAxis(c.SpinSpeed * deltaTime, c.SpinAxis) * t.rotation;
        }
    }

    private int _casingMask;

    private int CasingMask
    {
        get
        {
            if (_casingMask != 0) return _casingMask;

            int mask = 1 << 0;
            foreach (var name in new[]
                     {
                         "Ice",
                         "Boards",
                         "Goal Post",
                     })
            {
                int layer = LayerMask.NameToLayer(name);
                if (layer >= 0) mask |= 1 << layer;
            }

            _casingMask = mask;
            return _casingMask;
        }
    }

    // ---------------------------------------------------------------- decals

    private void SpawnDecal(Vector3 point, Vector3 normal, Transform surface, float size)
    {
        Decal decal = null;
        while (_decals.Count >= DecalCap)
        {
            var old = _decals.Dequeue();
            if (old.Object != null)
            {
                decal = old;
                break;
            }
        }

        if (decal == null)
        {
            var go = new GameObject("BulletHole");
            go.AddComponent<MeshFilter>().sharedMesh = _quad;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _holeMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            decal = new Decal { Object = go };
        }

        var t = decal.Object.transform;

        // Detach first so the world scale below is not distorted by the previous surface.
        t.SetParent(null, false);
        t.SetPositionAndRotation(point + normal * 0.004f,
            Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
        t.localScale = Vector3.one * DecalSize * size * Random.Range(0.85f, 1.15f);

        // Stuck to what it hit: a hole in the puck travels with the puck.
        t.SetParent(surface, true);
        decal.Object.SetActive(true);
        decal.Born = Time.time;

        _decals.Enqueue(decal);
    }

    private void TickDecals()
    {
        // Oldest first: anything past its life comes off the front of the queue.
        while (_decals.Count > 0)
        {
            var decal = _decals.Peek();
            if (decal.Object != null && Time.time - decal.Born < DecalLife) break;

            _decals.Dequeue();
            if (decal.Object != null) Object.Destroy(decal.Object);
        }
    }

    // ---------------------------------------------------------------- tick

    public void Tick(float deltaTime)
    {
        float now = Time.time;

        for (int i = _delayed.Count - 1; i >= 0; i--)
        {
            if (now < _delayed[i].At) continue;

            var run = _delayed[i].Run;
            _delayed.RemoveAt(i);

            try { run(); }
            catch (Exception e) { Plugin.LogError($"GunFx delayed effect failed: {e.Message}"); }
        }

        for (int i = _flashes.Count - 1; i >= 0; i--)
        {
            var flash = _flashes[i];
            float t = (now - flash.Born) / FlashLife;
            if (t >= 1f)
            {
                flash.Root.SetActive(false);
                _flashes.RemoveAt(i);
                _flashPool.Push(flash);
                continue;
            }

            AgeFlash(flash, t);
        }

        for (int i = _tracers.Count - 1; i >= 0; i--)
        {
            var tracer = _tracers[i];
            if (PlaceTracer(tracer, now - tracer.Born)) continue;

            tracer.Line.gameObject.SetActive(false);
            _tracers.RemoveAt(i);
            _tracerPool.Push(tracer);
        }

        TickCasings(deltaTime);
        TickDecals();
    }
}
