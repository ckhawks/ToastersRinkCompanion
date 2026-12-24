using System;
using System.Collections.Generic;
using System.Linq;
using ToastersRinkCompanion.compat;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Hints for the hub's use-prompt things (seats, card tables, the fishing water), which otherwise only
/// show themselves once you hold free look and aim right at them.
///
/// Each thing registers a point and a verb. Within MarkerRange the nearest few get a small marker
/// floating over them, brighter the closer you are. Within HintRange of the nearest one a line at the
/// bottom of the screen names the player's own keys: "Hold Right Mouse and aim, then press E to sit".
/// While free look is held and the game's own prompt has a target, the line goes (the game shows its
/// own prompt there).
/// </summary>
public static class HubPrompts
{
    private const float MarkerRange = 7f;
    private const float HintRange = 2.6f;
    private const int MaxMarkers = 10;

    private class Point
    {
        public Transform Anchor;
        public Vector3 Offset;
        public string Verb;
        public bool Marker;
    }

    private static readonly List<Point> _points = new();
    private static PromptRunner _runner;

    /// <summary>
    /// A use-prompt thing at anchor + offset (world metres). verb finishes "press E to ...". marker false
    /// gives only the screen line (for things with many points close together, like benches).
    /// </summary>
    public static void Add(Transform anchor, Vector3 offset, string verb, bool marker = true)
    {
        if (anchor == null) return;
        _points.Add(new Point { Anchor = anchor, Offset = offset, Verb = verb, Marker = marker });
        if (_runner == null)
        {
            _runner = new GameObject("HubPromptsRunner").AddComponent<PromptRunner>();
            UnityEngine.Object.DontDestroyOnLoad(_runner.gameObject);
        }
    }

    /// <summary>Forgets every point whose anchor is under root (or all of them with no root).</summary>
    public static void Clear(Transform root = null)
    {
        if (root == null) _points.Clear();
        else _points.RemoveAll(p => p.Anchor == null || p.Anchor.IsChildOf(root));
        if (_points.Count == 0 && _runner != null)
        {
            UnityEngine.Object.Destroy(_runner.gameObject);
            _runner = null;
        }
    }

    private static string KeyName(UnityEngine.InputSystem.InputAction action, string fallback)
    {
        try
        {
            string s = action?.GetBindingDisplayString();
            return string.IsNullOrEmpty(s) ? fallback : s;
        }
        catch
        {
            return fallback;
        }
    }

    public class PromptRunner : MonoBehaviour
    {
        private readonly List<SpriteRenderer> _markers = new();
        private Sprite _sprite;
        private Label _hint;
        private float _nextPick;
        private readonly List<Point> _shown = new();

        private void Update()
        {
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                Plugin.LogError($"Hub prompts threw: {e}");
                enabled = false;
            }
        }

        private void OnDestroy()
        {
            foreach (var m in _markers)
                if (m != null) Destroy(m.gameObject);
            _hint?.RemoveFromHierarchy();
        }

        private void Tick()
        {
            var player = PlayerRegistry.LocalPlayer;
            var cam = player != null && player.PlayerCamera != null ? player.PlayerCamera.transform : null;
            if (player == null || player.PlayerBody == null || cam == null || ModInputCapture.IsHeld)
            {
                Show(null, null);
                return;
            }
            Vector3 me = player.PlayerBody.transform.position;

            if (Time.unscaledTime >= _nextPick)
            {
                _nextPick = Time.unscaledTime + 0.2f;
                _shown.Clear();
                _shown.AddRange(_points
                    .Where(p => p.Anchor != null && p.Marker && p.Anchor.gameObject.activeInHierarchy)
                    .Select(p => (p, d: (p.Anchor.position + p.Offset - me).sqrMagnitude))
                    .Where(x => x.d < MarkerRange * MarkerRange)
                    .OrderBy(x => x.d)
                    .Take(MaxMarkers)
                    .Select(x => x.p));
            }

            EnsureMarkers();
            float t = Time.unscaledTime;
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                if (i >= _shown.Count || _shown[i].Anchor == null)
                {
                    m.enabled = false;
                    continue;
                }
                Vector3 at = _shown[i].Anchor.position + _shown[i].Offset;
                float dist = Vector3.Distance(at, me);
                m.enabled = true;
                m.transform.position = at + Vector3.up * (0.05f * Mathf.Sin(t * 2.4f + i));
                m.transform.rotation = Quaternion.LookRotation(m.transform.position - cam.position, Vector3.up);
                float a = Mathf.Clamp01((MarkerRange - dist) / (MarkerRange - HintRange));
                m.color = new Color(1f, 0.82f, 0.45f, 0.25f + 0.6f * a);
                m.transform.localScale = Vector3.one * Mathf.Lerp(0.16f, 0.24f, a);
            }

            // The screen line: the nearest point (markers or not) within reach.
            Point nearest = null;
            float best = HintRange * HintRange;
            foreach (var p in _points)
            {
                if (p.Anchor == null || !p.Anchor.gameObject.activeInHierarchy) continue;
                float d = (p.Anchor.position + p.Offset - me).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    nearest = p;
                }
            }
            bool looking = InputManager.LookAction != null && InputManager.LookAction.IsPressed();
            if (nearest == null || (looking && GlobalStateManager.InteractionTarget.HasInteractable))
            {
                Show(null, null);
                return;
            }
            string look = KeyName(InputManager.LookAction, "Right Mouse");
            string use = KeyName(InputManager.UseAction, "E");
            Show(looking ? $"Aim at it, then press <b>{use}</b> to {nearest.Verb}" : $"Hold <b>{look}</b> and aim, then press <b>{use}</b> to {nearest.Verb}", nearest);
        }

        private void Show(string text, Point p)
        {
            if (text == null)
            {
                if (_hint != null) _hint.style.display = DisplayStyle.None;
                if (p == null && ModInputCapture.IsHeld)
                    foreach (var m in _markers) m.enabled = false;
                return;
            }
            var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
            if (ui == null) return;
            if (_hint == null)
            {
                _hint = new Label { name = "TRC_HubPrompt", pickingMode = PickingMode.Ignore, enableRichText = true };
                _hint.style.position = Position.Absolute;
                _hint.style.bottom = 150;
                _hint.style.left = 0;
                _hint.style.right = 0;
                _hint.style.unityTextAlign = TextAnchor.MiddleCenter;
                _hint.style.fontSize = 18;
                _hint.style.color = new Color(1f, 1f, 1f, 0.92f);
                _hint.style.textShadow = new TextShadow { offset = new Vector2(1f, 1f), blurRadius = 2f, color = new Color(0f, 0f, 0f, 0.8f) };
            }
            if (_hint.parent == null) ui.Add(_hint);
            _hint.text = text;
            _hint.style.display = DisplayStyle.Flex;
        }

        private void EnsureMarkers()
        {
            if (_markers.Count > 0) return;
            _sprite = MakeSprite();
            for (int i = 0; i < MaxMarkers; i++)
            {
                var go = new GameObject("HubPromptMarker");
                go.transform.SetParent(transform, false);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = _sprite;
                sr.enabled = false;
                _markers.Add(sr);
            }
        }

        /// <summary>A soft ring with a dot in it, drawn once: "something to use here".</summary>
        private static Sprite MakeSprite()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = x - n / 2f + 0.5f;
                    float dy = y - n / 2f + 0.5f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy) / (n / 2f);
                    float ring = Mathf.Clamp01(1f - Mathf.Abs(r - 0.78f) / 0.09f);
                    float dot = Mathf.Clamp01((0.3f - r) / 0.06f);
                    float a = Mathf.Max(ring, dot);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        }
    }
}
