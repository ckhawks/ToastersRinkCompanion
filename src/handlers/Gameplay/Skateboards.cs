using System.Collections.Generic;
using HarmonyLib;
using ToastersRinkCompanion.collectibles;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Suite's Skateboards modifier (skateboards) puts everyone on a board. The server only turns how they
/// move; this draws the collectible skateboard under each skater, pointed the way they travel, tilted
/// into their turns and flat on whatever they ride over. The skater is lifted onto the deck.
/// </summary>
public class Skateboards : MonoBehaviour
{
    private const string Model = "Skateboard";
    // Long enough to reach from foot to foot of a Puck skater, whose feet are about a metre apart.
    private const float BoardLength = 1.75f;
    // Below this speed the board keeps the heading it had.
    private const float SteerFromSpeed = 0.6f;
    // How fast the board swings round to the way the skater travels, per second.
    private const float TurnSpeed = 9f;
    private const float VelocitySmoothing = 12f;
    // Degrees of tilt per metre per second squared of sideways pull, and the most it tilts.
    private const float LeanPerPull = 1.6f;
    // Past about 18 degrees the deck's edge would sink into the wheels.
    private const float MaxLean = 14f;
    private const float LeanSmoothing = 8f;
    // Where Hover looks for the ground: from this far above the body, down this far.
    private const float GroundProbeFrom = 1f;
    private const float GroundProbeLength = 1.6f;
    // With nothing below, the board stays this far under the body, at the skater's feet.
    private const float FeetBelowBody = 0.2f;
    private const float HeightSmoothing = 20f;
    // The deck's underside, as a share of the board's height: everything above it tilts, the trucks
    // and wheels below it stay on the ground.
    private const float DeckFrom = 0.66f;
    private const string DeckPivot = "Deck";

    private static readonly AccessTools.FieldRef<Hover, LayerMask> GroundMaskRef =
        AccessTools.FieldRefAccess<Hover, LayerMask>("raycastLayerMask");

    private class Board
    {
        public GameObject Root;
        public Transform Mesh;
        public Transform Deck;
        public Vector3 LastPosition;
        public Vector3 Velocity;
        public float Yaw;
        public float Lean;
        public float Height;
        public Vector3 Normal = Vector3.up;
    }

    private static Skateboards _runner;

    private readonly Dictionary<PlayerBody, Board> _boards = new();
    private readonly List<PlayerBody> _gone = new();
    private GameObject _template;
    private float _deckHeight;
    private bool _templateFailed;

    public static void SetEnabled(bool enabled)
    {
        if (enabled == (_runner != null)) return;
        if (enabled)
        {
            _runner = new GameObject("Skateboards").AddComponent<Skateboards>();
            return;
        }
        Object.Destroy(_runner.gameObject);
        _runner = null;
    }

