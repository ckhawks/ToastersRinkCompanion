using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The portal countdown: "Sending you to X in 3...", the screen effect building over five seconds, a
/// flash, then the join. Stepping out of the portal cancels it (TravelZones calls Cancel). A preview runs
/// the same thing with no join at the end.
/// </summary>
public static class TravelCountdown
{
    public const float Seconds = 5f;
    private const float FlashSeconds = 0.35f;
    private const float HoldAfterJoinSeconds = 2f;
    private const float CancelFadeSeconds = 0.4f;

    /// <summary>The look portals use. /portalfx changes it for this session while we pick one.</summary>
    public static TravelEffect Effect = TravelEffect.Swirl;

    private enum Stage
    {
        Off,
        Counting,
        Flashing,
        Holding,
        Cancelling,
    }

    private static Stage _stage = Stage.Off;
    private static VisualElement _root;
    private static Label _title;
    private static Label _hint;
    private static TravelEffects _effects;
    private static ServerDirectory.Server _destination;
    private static string _destinationName;
    private static bool _preview;
    private static float _elapsed;
    private static float _progress;
    private static object _source;

    public static bool IsRunning => _stage == Stage.Counting || _stage == Stage.Flashing || _stage == Stage.Holding;

    /// <summary>Whether this source (a portal zone) started the countdown that is running now.</summary>
    public static bool IsRunningFor(object source) => IsRunning && ReferenceEquals(_source, source);

    public static void Begin(ServerDirectory.Server destination, object source)
    {
        Start(destination, destination.server_name, false, Effect, source);
    }

    public static void Preview(TravelEffect effect)
    {
        Effect = effect;
        Start(null, "Example Server", true, effect, null);
    }

    public static void Cancel()
    {
        if (_stage != Stage.Counting) return;
        _stage = Stage.Cancelling;
        _elapsed = 0f;
        _source = null;
        if (_title != null) _title.text = "";
        if (_hint != null) _hint.text = "";
    }

    private static void Start(ServerDirectory.Server destination, string name, bool preview, TravelEffect effect, object source)
    {
        Clear();
        var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (ui == null) return;

        _destination = destination;
        _destinationName = name;
        _preview = preview;
        _source = source;
        _elapsed = 0f;
        _progress = 0f;
        _stage = Stage.Counting;

        _root = new VisualElement { name = "TRC_TravelCountdown", pickingMode = PickingMode.Ignore };
        _root.style.position = Position.Absolute;
        _root.style.left = 0;
        _root.style.right = 0;
        _root.style.top = 0;
        _root.style.bottom = 0;
        _root.style.overflow = Overflow.Hidden;
        ui.Add(_root);

        _effects = new TravelEffects(effect, _root);

        var text = new VisualElement { pickingMode = PickingMode.Ignore };
        text.style.position = Position.Absolute;
        text.style.left = 0;
        text.style.right = 0;
        text.style.top = Length.Percent(22);
        text.style.alignItems = Align.Center;
        _root.Add(text);

        _title = new Label { pickingMode = PickingMode.Ignore };
        _title.style.fontSize = 30;
        _title.style.unityFontStyleAndWeight = FontStyle.Bold;
        _title.style.color = Color.white;
        _title.style.unityTextAlign = TextAnchor.MiddleCenter;
        _title.style.unityTextOutlineWidth = 0.2f;
        _title.style.unityTextOutlineColor = new Color(0.15f, 0f, 0.3f);
        text.Add(_title);

        _hint = new Label(preview ? $"Preview: {effect}. Nothing will happen at the end." : "Step out to cancel")
        {
            pickingMode = PickingMode.Ignore,
        };
        _hint.style.fontSize = 16;
        _hint.style.marginTop = 6;
        _hint.style.color = new Color(0.9f, 0.85f, 1f);
        _hint.style.unityTextAlign = TextAnchor.MiddleCenter;
        text.Add(_hint);

        TravelRunner.Ensure();
        UpdateTitle();
    }

    /// <summary>Called every frame by TravelRunner.</summary>
    public static void Tick(float deltaTime)
    {
        if (_stage == Stage.Off) return;
        _elapsed += deltaTime;

        switch (_stage)
        {
            case Stage.Counting:
                _progress = Mathf.Clamp01(_elapsed / Seconds);
                UpdateTitle();
                _effects?.Draw(_progress, 0f, deltaTime);
                if (_elapsed >= Seconds)
                {
                    _stage = Stage.Flashing;
                    _elapsed = 0f;
                }
                break;

            case Stage.Flashing:
                _effects?.Draw(1f, _elapsed / FlashSeconds, deltaTime);
                if (_elapsed >= FlashSeconds)
                {
                    _stage = Stage.Holding;
                    _elapsed = 0f;
                    if (!_preview && _destination != null) ServerDirectory.Connect(_destination);
                }
                break;

            case Stage.Holding:
                _effects?.Draw(1f, 1f - _elapsed / HoldAfterJoinSeconds, deltaTime);
                if (_elapsed >= HoldAfterJoinSeconds) Clear();
                break;

            case Stage.Cancelling:
                _progress = Mathf.Max(0f, _progress - deltaTime / CancelFadeSeconds);
                _effects?.Draw(_progress, 0f, deltaTime);
                if (_progress <= 0f) Clear();
                break;
        }
    }

    private static void UpdateTitle()
    {
        if (_title == null) return;
        int left = Mathf.Max(1, Mathf.CeilToInt(Seconds - _elapsed));
        _title.text = $"Sending you to {_destinationName} in {left}...";
    }

    public static void Clear()
    {
        _root?.RemoveFromHierarchy();
        _root = null;
        _title = null;
        _hint = null;
        _effects = null;
        _destination = null;
        _source = null;
        _stage = Stage.Off;
    }

    public static void Teardown()
    {
        Clear();
        TravelEffects.Teardown();
    }
}
