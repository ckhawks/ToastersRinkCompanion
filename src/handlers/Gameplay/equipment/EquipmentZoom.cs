using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// Zoom while your stick is put away. Hold the look bind (right click, the game's free look) and
/// scroll to step the zoom in or out; let go and it eases back to your normal field of view.
///
/// Zoom divides the camera's field of view, and free look slows by the same factor so the aim
/// under the mouse doesn't jump around at high zoom. Scrolling would normally tilt the blade;
/// that is held off while zooming, so the stick comes back out at the tilt it went away with.
/// </summary>
public static class EquipmentZoom
{
    private static readonly float[] Levels =
    {
        1f,
        2f,
        4f,
        8f,
    };

    /// <summary>How fast the zoom eases toward its target, per second.</summary>
    private const float Ease = 14f;

    private static int _level;
    private static float _zoom = 1f;
    private static bool _overriding;
    private static Camera _camera;

    /// <summary>Current zoom factor (1 = none), eased.</summary>
    public static float Zoom => _zoom;

    /// <summary>The local player is zooming right now (stick away, free look held).</summary>
    public static bool Active { get; private set; }

    /// <summary>Index of the zoom step aimed for; 0 is no zoom.</summary>
    public static int Level => _level;

    public static int LevelCount => Levels.Length;

    public static float LevelFactor(int level) => Levels[Mathf.Clamp(level, 0, Levels.Length - 1)];

    /// <summary>Whether this player input is zooming: its owner has the stick put away and holds free look.</summary>
    private static bool IsZooming(PlayerInput input)
    {
        if (input == null || !input.IsOwner) return false;
        if (!input.LookInput.ClientValue) return false;
        return Equipment.HeldBy(input.OwnerClientId) != null;
    }

    /// <summary>Called every frame by the equipment runner with the local player, or null.</summary>
    public static void Tick(Player local)
    {
        var input = local != null ? local.PlayerInput : null;
        bool zooming = IsZooming(input);
        Active = zooming;

        if (zooming)
        {
            LookHints.Ensure();
            var mouse = Mouse.current;
            float scroll = mouse != null ? mouse.scroll.ReadValue().y : 0f;
            if (scroll > 0.01f) _level = Mathf.Min(_level + 1, Levels.Length - 1);
            else if (scroll < -0.01f) _level = Mathf.Max(_level - 1, 0);
        }
        else
        {
            _level = 0;
        }

        float target = Levels[_level];
        float t = 1f - Mathf.Exp(-Ease * Time.unscaledDeltaTime);
        _zoom = Mathf.Exp(Mathf.Lerp(Mathf.Log(_zoom), Mathf.Log(target), t));
        if (Mathf.Abs(_zoom - target) < 0.005f) _zoom = target;

        var camera = local != null && local.PlayerCamera != null ? local.PlayerCamera.UnityCamera : null;
        if (camera != _camera) Restore();
        _camera = camera;
        if (_camera == null) return;

        if (_zoom > 1f)
        {
            float baseFov = SettingsManager.Fov;
            float halfTan = Mathf.Tan(baseFov * 0.5f * Mathf.Deg2Rad) / _zoom;
            _camera.fieldOfView = 2f * Mathf.Atan(halfTan) * Mathf.Rad2Deg;
            _overriding = true;
        }
        else if (_overriding)
        {
            Restore();
        }
    }

    /// <summary>Puts the camera back to the player's own field of view and drops the zoom.</summary>
    public static void Restore()
    {
        if (_overriding && _camera != null) _camera.fieldOfView = SettingsManager.Fov;
        _overriding = false;
    }

    public static void Teardown()
    {
        _level = 0;
        _zoom = 1f;
        Active = false;
        Restore();
        _camera = null;
    }

    /// <summary>Free look turns slower by the zoom factor, so zoomed aim stays steady.</summary>
    [HarmonyPatch(typeof(PlayerInput), nameof(PlayerInput.UpdateLookAngle))]
    public static class SlowLookPatch
    {
        [HarmonyPrefix]
        public static void Prefix(PlayerInput __instance, out Vector2 __state)
        {
            __state = __instance.LookAngleInput.ClientValue;
        }

        [HarmonyPostfix]
        public static void Postfix(PlayerInput __instance, Vector2 __state)
        {
            if (_zoom <= 1f || !IsZooming(__instance)) return;

            Vector2 slowed = __state + (__instance.LookAngleInput.ClientValue - __state) / _zoom;
            __instance.LookAngleInput.ClientValue =
                VectorMath.Vector2Clamp(slowed, __instance.MinimumLookAngle, __instance.MaximumLookAngle);
        }
    }

    /// <summary>Scrolling while zooming changes the zoom, not the hidden stick's blade tilt.</summary>
    [HarmonyPatch(typeof(PlayerInput), "OnBladeAngleUpActionPerformed")]
    public static class HoldBladeUpPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PlayerInput __instance)
        {
            return !IsZooming(__instance);
        }
    }

    [HarmonyPatch(typeof(PlayerInput), "OnBladeAngleDownActionPerformed")]
    public static class HoldBladeDownPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PlayerInput __instance)
        {
            return !IsZooming(__instance);
        }
    }
}
