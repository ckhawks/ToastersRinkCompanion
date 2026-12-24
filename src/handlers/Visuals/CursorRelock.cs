using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// While a hub hall is shown, puts the cursor back in its game state when it can drift: when the window
/// comes back into focus, and for a few seconds after the map appears (the join, the team pick and the
/// spawn all happen then, and a lock applied while the window wasn't in front leaves the OS cursor on
/// screen). Only acts when no UI needs the mouse, so menus and chat still get it.
/// </summary>
public class CursorRelock : MonoBehaviour
{
    private const float WatchSeconds = 6f;

    private float _until;
    private bool _kick = true;

    /// <summary>Adds the relock to a freshly placed map. Destroyed along with it.</summary>
    public static void Attach(GameObject map)
    {
        map.AddComponent<CursorRelock>()._until = Time.unscaledTime + WatchSeconds;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus) return;
        _until = Time.unscaledTime + 1f;
        _kick = true;
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime > _until) return;
        if (!Application.isFocused) return;
        if (GlobalStateManager.UIState.IsMouseRequired) return;
        // Unity can report Locked while the OS still draws the cursor; releasing and locking again once
        // makes it take.
        if (_kick)
        {
            Cursor.lockState = CursorLockMode.None;
            _kick = false;
        }
        Cursor.visible = false;
        Cursor.lockState = CursorLockMode.Locked;
    }
}
