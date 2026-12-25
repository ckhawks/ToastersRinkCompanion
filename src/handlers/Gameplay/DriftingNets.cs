using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Moves the nets for Suite's Drifting Nets and draws the platforms they ride on. The path is a formula
/// of time (<see cref="NetPath"/>), whose seed is sent once (drifting_nets), so the nets here glide at the
/// client's frame rate. The server sends the start again when its clock slips, or winds back for a replay.
/// The goal frames themselves are swapped by <see cref="FuckGoals"/>, as for any moved goal.
/// </summary>
public class DriftingNets : MonoBehaviour
{
    public const string MessageType = "drifting_nets";

    // Just clear of the ice and its painted lines.
    private const float PlatformHeight = 0.03f;
    private static readonly Color PlatformRed = new(0.45f, 0.12f, 0.14f);
    private static readonly Color PlatformBlue = new(0.12f, 0.22f, 0.45f);
    // Where the server has the red net before it sets off.
    private static Vector3 UsualRed => RinkSize.Plan.GoalAt(-1f);

    [Serializable]
    public class PathPayload
    {
        public bool enabled;
        public double startedAt;
        public int seed;
        public bool chaos;
        public float halfWidth;
        public float behind;
        public float inFront;
    }

    private class Net
    {
        public Goal Goal;
        public PlayerTeam Team;
        public Transform Platform;
    }

    private static DriftingNets _runner;

    private NetPath _path;
    private int _seed;
    private double _startedAt;
    private double _shownStart;
    // A small slip is eased in at this share of time; past the jump it is a replay, and goes at once.
    private const double CatchUp = 0.5;
    private const double Jump = 1.0;
    private Net[] _nets = Array.Empty<Net>();
    private readonly System.Collections.Generic.List<Material> _materials = new();

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<PathPayload>(MessageType, (_, payload) =>
        {
            if (payload.enabled && _runner != null && _runner._seed == payload.seed)
            {
                _runner._startedAt = payload.startedAt;
                return;
            }

            Clear();
            if (!payload.enabled) return;
            _runner = new GameObject("Drifting Nets").AddComponent<DriftingNets>();
            _runner.Begin(payload);
        });
    }

    public static void Clear()
    {
        if (_runner != null) Object.Destroy(_runner.gameObject);
        _runner = null;
    }

    private void Begin(PathPayload path)
    {
        _path = new NetPath(path.seed, path.chaos, RinkSize.Plan.ScaleX(), RinkSize.Plan.ScaleZ());
        _seed = path.seed;
        _startedAt = _shownStart = path.startedAt;
        Goal[] goals = Object.FindObjectsByType<Goal>(FindObjectsSortMode.None);
        _nets = new Net[goals.Length];
        for (int i = 0; i < goals.Length; i++)
        {
            bool red = goals[i].Team == PlayerTeam.Red;
            // Moved and turned as the net is, so the slab sits off its middle: out is the goal's -Z.
            var platform = new GameObject("Platform").transform;
            platform.SetParent(transform, false);
            AddBox(platform, red ? PlatformRed : PlatformBlue,
                new Vector3(0f, PlatformHeight / 2f, (path.behind - path.inFront) / 2f),
                new Vector3(2f * path.halfWidth, PlatformHeight, path.behind + path.inFront));
            _nets[i] = new Net
            {
                Goal = goals[i],
                Team = goals[i].Team,
                Platform = platform,
            };
        }
    }

    private void AddBox(Transform parent, Color color, Vector3 center, Vector3 size)
    {
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(box.GetComponent<Collider>());
        box.transform.SetParent(parent, false);
        box.transform.localPosition = center;
        box.transform.localScale = size;

        var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
        material.SetFloat("_Smoothness", 0.4f);
        _materials.Add(material);
        var renderer = box.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    private void LateUpdate()
    {
        if (_path == null || NetworkManager.Singleton == null) return;

        double slip = _startedAt - _shownStart;
        double step = CatchUp * Time.unscaledDeltaTime;
        _shownStart = Math.Abs(slip) > Jump ? _startedAt : _shownStart + Math.Max(-step, Math.Min(step, slip));

        double seconds = NetworkManager.Singleton.ServerTime.Time - _shownStart;
        foreach (Net net in _nets)
        {
            var (position, yaw) = _path.At(net.Team, seconds, UsualRed);
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            net.Platform.SetPositionAndRotation(position, rotation);
            if (net.Goal != null) net.Goal.transform.SetPositionAndRotation(position, rotation);
        }
    }

    private void OnDestroy()
    {
        foreach (Material material in _materials)
            if (material != null) Object.Destroy(material);
    }
}
