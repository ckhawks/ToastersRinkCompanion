using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The portal countdown: "Sending you to X in 3...", the screen effect building over five seconds, a
/// fade to black, then the join. Progress climbs while the player stands in the portal and drains at the
/// same rate when they step out, so half a countdown undoes over half the time; stepping back in carries
/// on from wherever it got to. Once it reaches the end it is committed: the screen goes black, the join
/// starts, and it stays black until the game has left this server.
/// A preview (/portalfx) runs it with no join: up part way, back down, then all the way.
/// </summary>
public static class TravelCountdown
{
    public const float Seconds = 5f;
    // The screen goes black over the sound's last surge, then stays black while the landing thump
    // plays; only then does the join start, so the whole sound is heard before we leave.
    private const float BlackSeconds = TravelSynth.SurgeSeconds;
    private const float HoldMinSeconds = 0.5f;
    private const float HoldTimeoutSeconds = 10f;
    private const float FadeOutSeconds = 0.6f;
    private const float PreviewHoldSeconds = 0.8f;

    /// <summary>The hub portals' default cyan, for countdowns with no portal colour.</summary>
    public static readonly Color DefaultColor = PortalDecor.TypeColor("");

    /// <summary>Where the preview heads, in turn: up part way, back down, then all the way.</summary>
    private static readonly float[] PreviewTargets = { 0.55f, 0.2f, 1f };

    private enum Stage
    {
        Off,
        Counting,
        ToBlack,
        Holding,
        FadingOut,
    }

    private static Stage _stage = Stage.Off;
    private static VisualElement _root;
    private static Label _title;
    private static Label _hint;
    private static TravelEffects _effects;
    private static Color _color;
    private static ServerDirectory.Server _destination;
    private static string _destinationName;
    private static bool _preview;
    private static int _previewStep;
    private static bool _inside;
    private static float _elapsed;
    private static float _progress;
    private static object _source;

    /// <summary>Counting up, or committed to the join (not draining or finished).</summary>
    public static bool IsRunning => (_stage == Stage.Counting && _inside) || _stage == Stage.ToBlack || _stage == Stage.Holding;

    /// <summary>Whether this source (a portal zone) is the one the player is counting down in now.</summary>
    public static bool IsRunningFor(object source) => IsRunning && ReferenceEquals(_source, source);

    public static void Begin(ServerDirectory.Server destination, object source, Color color)
    {
        if (_stage == Stage.ToBlack || _stage == Stage.Holding) return;

        // Still draining from a moment ago: carry on from there, toward this portal's server.
        if (_stage == Stage.Counting && !_preview && _root != null && ColorsMatch(color, _color))
        {
            _destination = destination;
            _destinationName = destination.server_name;
            _source = source;
            _inside = true;
            ShowText();
            return;
        }

        Start(destination, destination.server_name, false, color, source);
    }

    public static void Preview()
    {
        Start(null, "Example Server", true, DefaultColor, null);
    }

    /// <summary>The player stepped out: the countdown drains back down instead of stopping dead.</summary>
    public static void Cancel()
    {
        if (_stage != Stage.Counting || _preview) return;
        _inside = false;
        _source = null;
        ShowText();
    }

    private static void Start(ServerDirectory.Server destination, string name, bool preview, Color color, object source)
    {
        Clear();
        var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (ui == null) return;

        _destination = destination;
        _destinationName = name;
        _preview = preview;
        _previewStep = 0;
        _source = source;
        _color = color;
        _inside = true;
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

        _effects = new TravelEffects(color, _root);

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
        _title.style.unityTextOutlineColor = _effects.Shade;
        text.Add(_title);

        _hint = new Label { pickingMode = PickingMode.Ignore };
        _hint.style.fontSize = 16;
        _hint.style.marginTop = 6;
        _hint.style.color = Color.Lerp(color, Color.white, 0.75f);
        _hint.style.unityTextAlign = TextAnchor.MiddleCenter;
        text.Add(_hint);

        TravelRunner.Ensure();
        ShowText();
    }

    /// <summary>Called every frame by TravelRunner.</summary>
    public static void Tick(float deltaTime)
    {
        if (_stage == Stage.Off) return;
        _elapsed += deltaTime;

        switch (_stage)
        {
            case Stage.Counting:
                float target = _preview ? PreviewTargets[_previewStep] : _inside ? 1f : 0f;
                _progress = Mathf.MoveTowards(_progress, target, deltaTime / Seconds);
                if (_preview && _progress == target && _previewStep < PreviewTargets.Length - 1)
                {
                    _previewStep++;
                    _inside = PreviewTargets[_previewStep] > _progress;
                }
                ShowText();
                _effects?.Draw(_progress, 0f, deltaTime);
                TravelSound.Set(_progress);

                if (_progress >= 1f)
                {
                    _stage = Stage.ToBlack;
                    _elapsed = 0f;
                    _source = null;
                    TravelSound.Yank();
                }
                else if (_progress <= 0f && !_inside)
                {
                    Clear();
                }
                break;

            case Stage.ToBlack:
                _effects?.Draw(1f, _elapsed / BlackSeconds, deltaTime);
                if (_elapsed >= BlackSeconds && _title != null) _title.text = "";
                if (_elapsed >= BlackSeconds && _hint != null) _hint.text = "";
                if (_elapsed >= TravelSound.EndSeconds)
                {
                    _stage = Stage.Holding;
                    _elapsed = 0f;
                    if (_title != null) _title.text = "";
                    if (_hint != null) _hint.text = "";
                    if (!_preview && _destination != null) ServerDirectory.Connect(_destination);
                }
                break;

            case Stage.Holding:
                _effects?.Draw(1f, 1f, deltaTime);
                bool left = PlayerRegistry.LocalPlayer == null;
                bool done = _preview
                    ? _elapsed >= PreviewHoldSeconds
                    : (_elapsed >= HoldMinSeconds && left) || _elapsed >= HoldTimeoutSeconds;
                if (done)
                {
                    _stage = Stage.FadingOut;
                    _elapsed = 0f;
                }
                break;

            case Stage.FadingOut:
                float fade = 1f - _elapsed / FadeOutSeconds;
                _effects?.Draw(0f, fade, deltaTime);
                if (_elapsed >= FadeOutSeconds) Clear();
                break;
        }
    }

    private static void ShowText()
    {
        if (_title == null || _stage != Stage.Counting) return;
        if (_inside)
        {
            int left = Mathf.Max(1, Mathf.CeilToInt((1f - _progress) * Seconds - 0.001f));
            _title.text = $"Sending you to {_destinationName} in {left}...";
            _hint.text = _preview ? "Preview. Nothing will happen at the end." : "Step out to cancel";
        }
        else
        {
            _title.text = "";
            _hint.text = "";
        }
    }

    private static bool ColorsMatch(Color a, Color b) =>
        Mathf.Approximately(a.r, b.r) && Mathf.Approximately(a.g, b.g) && Mathf.Approximately(a.b, b.b);

    public static void Clear()
    {
        _root?.RemoveFromHierarchy();
        _root = null;
        _title = null;
        _hint = null;
        _effects = null;
        _destination = null;
        _source = null;
        _inside = false;
        _stage = Stage.Off;
        TravelSound.Stop();
    }

    public static void Teardown()
    {
        Clear();
        TravelEffects.Teardown();
        TravelSound.Teardown();
    }
}
