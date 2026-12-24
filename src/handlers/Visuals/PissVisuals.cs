using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Draws what the server tells us about pissing: a translucent disc on the ice for
/// every puddle, and a stream of droplets in front of every player who is currently
/// going.
///
/// Everything here is procedural -- primitives, a runtime material and a particle
/// system built in code -- so the feature ships without an asset bundle. Streams are
/// parented to the player's body, so they follow skating and turning for free with no
/// per-frame update of our own.
///
/// The server is the only authority. This class never decides that a puddle exists, how
/// big it is, or who is streaming; it just reconciles the scene against the last
/// <c>piss_state</c> it was handed.
/// </summary>
public static class PissVisuals
{
    public const string StateMessageType = "piss_state";

    /// <summary>Piss yellow, deliberately translucent so the ice reads through it.</summary>
    private static readonly Color PuddleColor = new(0.93f, 0.85f, 0.22f, 0.55f);

    private static readonly Color DropletColor = new(0.97f, 0.9f, 0.3f, 1f);

    /// <summary>
    /// Height the disc floats above the surface it sits on. Enough to beat z-fighting
    /// with the floor, small enough that skates still look like they are in it.
    /// </summary>
    private const float PuddleHeight = 0.012f;

    /// <summary>Cylinder primitives are two units tall, so this is a 2cm-thick disc.</summary>
    private const float PuddleThickness = 0.01f;

    private static readonly Dictionary<int, GameObject> _puddles = new();
    private static readonly Dictionary<ulong, GameObject> _streams = new();

    private static Material _puddleMaterial;
    private static Material _dropletMaterial;
    private static Mesh _dropletMesh;

    [Serializable]
    public class PuddlePayload
    {
        public int id;
        public float x;

        /// <summary>
        /// Height of the surface the puddle sits on, for the hub's upper floors. Servers
        /// that predate it leave it out, which reads as 0: the ice, where every puddle
        /// was before.
        /// </summary>
        public float y;

        public float z;
        public float radius;
    }

    [Serializable]
    public class PissStatePayload
    {
        public bool enabled;
        public PuddlePayload[] puddles;
        public ulong[] streaming;
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<PissStatePayload>(StateMessageType,
            (_, payload) => Apply(payload));
    }

    // ---------------------------------------------------------------- applying

    private static void Apply(PissStatePayload payload)
    {
        if (payload == null) return;

        try
        {
            PissInput.SetFeatureEnabled(payload.enabled);
            PissHUD.SetFeatureEnabled(payload.enabled);

            if (!payload.enabled)
            {
                Clear();
                return;
            }

            SyncPuddles(payload.puddles ?? Array.Empty<PuddlePayload>());
            SyncStreams(payload.streaming ?? Array.Empty<ulong>());
        }
        catch (Exception e)
        {
            Plugin.LogError($"PissVisuals apply failed: {e.Message}");
        }
    }

    /// <summary>Drops every puddle and stream. Used on disconnect and on switch-off.</summary>
    public static void Clear()
    {
        foreach (var go in _puddles.Values)
            if (go != null) Object.Destroy(go);
        _puddles.Clear();

        foreach (var go in _streams.Values)
            StopStream(go);
        _streams.Clear();
    }