    private void LateUpdate()
    {
        if (_template == null && !_templateFailed) BuildTemplate();
        if (_template == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        foreach (Player player in PlayerRegistry.GetPlayers(false))
        {
            PlayerBody body = player != null ? player.PlayerBody : null;
            if (body == null || body.PlayerMesh == null) continue;
            if (!_boards.TryGetValue(body, out Board board))
            {
                board = Add(body);
                _boards.Add(body, board);
            }
            Ride(body, board, dt);
        }

        _gone.Clear();
        foreach (var pair in _boards)
            if (pair.Key == null || pair.Key.Player == null || !pair.Key.isActiveAndEnabled) _gone.Add(pair.Key);
        foreach (PlayerBody body in _gone)
        {
            Remove(body, _boards[body]);
            _boards.Remove(body);
        }
    }

    private Board Add(PlayerBody body)
    {
        var board = new Board
        {
            Root = Instantiate(_template, transform),
            LastPosition = body.transform.position,
            // A skater stands across the board.
            Yaw = body.transform.eulerAngles.y + 90f,
            Height = body.transform.position.y - FeetBelowBody,
        };
        board.Root.name = "Skateboard " + body.Player.OwnerClientId;
        board.Root.SetActive(true);
        board.Deck = board.Root.transform.Find(DeckPivot);
        Transform mesh = body.PlayerMesh.transform;
        mesh.localPosition += Vector3.up * _deckHeight;
        board.Mesh = mesh;
        return board;
    }

    private void Remove(PlayerBody body, Board board)
    {
        if (board.Root != null) Destroy(board.Root);
        if (board.Mesh != null) board.Mesh.localPosition -= Vector3.up * _deckHeight;
    }

    private void Ride(PlayerBody body, Board board, float dt)
    {
        Vector3 position = body.transform.position;
        Vector3 step = (position - board.LastPosition) / dt;
        board.LastPosition = position;
        // A teleport or respawn is not a speed.
        if (step.sqrMagnitude > 40f * 40f) step = board.Velocity;
        board.Velocity = Vector3.Lerp(board.Velocity, step, 1f - Mathf.Exp(-VelocitySmoothing * dt));

        Vector3 flat = new Vector3(board.Velocity.x, 0f, board.Velocity.z);
        float speed = flat.magnitude;
        float turnRate = 0f;
        bool backwards = false;
        if (speed > SteerFromSpeed)
        {
            float travel = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            // A board has two ends: rolling backwards it stays put rather than spinning round.
            backwards = Mathf.Abs(Mathf.DeltaAngle(board.Yaw, travel)) > 90f;
            if (backwards) travel += 180f;
            float yaw = Mathf.LerpAngle(board.Yaw, travel, 1f - Mathf.Exp(-TurnSpeed * dt));
            turnRate = Mathf.DeltaAngle(board.Yaw, yaw) / dt;
            board.Yaw = yaw;
        }

        // Pull toward the inside of the turn is speed times how fast it turns; the deck tips that way.
        float pull = speed * turnRate * Mathf.Deg2Rad;
        // Rolling tail first, the board's right is the skater's left.
        float lean = Mathf.Clamp((backwards ? pull : -pull) * LeanPerPull, -MaxLean, MaxLean);
        board.Lean = Mathf.Lerp(board.Lean, lean, 1f - Mathf.Exp(-LeanSmoothing * dt));

        float height = position.y - FeetBelowBody;
        Vector3 normal = Vector3.up;
        LayerMask mask = body.Hover != null ? GroundMaskRef(body.Hover) : (LayerMask)~0;
        if (Physics.Raycast(position + Vector3.up * GroundProbeFrom, Vector3.down, out RaycastHit hit,
                GroundProbeLength, mask, QueryTriggerInteraction.Ignore)
            && hit.point.y > height - 0.5f)
        {
            height = hit.point.y;
            normal = hit.normal;
        }
        float blend = 1f - Mathf.Exp(-HeightSmoothing * dt);
        board.Height = Mathf.Lerp(board.Height, height, blend);
        board.Normal = Vector3.Slerp(board.Normal, normal, blend);

        Transform root = board.Root.transform;
        root.position = new Vector3(position.x, board.Height, position.z);
        root.rotation = Quaternion.FromToRotation(Vector3.up, board.Normal)
                        * Quaternion.Euler(0f, board.Yaw, 0f);
        Quaternion tilt = Quaternion.Euler(0f, 0f, board.Lean);
        if (board.Deck != null) board.Deck.localRotation = tilt;
        else root.rotation *= tilt;
    }

    /// <summary>
    /// The collectible model, turned so its length runs along +Z, scaled to a board's length and
    /// standing with its wheels on the root's origin. Kept hidden and copied for each skater.
    /// </summary>
    private void BuildTemplate()
    {
        GameObject prefab = CollectiblePrefabs.LoadPrefab(Model);
        if (prefab == null)
        {
            _templateFailed = true;
            Plugin.LogError("Skateboards: no skateboard model in the collectibles bundle");
            return;
        }

        _template = new GameObject("Skateboard Template");
        _template.SetActive(false);
        _template.transform.SetParent(transform, false);
        GameObject model = Instantiate(prefab, _template.transform);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;

        foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material material in renderer.materials) CollectibleMaterials.Prepare(material);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }
        // Now, not at the end of the frame: the first boards are copied this frame.
        foreach (Collider collider in model.GetComponentsInChildren<Collider>(true)) DestroyImmediate(collider);

        // The bundle's model was exported standing on end and rolled about its length, so it is turned
        // by its own shape: the way its points spread most is its length, least is its thickness. The
        // wheels hold most of its points, so the deck is on the side away from where they bunch up.
        List<Vector3> points = Points(model.transform, _template.transform);
        Vector3 mean = Vector3.zero;
        foreach (Vector3 point in points) mean += point;
        mean /= Mathf.Max(points.Count, 1);
        PrincipalAxes(points, mean, out Vector3 length, out Vector3 thickness);
        float low = float.MaxValue;
        float high = float.MinValue;
        foreach (Vector3 point in points)
        {
            float along = Vector3.Dot(point, thickness);
            low = Mathf.Min(low, along);
            high = Mathf.Max(high, along);
        }
        if (Vector3.Dot(mean, thickness) > (low + high) * 0.5f) thickness = -thickness;
        model.transform.localRotation = Quaternion.Inverse(Quaternion.LookRotation(length, thickness));

