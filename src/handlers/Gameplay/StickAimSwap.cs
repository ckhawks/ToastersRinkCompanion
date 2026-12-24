using System;
using HarmonyLib;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Keeps the blade where it is when you swap hands on a Toaster's Rink server.
///
/// Vanilla resets all your inputs on a hand swap: aim back to the default angle, look angle
/// recentred, blade tilt zeroed, held keys released. That is the swipe back to the start
/// position. Instead we carry the aim over so the blade stays put and leave everything else
/// alone. Suite does the same maths on the server and snaps the stick to it; keep
/// <see cref="Compute"/> in step with Suite's <c>gamemodes/players/StickAimSwap.cs</c>.
///
/// The aim angle is the raycast origin's local (pitch, yaw), and the origin sits at
/// (+x, y, z) for a right-hander and (-x, y, z) for a left-hander. The blade lands at
/// reach * cos(pitch) horizontally along the yaw, so find that point from the old shoulder
/// and turn the new shoulder's aim toward it. Pitch is kept as is, so blade height does not
/// change; the blade lands at the same distance from the new shoulder, a few centimetres off.
/// </summary>
public static class StickAimSwap
{
    private static readonly AccessTools.FieldRef<StickPositioner, Vector3> OriginLocalPositionRef =
        AccessTools.FieldRefAccess<StickPositioner, Vector3>("raycastOriginInitialLocalPosition");

    private static readonly AccessTools.FieldRef<StickPositioner, float> MaximumReachRef =
        AccessTools.FieldRefAccess<StickPositioner, float>("maximumReach");

    public static Vector2 Compute(
        Vector2 oldAngle,
        PlayerHandedness newHandedness,
        float originX,
        float reach,
        Vector2 min,
        Vector2 max)
    {
        float oldOriginX = newHandedness == PlayerHandedness.Left ? originX : -originX;
        float newOriginX = -oldOriginX;

        float pitch = oldAngle.x * Mathf.Deg2Rad;
        float yaw = oldAngle.y * Mathf.Deg2Rad;

        float horizontal = reach * Mathf.Cos(pitch);
        float bladeX = oldOriginX + horizontal * Mathf.Sin(yaw);
        float bladeZ = horizontal * Mathf.Cos(yaw);

        float newYaw = Mathf.Atan2(bladeX - newOriginX, bladeZ) * Mathf.Rad2Deg;

        // Pitch is left alone: it is what sets blade height, both on the ice and in the air,
        // so changing it to match the distance from the new shoulder raised or dropped the stick.
        return new Vector2(
            Mathf.Clamp(oldAngle.x, min.x, max.x),
            Mathf.Clamp(newYaw, min.y, max.y));
    }

    [HarmonyPatch(typeof(PlayerInput), "OnPlayerHandednessChanged")]
    public static class StickAimSwapPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PlayerInput __instance, PlayerHandednessChanged message)
        {
            try
            {
                if (!MessagingHandler.connectedToToastersRink) return true;

                var player = message.Player;
                if (player == null || !player.IsLocalPlayer) return true;

                var positioner = player.StickPositioner;
                if (positioner == null) return true;

                var aim = __instance.StickRaycastOriginAngleInput;
                aim.ClientValue = Compute(
                    aim.ClientValue,
                    player.Handedness,
                    OriginLocalPositionRef(positioner).x,
                    MaximumReachRef(positioner),
                    __instance.MinimumStickRaycastOriginAngle,
                    __instance.MaximumStickRaycastOriginAngle);

                return false;
            }
            catch (Exception e)
            {
                Plugin.LogError($"StickAimSwap failed, falling back to the vanilla reset: {e.Message}");
                return true;
            }
        }
    }
}