    /// <summary>
    /// Plugin disable: destroy puddles and streams outright (no two-second tail, the
    /// aimer component type is ours) and the two runtime materials. The droplet mesh is
    /// Unity's built-in sphere, so it is only dropped, never destroyed.
    /// </summary>
    public static void Teardown()
    {
        foreach (var go in _puddles.Values)
            if (go != null) Object.Destroy(go);
        _puddles.Clear();

        foreach (var go in _streams.Values)
            if (go != null) Object.Destroy(go);
        _streams.Clear();

        // Streams already stopped by Clear() were unparented with a delayed destroy;
        // find those too.
        foreach (var particles in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (particles != null && particles.gameObject.name.StartsWith("PissStream_")) Object.Destroy(particles.gameObject);

        if (_puddleMaterial != null) Object.Destroy(_puddleMaterial);
        _puddleMaterial = null;
        if (_dropletMaterial != null) Object.Destroy(_dropletMaterial);
        _dropletMaterial = null;
        _dropletMesh = null;
    }

    // ----------------------------------------------------------------- puddles

    private static void SyncPuddles(PuddlePayload[] puddles)
    {
        // Reconcile rather than rebuild: the state arrives five times a second, and
        // destroying and re-instantiating every disc at that rate would flicker.
        var seen = new HashSet<int>();

        foreach (var puddle in puddles)
        {
            if (puddle == null) continue;

            seen.Add(puddle.id);

            if (!_puddles.TryGetValue(puddle.id, out var go) || go == null)
            {
                go = CreatePuddle();
                if (go == null) return;

                _puddles[puddle.id] = go;
            }

            go.transform.position = new Vector3(puddle.x, puddle.y + PuddleHeight, puddle.z);
            go.transform.localScale = new Vector3(puddle.radius * 2f, PuddleThickness, puddle.radius * 2f);
        }

        // Anything the server stopped mentioning has dried up.
        var stale = new List<int>();
        foreach (var id in _puddles.Keys)
            if (!seen.Contains(id)) stale.Add(id);

        foreach (var id in stale)
        {
            if (_puddles[id] != null) Object.Destroy(_puddles[id]);
            _puddles.Remove(id);
        }
    }

    private static GameObject CreatePuddle()
    {
        try
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "PissPuddle";

            // CreatePrimitive ships a CapsuleCollider. The puddle is decoration only --
            // every physical consequence of it is applied server-side -- and a collider
            // sitting on the ice would trip skaters for real.
            foreach (var collider in go.GetComponentsInChildren<Collider>())
                Object.Destroy(collider);

            var renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = PuddleMaterial();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }

            return go;
        }
        catch (Exception e)
        {
            Plugin.LogError($"PissVisuals could not create a puddle: {e.Message}");
            return null;
        }
    }

    // ----------------------------------------------------------------- streams

    private static void SyncStreams(ulong[] streaming)
    {
        var seen = new HashSet<ulong>(streaming);

        foreach (var clientId in streaming)
        {
            if (_streams.TryGetValue(clientId, out var existing) && existing != null) continue;

            var go = CreateStream(clientId);
            if (go != null) _streams[clientId] = go;
        }

        var stale = new List<ulong>();
        foreach (var clientId in _streams.Keys)
            if (!seen.Contains(clientId)) stale.Add(clientId);

        foreach (var clientId in stale)
        {
            StopStream(_streams[clientId]);
            _streams.Remove(clientId);
        }
    }

    private static GameObject CreateStream(ulong clientId)
    {
        try
        {
            var player = PlayerRegistry.GetPlayerByClientId(clientId);
            var body = player?.PlayerBody;
            if (body == null) return null;

            var go = new GameObject($"PissStream_{clientId}");

            // Parented to the body, so skating, turning and falling over all carry the
            // stream along without a frame update here.
            go.transform.SetParent(body.transform, false);

            // These two offsets and the launch speed in ConfigureStream are mirrored by
            // StreamLaunchHeight / StreamForwardOffset / StreamSpeed in the server's
            // Pissing, which solves the same arc to decide where the puddle goes. Change
            // one side and the stream will visibly miss its own puddle.
            go.transform.localPosition = new Vector3(0f, 0.55f, 0.2f);

            var particles = go.AddComponent<ParticleSystem>();
            ConfigureStream(particles);

            // Aim follows the look bind, so the pitch has to be re-applied every frame
            // rather than baked into the local rotation at spawn.
            var aimer = go.AddComponent<PissStreamAimer>();
            aimer.Player = player;
            aimer.ApplyAim();

            return go;
        }
        catch (Exception e)
        {
            Plugin.LogError($"PissVisuals could not create a stream: {e.Message}");
            return null;
        }
    }

    private static void ConfigureStream(ParticleSystem particles)
    {
        var main = particles.main;

        // A ceiling, not the flight time: droplets die when they hit a floor (collision
        // module below), which on the ice is about 0.43s but off the hub's mezzanine is
        // over a second. Kept inside StopStream's two-second teardown.
        main.startLifetime = 1.8f;
        main.startSpeed = 5f;

        // Small droplets: at 0.05 the stream read as a thick rope of yellow spheres.
        // Thinner reads as liquid, and the emission rate below is what keeps it
        // continuous rather than the size of each droplet.
        main.startSize = 0.028f;
        main.startColor = DropletColor;
        main.gravityModifier = 1f;
        main.maxParticles = 200;

        // World space: the droplets must keep the arc they were launched on. Parented to
        // a turning player in local space they would swing round with the body, which
        // looks like a garden sprinkler.
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.playOnAwake = true;

        var emission = particles.emission;

        // Raised as the droplets got smaller: the stream has to stay unbroken along a
        // 2m arc, and that is a function of rate times size, not of either alone.
        emission.rateOverTime = 170f;

        var shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;

        // Nearly a line rather than a cone. The spread is what made it look like a spray
        // rather than a stream.
        shape.angle = 1.2f;
        shape.radius = 0.006f;

        // Droplets end on whatever floor they reach rather than on a fixed flight time,
        // so the stream lands on the hub's upper floors and stairs as well as the ice.
        // Ice and Boards only: the emitter sits inside the player's own body, and pucks
        // and other skaters are not something it should splash off.
        var collision = particles.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.collidesWith = LayerMask.GetMask("Ice", "Boards");
        collision.quality = ParticleSystemCollisionQuality.High;
        collision.lifetimeLoss = 1f;
        collision.bounce = 0f;

        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        if (renderer == null) return;

        renderer.shadowCastingMode = ShadowCastingMode.Off;

        // Mesh droplets rather than billboards: without a particle texture a billboard
        // renders as a flat white square, which reads as a bug rather than as a stream.
        var mesh = DropletMesh();
        if (mesh != null)
        {
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = mesh;
        }

        renderer.sharedMaterial = DropletMaterial();
    }

    /// <summary>
    /// Follows the player's look pitch, so the stream goes where they are aiming.
    ///
    /// Because the particle system simulates in world space, re-aiming only changes
    /// droplets emitted from now on -- the ones already in the air keep their arc, and
    /// the stream sweeps rather than teleporting.
    /// </summary>
    private sealed class PissStreamAimer : MonoBehaviour
    {
        public Player Player;

        private void LateUpdate() => ApplyAim();

        public void ApplyAim()
        {
            try
            {
                Vector2 aim = Aim();

                // Euler x is positive downward, so a positive elevation is a negative
                // pitch. The yaw is local, so it turns against the body the emitter is
                // parented to. Kept in step with Pissing.StreamAimFor on the server.
                transform.localRotation = Quaternion.Euler(-aim.x, aim.y, 0f);
            }
            catch
            {
                // A player mid-despawn must not spam the log every frame.
            }
        }

        /// <summary>x is elevation above horizontal, y is yaw off the body's facing.</summary>
        private Vector2 Aim()
        {
            var input = Player?.PlayerInput;
            if (input == null) return new Vector2(ElevationBias, 0f);

            // Your own look comes from the unreplicated client value so it tracks the mouse
            // with no round trip. Since b1676 the server only relays other players' look
            // angle while they hold Look or Track, and clients keep the last one after
            // release, so outside those binds use the resting angle the owner's look
            // settles back to.
            Vector2 look;
            if (Player.IsLocalPlayer)
                look = input.LookAngleInput.ClientValue;
            else if (input.LookInput.ServerValue || input.TrackInput.ServerValue)
                look = input.LookAngleInput.ServerValue;
            else
                look = new Vector2(input.InitialLookAngle, 0f);

            return new Vector2(
                Mathf.Clamp(-look.x + ElevationBias, MinElevation, MaxElevation),
                Mathf.Clamp(look.y, -MaxYaw, MaxYaw));
        }
    }

    /// <summary>Mirrors Pissing.StreamElevationBias on the server.</summary>
    private const float ElevationBias = 8f;

    /// <summary>Mirrors Pissing.MinStreamElevation / MaxStreamElevation on the server.</summary>
    private const float MinElevation = -40f;

    private const float MaxElevation = 35f;

    /// <summary>Mirrors Pissing.MaxStreamYaw on the server.</summary>
    private const float MaxYaw = 90f;

    /// <summary>
    /// Stops emitting and lets the droplets already in the air finish their arc, then
    /// tears the object down. Destroying it outright would make the stream vanish in
    /// mid-air the instant the key came up.
    /// </summary>
    private static void StopStream(GameObject go)
    {
        if (go == null) return;

        try
        {
            var particles = go.GetComponent<ParticleSystem>();
            if (particles != null) particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            // The aimer is about to lose the body it reads from, and the trailing
            // droplets are in world space and no longer care where the emitter points.
            var aimer = go.GetComponent<PissStreamAimer>();
            if (aimer != null) Object.Destroy(aimer);

            // Unparented first: the body can despawn before the droplets land, and a
            // destroyed parent would take them with it.
            go.transform.SetParent(null, true);
            Object.Destroy(go, 2f);
        }
        catch (Exception e)
        {
            Plugin.LogError($"PissVisuals could not stop a stream: {e.Message}");
        }
    }

    // --------------------------------------------------------------- materials

    private static Material PuddleMaterial()
    {
        if (_puddleMaterial != null) return _puddleMaterial;

        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        _puddleMaterial = new Material(shader);

        MakeTransparent(_puddleMaterial);
        SetColor(_puddleMaterial, PuddleColor);

        // Wet, not matte. Smoothness is the only thing separating a puddle from a
        // painted circle at a glance.
        if (_puddleMaterial.HasProperty("_Smoothness")) _puddleMaterial.SetFloat("_Smoothness", 0.9f);
        if (_puddleMaterial.HasProperty("_Glossiness")) _puddleMaterial.SetFloat("_Glossiness", 0.9f);

        return _puddleMaterial;
    }

    private static Material DropletMaterial()
    {
        if (_dropletMaterial != null) return _dropletMaterial;

        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        _dropletMaterial = new Material(shader);
        SetColor(_dropletMaterial, DropletColor);

        return _dropletMaterial;
    }

    /// <summary>
    /// Flips a URP/Lit material over to alpha-blended transparency. URP keys this off
    /// shader keywords and blend factors rather than off the color's alpha, so setting
    /// a translucent color alone leaves the surface stubbornly opaque.
    /// </summary>
    private static void MakeTransparent(Material material)
    {
        try
        {
            material.SetOverrideTag("RenderType", "Transparent");

            if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
            if (material.HasProperty("_Blend")) material.SetFloat("_Blend", 0f);
            if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);

            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }
        catch (Exception e)
        {
            // An opaque puddle is still a puddle; this must not stop it spawning.
            Plugin.LogError($"PissVisuals transparency setup failed: {e.Message}");
        }
    }

    private static void SetColor(Material material, Color color)
    {
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
    }

    /// <summary>
    /// A sphere mesh, borrowed from a throwaway primitive. Unity has no public handle
    /// on the built-in meshes, and instantiating one is the documented way to get it.
    /// </summary>
    private static Mesh DropletMesh()
    {
        if (_dropletMesh != null) return _dropletMesh;

        try
        {
            var temp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _dropletMesh = temp.GetComponent<MeshFilter>()?.sharedMesh;
            Object.Destroy(temp);
        }
        catch (Exception e)
        {
            Plugin.LogError($"PissVisuals could not borrow a sphere mesh: {e.Message}");
        }

        return _dropletMesh;
    }
}
