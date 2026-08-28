using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Whether the game is currently accepting gameplay input, or the player is typing.
///
/// Polling a raw key means catching every press, including the ones meant for a chat box.
/// Rather than special-casing chat, this reads the game's own record of which UI is taking
/// input: UIManager.CheckInteraction walks its views each frame and publishes the ones whose
/// visibility or focus is interactive into GlobalStateManager.UIState.InteractingViews. Chat,
/// popups, settings and anything added later all appear there without this needing to know
/// what they are.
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
                var views = GlobalStateManager.UIState.InteractingViews;
                return views == null || views.Count == 0;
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
