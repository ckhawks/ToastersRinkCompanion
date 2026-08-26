using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The local player's bladder meter. Only exists while the server has pissing switched
/// on, so on every other server it costs nothing and shows nothing.
///
/// It sits above the HUD stamina bar and offset left of centre, deliberately clear of
/// the puck-block shield, which is centred on the same line.
///
/// The bar is the whole readout: the fill tells you how close you are, the colour tells
/// you whether it is costing you speed yet, and the hint under it only appears once the
/// server would actually accept the bind.
/// </summary>
public static class PissHUD
{
    public const string MeterMessageType = "piss_meter";

    /// <summary>
    /// Mirrored from Pissing on the server. Only used to colour the bar -- the server
    /// decides what the penalty is and when the bind works, and sends canRelieve
    /// alongside the meter rather than making us re-derive it. Keep in sync.
    /// </summary>
    private const float SlowdownStartsAt = 0.55f;

    private const float MeterWidth = 180f;
    private const float MeterHeight = 12f;

    /// <summary>Gap between the bottom of the meter block and the stamina bar.</summary>
    private const float BarGap = 10f;

    /// <summary>
    /// How far left of screen centre the block sits. The puck-block shield is centred
    /// and about 108px wide, so clearing half of that plus a margin keeps the two from
    /// ever overlapping when both features are on at once.
    /// </summary>
    private const float CentreOffset = 70f;

    private static readonly Color EmptyColor = new(0.35f, 0.7f, 0.45f);
    private static readonly Color FillingColor = new(0.95f, 0.8f, 0.2f);
    private static readonly Color BurstingColor = new(0.9f, 0.25f, 0.2f);

    private static VisualElement _container;
    private static VisualElement _track;
    private static VisualElement _fill;
    private static Label _hint;
    private static VisualElement _staminaBar;

    private static bool _featureEnabled;
    private static float _meter;
    private static bool _canRelieve;

    [Serializable]
    public class PissMeterPayload
    {
        public float meter;
        public bool canRelieve;
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<PissMeterPayload>(MeterMessageType, (_, payload) =>
        {
            if (payload == null) return;

            _meter = Mathf.Clamp01(payload.meter);
            _canRelieve = payload.canRelieve;
        });
    }

    /// <summary>
    /// Called on every state message, not just on the edge. Setup can legitimately fail
    /// -- the state can land before the UI root exists -- and it is idempotent, so
    /// retrying it on each message is what guarantees the meter eventually appears
    /// rather than being lost to whichever message happened to arrive first.
    /// </summary>
    public static void SetFeatureEnabled(bool enabled)
    {
        _featureEnabled = enabled;

        if (enabled) Setup();
        else if (_container != null) Clear();
    }

    /// <summary>Tears the meter down. Used on disconnect and on switch-off.</summary>
    public static void Clear()
    {
        _featureEnabled = false;
        _meter = 0f;
        _canRelieve = false;

        if (_container == null) return;

        _container.RemoveFromHierarchy();
        _container = null;
        _track = null;
        _fill = null;
        _hint = null;
        _staminaBar = null;
    }

    // -------------------------------------------------------------------- setup

