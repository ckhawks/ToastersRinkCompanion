using System;
using ToastersRinkCompanion.compat;
using ToastersRinkCompanion.handlers.equipment;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// One small chip at the bottom of the screen for the two free look extras the hub and festival have.
///
/// Held angle (FestivalFreeLook): while the view keeps a tilted pitch, a padlock and VIEW HELD. For the
/// first few seconds of a hold it also shows the look keycap with a 3 badge, the keycap pressing three
/// times now and then, and RESET. Pressing look toward the reset flashes the keycap and counts the badge
/// down, so the triple press teaches itself.
///
/// Zoom (EquipmentZoom): while free-looking with the stick put away, the scroll keycap and SCROLL TO
/// ZOOM, or the level and a segment bar once zoomed.
///
/// A short look press is a tap toward the reset, not free look, so the held chip stays through taps.
/// </summary>
public static class LookHints
{
    private static Runner _runner;

    /// <summary>Starts the chip's runner if it isn't running. Cheap to call every frame.</summary>
    public static void Ensure()
    {
        if (_runner != null) return;
        _runner = new GameObject("TRC_LookHints").AddComponent<Runner>();
        UnityEngine.Object.DontDestroyOnLoad(_runner.gameObject);
    }

    public static void Teardown()
    {
        if (_runner != null) UnityEngine.Object.Destroy(_runner.gameObject);
        _runner = null;
    }

    private enum Mode
    {
        None,
        Held,
        Zoom,
    }

    private class Runner : MonoBehaviour
    {
        private const float ExpandSeconds = 4f;
        /// <summary>Look held longer than this is free look, not a tap toward the reset.</summary>
        private const float TapSeconds = 0.3f;
        /// <summary>Pitch this close to the normal angle doesn't count as held.</summary>
        private const float MinPitchOffset = 2f;
        private const float CollapsedOpacity = 0.5f;
        /// <summary>One loop of the idle keycap animation: three quick presses, then a rest.</summary>
        private const float IdleLoop = 2.4f;
        private const float Height = 26f;
        private const float FontSize = 15f;

        private VisualElement _root;
        private VisualElement _held;
        private VisualElement _heldExtra;
        private HudKeys.Keycap _lookKey;
        private Label _badge;
        private VisualElement _zoom;
        private VisualElement _scrollGlyph;
        private Label _zoomLabel;
        private VisualElement _segments;

        private bool _wasLooking;
        private float _pressTime = -10f;
        private bool _heldShown;
        private float _expandUntil;
        private float _flash;
        private float _extraOpacity;
        private float _nextBind;
        private float _chevronPhase;

        private void Update()
        {
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                Plugin.LogError($"Look hints threw: {e}");
                if (_root != null) _root.style.display = DisplayStyle.None;
                enabled = false;
            }
        }

        private void OnDestroy()
        {
            _root?.RemoveFromHierarchy();
        }

        private void Tick()
        {
            var input = PlayerRegistry.LocalPlayer != null ? PlayerRegistry.LocalPlayer.PlayerInput : null;
            if (input == null || ModInputCapture.IsHeld)
            {
                Show(Mode.None);
                return;
            }

            float now = Time.unscaledTime;
            bool looking = input.LookInput.ClientValue;
            if (looking && !_wasLooking)
            {
                _pressTime = now;
                if (_heldShown)
                {
                    _expandUntil = now + ExpandSeconds;
                    _flash = 1f;
                }
            }
            _wasLooking = looking;
            bool freeLooking = looking && now - _pressTime > TapSeconds;

            if (!MapLighting.Active || freeLooking)
            {
                _heldShown = false;
            }
            else if (!looking)
            {
                float offset = Mathf.Abs(Mathf.DeltaAngle(input.LookAngleInput.ClientValue.x, input.InitialLookAngle));
                bool held = FestivalFreeLook.KeepingPitch && offset > MinPitchOffset;
                if (held && !_heldShown) _expandUntil = now + ExpandSeconds;
                _heldShown = held;
            }

            if (EquipmentZoom.Active && !_heldShown) Show(Mode.Zoom);
            else if (_heldShown) Show(Mode.Held);
            else Show(Mode.None);
        }

