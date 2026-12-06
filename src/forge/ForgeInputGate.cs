using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Whether the game is currently accepting gameplay input, or the player is typing.
///
/// Polling a raw key means catching every press, including the ones meant for a chat box.
/// Rather than special-casing chat, this reads the game's own verdict: since b1494
/// UIManager.RefreshUIState walks its views each frame and sets
/// GlobalStateManager.UIState.IsGameInputBlocked when any of them captures input or is
/// focused. Chat, popups, settings, menus and anything added later all count without this
/// needing to know what they are.
///
/// Client-side only — the server never reads input.
/// </summary>
public static class ForgeInputGate
{
    /// <summary>False while any interactive UI has the player's input, such as an open chat box.</summary>
    public static bool AcceptsGameplayInput
    {
        get
        {
            try
            {
                return !GlobalStateManager.UIState.IsGameInputBlocked;
            }
            catch
            {
                // Never let a UI-state read stop input working. Failing open means a stray
                // keypress at worst; failing closed would break the controls outright.
                return true;
            }
        }
    }
}