        Bounds bounds;
        bounds = Enclose(Points(model.transform, _template.transform));
        model.transform.localScale = Vector3.one * (BoardLength / Mathf.Max(bounds.size.z, 0.001f));
        bounds = Enclose(Points(model.transform, _template.transform));
        model.transform.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
        _deckHeight = bounds.size.y;
        SplitDeck(model, _deckHeight * DeckFrom);
    }

    /// <summary>
    /// Cuts the model in two at the deck's underside: the deck goes on a pivot along the board's length
    /// so it can tilt over trucks and wheels that stay on the ground, like a real board. If the mesh
    /// can't be read the whole board tilts instead.
    /// </summary>
    private void SplitDeck(GameObject model, float cut)
    {
        MeshFilter filter = model.GetComponentInChildren<MeshFilter>(true);
        if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable) return;
        Mesh source = filter.sharedMesh;
        Matrix4x4 toSpace = _template.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
        Vector3[] vertices = source.vertices;
        var heights = new float[vertices.Length];
        for (int i = 0; i < vertices.Length; i++) heights[i] = toSpace.MultiplyPoint3x4(vertices[i]).y;

        Mesh deck = Instantiate(source);
        Mesh chassis = Instantiate(source);
        var deckTriangles = new List<int>();
        var chassisTriangles = new List<int>();
        for (int sub = 0; sub < source.subMeshCount; sub++)
        {
            deckTriangles.Clear();
            chassisTriangles.Clear();
            int[] triangles = source.GetTriangles(sub);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                float middle = (heights[triangles[t]] + heights[triangles[t + 1]] + heights[triangles[t + 2]]) / 3f;
                List<int> part = middle > cut ? deckTriangles : chassisTriangles;
                part.Add(triangles[t]);
                part.Add(triangles[t + 1]);
                part.Add(triangles[t + 2]);
            }
            deck.SetTriangles(deckTriangles, sub);
            chassis.SetTriangles(chassisTriangles, sub);
        }
        deck.RecalculateBounds();
        chassis.RecalculateBounds();
        filter.sharedMesh = chassis;

        var pivot = new GameObject(DeckPivot).transform;
        pivot.SetParent(_template.transform, false);
        pivot.localPosition = Vector3.up * cut;
        GameObject top = Instantiate(model, pivot, true);
        top.GetComponentInChildren<MeshFilter>(true).sharedMesh = deck;
    }

    /// <summary>
    /// The meshes' points in the template's space, so it works while the template is hidden: every
    /// vertex if the mesh can be read, else the corners of its box.
    /// </summary>
    private static List<Vector3> Points(Transform model, Transform space)
    {
        var points = new List<Vector3>();
        foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null) continue;
            Matrix4x4 toSpace = space.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            if (mesh.isReadable)
            {
                foreach (Vector3 vertex in mesh.vertices) points.Add(toSpace.MultiplyPoint3x4(vertex));
                continue;
            }
            Bounds local = mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                points.Add(toSpace.MultiplyPoint3x4(corner));
            }
        }
        return points;
    }

    private static Bounds Enclose(List<Vector3> points)
    {
        if (points.Count == 0) return new Bounds(Vector3.zero, Vector3.one);
        var bounds = new Bounds(points[0], Vector3.zero);
        foreach (Vector3 point in points) bounds.Encapsulate(point);
        return bounds;
    }

    /// <summary>
    /// The directions the points spread most and least, from their covariance (Jacobi eigenvalues).
    /// </summary>
    private static void PrincipalAxes(List<Vector3> points, Vector3 mean, out Vector3 most, out Vector3 least)
    {
        var c = new float[3, 3];
        foreach (Vector3 point in points)
        {
            Vector3 d = point - mean;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    c[i, j] += d[i] * d[j];
        }

        var v = new float[3, 3] { { 1f, 0f, 0f }, { 0f, 1f, 0f }, { 0f, 0f, 1f } };
        for (int sweep = 0; sweep < 32; sweep++)
        {
            int p = 0;
            int q = 1;
            if (Mathf.Abs(c[0, 2]) > Mathf.Abs(c[p, q])) { p = 0; q = 2; }
            if (Mathf.Abs(c[1, 2]) > Mathf.Abs(c[p, q])) { p = 1; q = 2; }
            if (Mathf.Abs(c[p, q]) < 1e-12f) break;

            float angle = 0.5f * Mathf.Atan2(2f * c[p, q], c[q, q] - c[p, p]);
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);
            for (int k = 0; k < 3; k++)
            {
                float kp = c[k, p];
                float kq = c[k, q];
                c[k, p] = cos * kp - sin * kq;
                c[k, q] = sin * kp + cos * kq;
            }
            for (int k = 0; k < 3; k++)
            {
                float pk = c[p, k];
                float qk = c[q, k];
                c[p, k] = cos * pk - sin * qk;
                c[q, k] = sin * pk + cos * qk;
            }
            for (int k = 0; k < 3; k++)
            {
                float kp = v[k, p];
                float kq = v[k, q];
                v[k, p] = cos * kp - sin * kq;
                v[k, q] = sin * kp + cos * kq;
            }
        }

        int big = 0;
        int small = 0;
        for (int i = 1; i < 3; i++)
        {
            if (c[i, i] > c[big, big]) big = i;
            if (c[i, i] < c[small, small]) small = i;
        }
        most = new Vector3(v[0, big], v[1, big], v[2, big]).normalized;
        least = new Vector3(v[0, small], v[1, small], v[2, small]).normalized;
    }

    private void OnDestroy()
    {
        foreach (var pair in _boards) Remove(pair.Key, pair.Value);
        _boards.Clear();
    }
}
