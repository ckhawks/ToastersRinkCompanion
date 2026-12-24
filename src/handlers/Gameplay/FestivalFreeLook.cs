using HarmonyLib;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Free look (right click) at the festival: on release the camera swings back to centre left/right but
/// keeps the height it was looking at. A triple right click puts the height back to the normal angle.
///
/// LookAngleInput.x is pitch, .y is yaw. The game lerps both back to initialLookAngle once right and left
/// click are up; the postfix puts the pitch from before that lerp back.
/// </summary>
public static class FestivalFreeLook
{
    private const float MultiClickWindow = 0.4f;
    private const int ResetClicks = 3;

    private static bool _keepPitch;
    private static bool _wasLooking;
    private static bool _resetOnRelease;
    private static int _clicks;
    private static float _lastClickTime;

    /// <summary>Whether the pitch from the last free look is being held.</summary>
    public static bool KeepingPitch => _keepPitch;

    /// <summary>Presses that clear the held pitch.</summary>
    public static int ResetPresses => ResetClicks;

    /// <summary>Presses so far toward the reset, counting only while they come quickly enough.</summary>
    public static int PressesTowardReset =>
        Time.unscaledTime - _lastClickTime <= MultiClickWindow ? _clicks : 0;

    /// <summary>The reset presses are in; the pitch goes back on release.</summary>
    public static bool ResetPending => _resetOnRelease;

    public static void Teardown()
    {
        _keepPitch = false;
        _wasLooking = false;
        _resetOnRelease = false;
        _clicks = 0;
    }

    [HarmonyPatch(typeof(PlayerInput), nameof(PlayerInput.UpdateLookAngle))]
    public static class UpdateLookAnglePatch
    {
        [HarmonyPrefix]
        public static void Prefix(PlayerInput __instance, out Vector3 __state)
        {
            __state = __instance.LookAngleInput.ClientValue;
            if (!__instance.IsOwner) return;
            if (!MapLighting.Active)
            {
                Teardown();
                return;
            }
            LookHints.Ensure();

            bool looking = __instance.LookInput.ClientValue;
            if (looking && !_wasLooking)
            {
                float now = Time.unscaledTime;
                _clicks = now - _lastClickTime <= MultiClickWindow ? _clicks + 1 : 1;
                _lastClickTime = now;
                if (_clicks >= ResetClicks)
                {
                    _clicks = 0;
                    _resetOnRelease = true;
                }
            }
            else if (!looking && _wasLooking)
            {
                _keepPitch = !_resetOnRelease;
                _resetOnRelease = false;
            }
            _wasLooking = looking;
        }

        [HarmonyPostfix]
        public static void Postfix(PlayerInput __instance, Vector3 __state)
        {
            if (!__instance.IsOwner) return;
            if (!MapLighting.Active || !_keepPitch) return;
            if (__instance.LookInput.ClientValue || __instance.TrackInput.ClientValue) return;

            var value = __instance.LookAngleInput.ClientValue;
            value.x = __state.x;
            __instance.LookAngleInput.ClientValue = value;
        }
    }
}
