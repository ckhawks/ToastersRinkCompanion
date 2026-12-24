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
/// floating over them, brighter the closer you are. Within HintRange of the nearest one a faint label
/// floats over it with the player's own keys: [look] + [use] SIT, saying both steps. Holding look, it
/// brightens and drops to [use] SIT until the aim lands, when the game's own prompt takes over.
/// </summary>
public static class HubPrompts
{
    private const float MarkerRange = 7f;
    private const float HintRange = 2.6f;
    private const int MaxMarkers = 10;
    /// <summary>How far over a point its label floats, in metres.</summary>
    private const float LabelLift = 0.45f;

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

    public class PromptRunner : MonoBehaviour
    {
        private readonly List<SpriteRenderer> _markers = new();
        private Sprite _sprite;
        private VisualElement _hint;
        private VisualElement _hintPanel;
        private HudKeys.Keycap _lookKey;
        private Label _plus;
        private HudKeys.Keycap _useKey;
        private Label _verb;
        private float _nextBind;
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
                Hide();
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
                m.color = new Color(1f, 1f, 1f, 0.25f + 0.6f * a);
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
                Hide();
                return;
            }
            Show(nearest, looking, player.PlayerCamera.UnityCamera);
        }

        private void Hide()
        {
            if (_hint != null) _hint.style.display = DisplayStyle.None;
            if (ModInputCapture.IsHeld)
                foreach (var m in _markers) m.enabled = false;
        }

        /// <summary>The label over p: faint with both keys, or bright with just the use key while looking.</summary>
        private void Show(Point p, bool looking, Camera camera)
        {
            var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
            if (ui == null || ui.panel == null || camera == null) return;
            Vector3 world = p.Anchor.position + p.Offset + Vector3.up * LabelLift;
            Vector3 screen = camera.WorldToScreenPoint(world);
            if (screen.z <= 0f)
            {
                Hide();
                return;
            }

            BuildHint(ui);
            if (Time.unscaledTime >= _nextBind)
            {
                _nextBind = Time.unscaledTime + 1f;
                _lookKey.Bind(InputManager.LookAction, "RMB");
                _useKey.Bind(InputManager.UseAction, "E");
            }

            Vector2 at = RuntimePanelUtils.ScreenToPanel(ui.panel, new Vector2(screen.x, Screen.height - screen.y));
            _hint.style.left = at.x;
            _hint.style.top = at.y;
            _verb.text = p.Verb.ToUpperInvariant();
            var bothKeys = looking ? DisplayStyle.None : DisplayStyle.Flex;
            _lookKey.Root.style.display = bothKeys;
            _plus.style.display = bothKeys;
            _hintPanel.style.backgroundColor = new Color(0f, 0f, 0f, looking ? 0.6f : 0.4f);
            _hint.style.opacity = looking ? 1f : 0.85f;
            _hint.style.display = DisplayStyle.Flex;
        }

        private void BuildHint(VisualElement ui)
        {
            if (_hint == null)
            {
                _hint = new VisualElement { name = "TRC_HubPrompt", pickingMode = PickingMode.Ignore };
                _hint.style.position = Position.Absolute;
                _hint.style.alignItems = Align.Center;
                _hint.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));

                _hintPanel = HudKeys.Panel();
                _lookKey = new HudKeys.Keycap(22);
                _hintPanel.Add(_lookKey.Root);
                _plus = HudKeys.Text("+", 13);
                _plus.style.opacity = 0.7f;
                _plus.style.marginLeft = 5;
                _plus.style.marginRight = 5;
                _hintPanel.Add(_plus);
                _useKey = new HudKeys.Keycap(22);
                _hintPanel.Add(_useKey.Root);
                _hintPanel.Add(HudKeys.Gap(8));
                _verb = HudKeys.Text("", 15);
                _hintPanel.Add(_verb);
                _hint.Add(_hintPanel);

                var stem = new VisualElement { pickingMode = PickingMode.Ignore };
                stem.style.width = 2;
                stem.style.height = 14;
                stem.style.backgroundColor = new Color(1f, 1f, 1f, 0.45f);
                _hint.Add(stem);
            }
            if (_hint.parent == null) ui.Add(_hint);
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
            // 256 px with mipmaps: sharp up close, no shimmer far away.
            const int n = 256;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = x - n / 2f + 0.5f;
                    float dy = y - n / 2f + 0.5f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy) / (n / 2f);
                    // Edges one texel wide, so the shapes stay crisp at this size.
                    float texel = 1f / (n / 2f);
                    float ring = Mathf.Clamp01((0.075f - Mathf.Abs(r - 0.8f)) / texel + 0.5f);
                    float dot = Mathf.Clamp01((0.28f - r) / texel + 0.5f);
                    float a = Mathf.Max(ring, dot);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        }
    }
}
