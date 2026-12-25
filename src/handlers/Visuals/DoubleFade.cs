using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Suite's body doubles catch up with a skater who stands still, or cross their mirror image. Without this
/// the player would be looking out from inside another body. Hides a double's body while the camera is in
/// it; the stick stays.
/// </summary>
public class DoubleFade : MonoBehaviour
{
    // Across the ice. The second is a little further, so one on the edge doesn't flicker.
    private const float HideWithin = 1.1f;
    private const float ShowBeyond = 1.4f;
    private const float Height = 3f;

    private static DoubleFade _runner;

    private readonly Dictionary<PlayerBody, Renderer[]> _hidden = new();

    public static void SetEnabled(bool enabled)
    {
        if (enabled == (_runner != null)) return;
        if (enabled)
        {
            _runner = new GameObject("Double Fade").AddComponent<DoubleFade>();
            return;
        }
        Object.Destroy(_runner.gameObject);
        _runner = null;
    }

    private void LateUpdate()
    {
        Camera camera = Camera.main;
        if (camera == null) return;
        Vector3 eye = camera.transform.position;

        foreach (Player player in PlayerRegistry.GetPlayers(false))
        {
            if (player == null || player.PlayerBody == null || !AIGoalieFilter.IsDouble(player)) continue;
            PlayerBody body = player.PlayerBody;
            bool hidden = _hidden.ContainsKey(body);
            Vector3 away = body.transform.position - eye;
            bool inside = Mathf.Abs(away.y) < Height
                          && new Vector2(away.x, away.z).magnitude < (hidden ? ShowBeyond : HideWithin);
            if (inside == hidden) continue;
            if (inside)
            {
                Renderer[] renderers = body.GetComponentsInChildren<Renderer>();
                foreach (Renderer renderer in renderers) renderer.forceRenderingOff = true;
                _hidden.Add(body, renderers);
            }
            else
            {
                Show(_hidden[body]);
                _hidden.Remove(body);
            }
        }
    }

    private void OnDestroy()
    {
        foreach (Renderer[] renderers in _hidden.Values) Show(renderers);
    }

    private static void Show(Renderer[] renderers)
    {
        foreach (Renderer renderer in renderers)
            if (renderer != null) renderer.forceRenderingOff = false;
    }
}
