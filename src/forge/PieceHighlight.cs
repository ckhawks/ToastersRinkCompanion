using System.Collections.Generic;
using UnityEngine;

using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Outlines the piece the local player would pick up.
///
/// Computed entirely client-side. The client knows its own blade position and every piece's
/// interpolated position, so it runs the same nearest-within-radius rule the server uses
/// with no round trip — the outline tracks the stick at frame rate rather than tick rate,
/// and costs no bandwidth.
///
/// It can disagree with the server by a frame, or about a piece someone else grabbed a
/// moment ago, since the client is never told what is held. Both are cosmetic; the server
/// stays the only authority. The rule here does have to stay in step with
/// PieceGrabServer.TryGrabFor though — an outline that lies is worse than none.
///
/// Drawn as an inverted hull: one reused mesh copy, scaled slightly up and rendered with
/// front faces culled, so only the rim past the piece's own silhouette is visible. A true
/// view-dependent fresnel would need a custom shader, and shader source cannot be compiled
/// at runtime in a build — ShaderUtil is editor-only. This is the version that works with
/// nothing but the shaders already shipped.
/// </summary>
public static class PieceHighlight
{
    // Must match PieceGrabServer.
    private const float GrabRadius = 2.5f;
    private const float HoldHeight = 0.45f;

    /// <summary>
    /// How far past the piece the hull sits. Applied in local space, so it inherits the
    /// piece's scale and the rim stays proportional instead of swamping small pieces.
    /// </summary>
    private const float HullExpansion = 1.05f;

    private static readonly Color OutlineColor = Color.white;

    /// <summary>Every piece this client has spawned, registered by the instance handler.</summary>
    private static readonly List<GameObject> clientPieces = new List<GameObject>();

    private static GameObject current;
    private static OutlineHull outline;
    private static PieceHighlightRunner runner;

    public static void Register(GameObject piece) => clientPieces.Add(piece);

    public static void Unregister(GameObject piece)
    {
        if (current == piece) Clear();
        clientPieces.Remove(piece);
    }

    public static void Initialize()
    {
        if (runner != null) return;

        runner = new GameObject("PieceHighlightRunner").AddComponent<PieceHighlightRunner>();
        Object.DontDestroyOnLoad(runner.gameObject);

        outline = new OutlineHull(OutlineColor, HullExpansion);
    }

    public static void Shutdown()
    {
        Clear();
        clientPieces.Clear();

        outline?.Destroy();
        outline = null;

        if (runner == null) return;
        Object.Destroy(runner.gameObject);
        runner = null;
    }

    public static void Tick()
    {
        outline?.Tick();

        // Nothing to point at while carrying: the piece is already in hand, and leaving the
        // outline on makes it read as still selectable.
        if (!ForgeSession.Active || PieceGrabClient.IsGrabbing)
        {
            Clear();
            return;
        }

        GameObject candidate = FindCandidate();
        if (candidate == current) return;

        Clear();
        Apply(candidate);
    }

    private static GameObject FindCandidate()
    {
        var playerManager = PlayerManager.Instance;
        if (playerManager == null) return null;

        Player local = playerManager.GetLocalPlayer();
        if (local == null || local.Stick == null) return null;

        Vector3 holdPoint = local.Stick.BladeHandlePosition + Vector3.up * HoldHeight;

        GameObject nearest = null;
        float nearestDistance = GrabRadius;

        for (int i = clientPieces.Count - 1; i >= 0; i--)
        {
            GameObject piece = clientPieces[i];
            if (piece == null)
            {
                clientPieces.RemoveAt(i);
                continue;
            }

            float distance = Vector3.Distance(piece.transform.position, holdPoint);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = piece;
            }
        }

        return nearest;
    }

    private static void Apply(GameObject piece)
    {
        if (piece == null) return;

        current = piece;
        outline?.Show(piece.transform);
    }

    private static void Clear()
    {
        current = null;
        outline?.Hide();
    }
}

/// <summary>Drives the outline each frame.</summary>
public class PieceHighlightRunner : MonoBehaviour
{
    private void Update() => PieceHighlight.Tick();
}
