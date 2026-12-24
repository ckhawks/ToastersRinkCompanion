using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.compat;

/// b1494 recomputes GlobalStateManager.UIState every frame from the registered UIViews
/// (UIManager.RefreshUIState), so writing isMouseRequired / interactingViews no longer
/// sticks. Our panels are plain VisualElements, not views, so this invisible view stands
/// in for them: while any owner holds it, it is "visible" with InputCapture = WhileVisible,
/// which frees the cursor and sets IsGameInputBlocked (player input released, chat/scoreboard
/// keys and quick chat ignored), exactly like a game menu.
public class ModInputCapture : UIView
{
    private static readonly HashSet<object> Owners = new();
    private static GameObject _host;
    private static ModInputCapture _view;
    private static VisualElement _element;

    public static bool IsHeld => Owners.Count > 0;

    public static void Acquire(object owner)
    {
        Owners.Add(owner);
    }

    public static void Release(object owner)
    {
        Owners.Remove(owner);
    }

    public static void Enable()
    {
        if (_host != null) return;
        _host = new GameObject("ToastersRinkCompanion.InputCapture");
        Object.DontDestroyOnLoad(_host);
        _view = _host.AddComponent<ModInputCapture>();
        UIManager.RegisterView(_view);
    }

    public static void Disable()
    {
        Owners.Clear();
        if (_view != null) UIManager.UnregisterView(_view);
        if (_host != null) Object.Destroy(_host);
        // The view's element was added to the game's UI root by ResolveView; take it back out.
        _element?.RemoveFromHierarchy();
        _element = null;
        _view = null;
        _host = null;
    }

    public override void Awake()
    {
        InputCapture = UIInputCapture.WhileVisible;
        base.Awake();
    }

    protected override bool ShouldBeVisible => Owners.Count > 0;

    public override bool BlocksGameInput => Owners.Count > 0;

    protected override VisualElement ResolveView(VisualElement root)
    {
        var element = new VisualElement { name = "ToastersRinkCompanionInputCapture", pickingMode = PickingMode.Ignore };
        element.style.position = Position.Absolute;
        _element?.RemoveFromHierarchy();
        root.Add(element);
        _element = element;
        return element;
    }
}