    private static void Setup()
    {
        if (_container != null) return;

        try
        {
            var root = MonoBehaviourSingleton<UIManager>.Instance?.RootVisualElement;
            if (root == null) return;

            _staminaBar = root.Q("HUDView")?.Q("StaminaProgressBar");

            _container = new VisualElement { name = "PissHUD" };
            _container.style.position = Position.Absolute;
            _container.style.width = MeterWidth;
            // A readout only: clicks fall through to the game.
            _container.pickingMode = PickingMode.Ignore;

            _container.style.left = Length.Percent(50f);
            _container.style.translate = new Translate(-(MeterWidth + CentreOffset), 0);

            var label = new Label("BLADDER");
            label.style.fontSize = 10;
            label.style.color = new Color(0.75f, 0.75f, 0.75f);
            label.style.letterSpacing = 2f;
            label.style.marginBottom = 3;
            label.pickingMode = PickingMode.Ignore;
            _container.Add(label);

            _track = new VisualElement();
            _track.style.width = MeterWidth;
            _track.style.height = MeterHeight;
            _track.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.75f);
            _track.pickingMode = PickingMode.Ignore;
            modifiers.UIHelpers.SetBorder(_track, 1f, new Color(0.4f, 0.4f, 0.4f, 0.9f));
            _container.Add(_track);

            _fill = new VisualElement();
            _fill.style.height = Length.Percent(100f);
            _fill.style.width = Length.Percent(0f);
            _fill.style.backgroundColor = EmptyColor;
            _fill.pickingMode = PickingMode.Ignore;
            _track.Add(_fill);

            _hint = new Label();
            _hint.style.fontSize = 10;
            _hint.style.color = new Color(0.7f, 0.7f, 0.7f);
            _hint.style.marginTop = 3;
            _hint.style.display = DisplayStyle.None;
            _hint.pickingMode = PickingMode.Ignore;
            _container.Add(_hint);

            root.Add(_container);

            // Fallback for a HUD without the bar: sit where it would have been.
            if (_staminaBar == null) _container.style.bottom = 140;

            _container.schedule.Execute(Tick).Every(16);
        }
        catch (Exception e)
        {
            Plugin.LogError($"PissHUD setup failed: {e.Message}");
        }
    }

    // -------------------------------------------------------------------- frame

    private static void Tick()
    {
        if (_container == null) return;

        if (!_featureEnabled)
        {
            _container.style.display = DisplayStyle.None;
            return;
        }

        _container.style.display = DisplayStyle.Flex;

        Reposition();

        _fill.style.width = Length.Percent(_meter * 100f);
        _fill.style.backgroundColor = FillColor();

        if (_canRelieve)
        {
            _hint.style.display = DisplayStyle.Flex;
            _hint.text = $"HOLD {KeyLabel()} TO RELIEVE";
        }
        else
        {
            _hint.style.display = DisplayStyle.None;
        }
    }

    /// <summary>
    /// Green while the bladder is free, ramping through amber once it starts costing
    /// speed, red and pulsing when it is about to become a real problem.
    /// </summary>
    private static Color FillColor()
    {
        if (_meter < SlowdownStartsAt)
            return Color.Lerp(EmptyColor, FillingColor, Mathf.InverseLerp(0f, SlowdownStartsAt, _meter));

        var color = Color.Lerp(FillingColor, BurstingColor, Mathf.InverseLerp(SlowdownStartsAt, 1f, _meter));

        if (_meter < 0.9f) return color;

        // Past 90% the bar pulses, because by then the speed penalty is large enough
        // that a player who has not noticed the colour is just wondering why they feel
        // slow.
        float pulse = Mathf.Lerp(0.55f, 1f, Mathf.PingPong(Time.unscaledTime * 2.5f, 1f));
        return new Color(color.r, color.g, color.b, pulse);
    }

    /// <summary>
    /// Vertical placement tracks the stamina bar every frame, since the HUD rescales
    /// with resolution and UI scale. Both rects are read in panel space so the answer
    /// does not depend on where either element sits in the hierarchy.
    /// </summary>
    private static void Reposition()
    {
        if (_staminaBar == null) return;

        var bar = _staminaBar.worldBound;
        var host = _container.parent?.worldBound ?? default;
        if (float.IsNaN(bar.yMin) || float.IsNaN(host.yMin)) return;

        float blockHeight = _container.resolvedStyle.height;
        if (float.IsNaN(blockHeight) || blockHeight <= 0f) return;

        _container.style.top = bar.yMin - host.yMin - blockHeight - BarGap;
    }

    /// <summary>
    /// Turns an input binding path into something printable: "&lt;keyboard&gt;/p" reads
    /// back as "P". Anything with a shape we do not recognise is shown as-is rather
    /// than mangled.
    /// </summary>
    private static string KeyLabel()
    {
        string binding = Plugin.modSettings?.pissKeybind;
        if (string.IsNullOrEmpty(binding)) return "your relieve bind";

        int slash = binding.LastIndexOf('/');
        string key = slash >= 0 && slash < binding.Length - 1 ? binding.Substring(slash + 1) : binding;

        return key.ToUpperInvariant();
    }
}
