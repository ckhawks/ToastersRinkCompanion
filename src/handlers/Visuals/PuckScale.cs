using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

public static class PuckScale
{
    public static float currentPuckScale = 1f;

    /// <summary>
    /// The puck's own scale, read off the first puck before we ever write to one, so
    /// teardown restores what the game had rather than assuming 1.
    /// </summary>
    private static Vector3? _vanillaScale;

    private static void CaptureVanilla(Puck puck)
    {
        if (_vanillaScale == null && puck != null)
            _vanillaScale = puck.gameObject.transform.localScale;
    }

    /// <summary>
    /// Plugin disable: put every live puck back to its own scale. Works regardless of
    /// whether the disconnect reset has already zeroed currentPuckScale.
    /// </summary>
    public static void Teardown()
    {
        currentPuckScale = 1f;
        if (_vanillaScale == null) return;

        Vector3 scale = _vanillaScale.Value;
        IReadOnlyList<Puck> pucks = PuckRegistry.GetPucks();
        if (pucks != null)
        {
            foreach (Puck puck in pucks)
            {
                if (puck == null) continue;
                puck.gameObject.transform.localScale = scale;
            }
        }

        _vanillaScale = null;
    }

    [Serializable]
    public class PuckScalePayload
    {
        public float puckscale;

        public PuckScalePayload(float ps)
        {
            this.puckscale = ps;
        }
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<PuckScalePayload>("puckscale",
            (_, p) => UpdatePuckScaleToPayload(p));
    }

    public static void UpdatePuckScaleToPayload(PuckScalePayload payload)
    {
        currentPuckScale = payload.puckscale;
        IReadOnlyList<Puck> pucks = PuckRegistry.GetPucks();
        foreach (Puck puck in pucks)
        {
            CaptureVanilla(puck);
            puck.gameObject.transform.localScale = new Vector3(payload.puckscale, payload.puckscale, payload.puckscale);
            MeshRenderer puckMeshRenderer = puck.GetComponent<MeshRenderer>();
            if (puckMeshRenderer != null && !Balls.currentBallsEnabled && !Cubes.currentCubesEnabled)
            {
                puckMeshRenderer.transform.localScale = new Vector3(payload.puckscale, payload.puckscale, payload.puckscale);;
            }
        }
    }
    
    // b1494: PuckManager.AddPuck became the static PuckRegistry.Add (called from Puck.OnNetworkPostSpawn).
    [HarmonyPatch(typeof(PuckRegistry), nameof(PuckRegistry.Add))]
    public static class PuckManagerAddPuckPatch
    {
        [HarmonyPostfix]
        public static void Prefix(Puck puck)
        {
            if (!MessagingHandler.connectedToToastersRink) return;
            
            CaptureVanilla(puck);
            puck.gameObject.transform.localScale = new Vector3(currentPuckScale, currentPuckScale, currentPuckScale);
            MeshRenderer puckMeshRenderer = puck.GetComponent<MeshRenderer>();
            if (puckMeshRenderer != null && !Balls.currentBallsEnabled && !Cubes.currentCubesEnabled)
            {
                puckMeshRenderer.transform.localScale = new Vector3(currentPuckScale, currentPuckScale, currentPuckScale);
            }
        }
    }

    // Added this in addition to above to try to handle cases where it wasn't changing the scale for certain people
    [HarmonyPatch(typeof(Puck), "OnNetworkPostSpawn")]
    public static class PuckOnNetworkPostSpawnPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Puck __instance)
        {
            if (!MessagingHandler.connectedToToastersRink) return;
            
            CaptureVanilla(__instance);
            __instance.gameObject.transform.localScale = new Vector3(currentPuckScale, currentPuckScale, currentPuckScale);
            MeshRenderer puckMeshRenderer = __instance.GetComponent<MeshRenderer>();
            if (puckMeshRenderer != null && !Balls.currentBallsEnabled && !Cubes.currentCubesEnabled)
            {
                puckMeshRenderer.transform.localScale = new Vector3(currentPuckScale, currentPuckScale, currentPuckScale);
            }
        }
    }
}