        private void Show(Mode mode)
        {
            if (mode == Mode.None)
            {
                if (_root != null) _root.style.display = DisplayStyle.None;
                return;
            }
            if (!Build()) return;
            _root.style.display = DisplayStyle.Flex;

            if (Time.unscaledTime >= _nextBind)
            {
                _nextBind = Time.unscaledTime + 1f;
                _lookKey.Bind(InputManager.LookAction, "RMB");
            }

            _held.style.display = mode == Mode.Held ? DisplayStyle.Flex : DisplayStyle.None;
            _zoom.style.display = mode == Mode.Zoom ? DisplayStyle.Flex : DisplayStyle.None;
            if (mode == Mode.Held) UpdateHeld();
            else UpdateZoom();
        }

        private void UpdateHeld()
        {
            float now = Time.unscaledTime;
            float dt = Time.unscaledDeltaTime;
            bool expanded = now < _expandUntil || FestivalFreeLook.ResetPending;

            _extraOpacity = Mathf.MoveTowards(_extraOpacity, expanded ? 1f : 0f, dt * 4f);
            _heldExtra.style.display = _extraOpacity > 0.01f ? DisplayStyle.Flex : DisplayStyle.None;
            _heldExtra.style.opacity = _extraOpacity;
            _held.style.opacity = Mathf.Lerp(CollapsedOpacity, 1f, _extraOpacity);

            int presses = FestivalFreeLook.PressesTowardReset;
            if (FestivalFreeLook.ResetPending)
            {
                _badge.style.display = DisplayStyle.None;
            }
            else
            {
                _badge.style.display = DisplayStyle.Flex;
                _badge.text = Mathf.Max(1, FestivalFreeLook.ResetPresses - presses).ToString();
            }

            // Live presses flash the keycap; otherwise, while expanded and untouched, it acts out the
            // triple press on a loop.
            _flash = Mathf.MoveTowards(_flash, 0f, dt * 5f);
            float down = _flash;
            if (_flash <= 0f && expanded && now - _pressTime > 1.5f)
            {
                float t = now % IdleLoop;
                bool pressed = t < 0.1f || (t >= 0.3f && t < 0.4f) || (t >= 0.6f && t < 0.7f);
                down = pressed ? 0.7f : 0f;
            }
            _lookKey.Root.style.backgroundColor = new Color(HudKeys.Blue.r, HudKeys.Blue.g, HudKeys.Blue.b, 0.75f * down);
            _lookKey.Root.style.translate = new Translate(0, 2f * down);
        }

        private void UpdateZoom()
        {
            int level = EquipmentZoom.Level;
            if (level == 0)
            {
                _zoomLabel.text = "SCROLL TO ZOOM";
                _segments.style.display = DisplayStyle.None;
            }
            else
            {
                _zoomLabel.text = $"{EquipmentZoom.LevelFactor(level):0}X";
                _segments.style.display = DisplayStyle.Flex;
                for (int i = 0; i < _segments.childCount; i++)
                {
                    var seg = _segments[i];
                    seg.style.backgroundColor = i <= level ? HudKeys.Blue : new Color(1f, 1f, 1f, 0.22f);
                    seg.style.height = i == level ? 10 : 6;
                }
            }
            _chevronPhase = (_chevronPhase + Time.unscaledDeltaTime / 1.4f) % 1f;
            _scrollGlyph.MarkDirtyRepaint();
        }

        private bool Build()
        {
            var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
            if (ui == null) return false;
            if (_root != null)
            {
                if (_root.parent == null) ui.Add(_root);
                return true;
            }

            _root = new VisualElement { name = "TRC_LookHints", pickingMode = PickingMode.Ignore };
            _root.style.position = Position.Absolute;
            _root.style.left = 0;
            _root.style.right = 0;
            _root.style.bottom = 96;
            _root.style.alignItems = Align.Center;

            // Held angle
            _held = HudKeys.Panel();
            _held.Add(HudKeys.Lock(14));
            _held.Add(HudKeys.Gap(7));
            _held.Add(HudKeys.Text("VIEW HELD", FontSize));
            _heldExtra = new VisualElement { pickingMode = PickingMode.Ignore };
            _heldExtra.style.flexDirection = FlexDirection.Row;
            _heldExtra.style.alignItems = Align.Center;
            var dot = HudKeys.Text("·", FontSize);
            dot.style.opacity = 0.6f;
            dot.style.marginLeft = 8;
            dot.style.marginRight = 8;
            _heldExtra.Add(dot);
            _lookKey = new HudKeys.Keycap(Height);
            _badge = HudKeys.Text("3", 11);
            _badge.style.position = Position.Absolute;
            _badge.style.right = -9;
            _badge.style.top = -9;
            _badge.style.backgroundColor = HudKeys.Blue;
            _badge.style.color = Color.white;
            _badge.style.paddingLeft = 4;
            _badge.style.paddingRight = 4;
            _badge.style.paddingTop = 1;
            _badge.style.paddingBottom = 1;
            _badge.style.borderTopLeftRadius = 7;
            _badge.style.borderTopRightRadius = 7;
            _badge.style.borderBottomLeftRadius = 7;
            _badge.style.borderBottomRightRadius = 7;
            _lookKey.Root.Add(_badge);
            _heldExtra.Add(_lookKey.Root);
            _heldExtra.Add(HudKeys.Gap(10));
            _heldExtra.Add(HudKeys.Text("RESET", FontSize));
            _held.Add(_heldExtra);
            _root.Add(_held);

            // Zoom
            _zoom = HudKeys.Panel();
            var scrollKey = new HudKeys.Keycap(Height);
            scrollKey.Root.Clear();
            _scrollGlyph = new VisualElement { pickingMode = PickingMode.Ignore };
            _scrollGlyph.style.width = Height * 0.85f;
            _scrollGlyph.style.height = Height * 0.72f;
            _scrollGlyph.generateVisualContent += DrawScroll;
            scrollKey.Root.Add(_scrollGlyph);
            _zoom.Add(scrollKey.Root);
            _zoom.Add(HudKeys.Gap(8));
            _zoomLabel = HudKeys.Text("SCROLL TO ZOOM", FontSize);
            _zoom.Add(_zoomLabel);
            _segments = new VisualElement { pickingMode = PickingMode.Ignore };
            _segments.style.flexDirection = FlexDirection.Row;
            _segments.style.alignItems = Align.FlexEnd;
            _segments.style.marginLeft = 8;
            for (int i = 0; i < EquipmentZoom.LevelCount; i++)
            {
                var seg = new VisualElement { pickingMode = PickingMode.Ignore };
                seg.style.width = 12;
                seg.style.height = 6;
                seg.style.marginRight = i < EquipmentZoom.LevelCount - 1 ? 3 : 0;
                _segments.Add(seg);
            }
            _zoom.Add(_segments);
            _root.Add(_zoom);

            ui.Add(_root);
            return true;
        }

        /// <summary>Up and down arrows that pulse in turn, beside a mouse with its wheel lit.</summary>
        private void DrawScroll(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            var r = _scrollGlyph.contentRect;
            float s = r.height / 15f;

            float up = 0.35f + 0.65f * Pulse(_chevronPhase, 0.25f);
            float dn = 0.35f + 0.65f * Pulse(_chevronPhase, 0.75f);
            p.lineWidth = 1.4f * s;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            Chevron(p, s, 3.5f, 4.2f, -1f, new Color(1f, 1f, 1f, up));
            Chevron(p, s, 3.5f, 10.8f, 1f, new Color(1f, 1f, 1f, dn));

            HudKeys.DrawMouse(p, s, new Vector2(r.width - 10f * s, 0f), HudKeys.MouseButton.None, HudKeys.Ink, HudKeys.Blue);
        }

        private static void Chevron(Painter2D p, float s, float cx, float cy, float dir, Color c)
        {
            p.strokeColor = c;
            p.BeginPath();
            p.MoveTo(new Vector2((cx - 2.4f) * s, (cy - 1.2f * dir) * s));
            p.LineTo(new Vector2(cx * s, (cy + 1.2f * dir) * s));
            p.LineTo(new Vector2((cx + 2.4f) * s, (cy - 1.2f * dir) * s));
            p.Stroke();
        }

        /// <summary>1 at phase == at, falling to 0 a quarter loop either side.</summary>
        private static float Pulse(float phase, float at)
        {
            float d = Mathf.Abs(Mathf.DeltaAngle(phase * 360f, at * 360f)) / 90f;
            return Mathf.Clamp01(1f - d);
        }
    }
}
