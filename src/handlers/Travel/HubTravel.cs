using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Getting to the hub and around from it:
/// - hub_offer (/hub): find the hub with the lowest ping and ask before joining it;
/// - hub_portal: hockey servers' warmup portal to the hub, by the boards at center ice, shown only in warmup;
/// - the hub's own portals: each sends you to the server its entry names (HubMapDisplay calls AddHubPortals);
/// - portal_fx_preview (/portalfx): runs the countdown and its screen effect with no join, to compare looks.
/// </summary>
public static class HubTravel
{
    private const string RinkOwner = "rink-hub-portal";
    private const string HubOwner = "hub-portals";

    // Against the boards at center ice, facing the middle of the rink. The Suite sends pucks through it
    // (HockeyModule.StandingPortals) and has to have it in the same place.
    private const float RinkPortalInward = 1f;
    private const float RinkPortalHalfWidth = 1.55f;
    // The old teleporter, if the hub bundle isn't installed.
    private const float FallbackPortalInward = 3.3f;
    private static readonly Vector3 FallbackAreaSize = new(1.6f, 3f, 1.6f);
    private static bool _rinkPortalIsHubModel;

    private static bool _rinkPortalOffered;
    private static GameObject _rinkPortal;

    [Serializable]
    public class OfferPayload
    {
    }

    [Serializable]
    public class PreviewPayload
    {
        public string effect;
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<OfferPayload>("hub_offer", (_, _) => OfferHub());
        JsonMessageRouter.RegisterTypedHandler<EnabledPayload>("hub_portal", (_, p) => SetRinkPortal(p.enabled));
        JsonMessageRouter.RegisterTypedHandler<PreviewPayload>("portal_fx_preview", (_, p) => Preview(p.effect));
    }

    // ------------------------------------------------------------------ /hub

    private static async void OfferHub()
    {
        ServerDirectory.Server hub;
        try
        {
            hub = await ServerDirectory.NearestHub();
        }
        catch (Exception e)
        {
            Plugin.LogError($"Travel: couldn't fetch the server list: {e.Message}");
            Toast.Show("Couldn't reach PuckStats to find the hub. Try again in a moment.", 4f, "tr-travel");
            return;
        }

        if (hub == null)
        {
            Toast.Show("No hub server is online right now.", 4f, "tr-travel");
            return;
        }

        TravelPrompt.Show(
            "Go to the hub?",
            $"You'll leave this server and join {hub.Describe()}.",
            "Join hub",
            () => ServerDirectory.Connect(hub));
    }

    // ------------------------------------------------------------------ warmup portal on hockey servers

    private static void SetRinkPortal(bool offered)
    {
        _rinkPortalOffered = offered;
        TravelZones.RemoveAll(RinkOwner);
        if (!offered)
        {
            DestroyRinkPortal();
            return;
        }

        TravelZones.Add(new TravelZones.Zone
        {
            Owner = RinkOwner,
            Area = RinkPortalArea,
            Destination = ServerDirectory.NearestHub,
        });
    }

    /// <summary>Called every frame by TravelRunner: the portal is there only in warmup.</summary>
    public static void Tick()
    {
        if (!_rinkPortalOffered) return;

        bool show = GlobalStateManager.GameState.Phase == GamePhase.Warmup && !HubMapDisplay.IsShown;
        if (show && _rinkPortal == null)
        {
            Vector3 at = RinkProps.AtSide(RinkSize.Plan, 1f, RinkPortalInward, RinkPortalHalfWidth, out Vector3 outward);
            Quaternion facing = Quaternion.LookRotation(-outward, Vector3.up);
            _rinkPortal = HubPortalModel.Spawn(at, facing);
            _rinkPortalIsHubModel = _rinkPortal != null;
            if (_rinkPortal == null) _rinkPortal = Portals.SpawnLoose(at - outward * (FallbackPortalInward - RinkPortalInward), facing);
            if (_rinkPortal == null) return;
            _rinkPortal.name = "TRC_HubPortal";
            // The server has no portal here, so it must not be solid on our side either.
            foreach (var collider in _rinkPortal.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        }
        else if (!show && _rinkPortal != null)
        {
            DestroyRinkPortal();
        }
    }

    /// <summary>The space just in front of the field, as wide and tall as it.</summary>
    private static Bounds? RinkPortalArea()
    {
        if (_rinkPortal == null || !_rinkPortal.activeInHierarchy) return null;
        var t = _rinkPortal.transform;
        if (!_rinkPortalIsHubModel) return new Bounds(t.TransformPoint(0f, 1.2f, 0.15f), FallbackAreaSize);

        var size = HubPortalModel.FieldSize;
        Vector3 local = new(Mathf.Max(size.x, 1.5f), Mathf.Max(size.y, 2.5f), 1.6f);
        Vector3 world = t.rotation * local;
        return new Bounds(t.TransformPoint(0f, local.y / 2f, 0.6f), new Vector3(Mathf.Abs(world.x), Mathf.Abs(world.y), Mathf.Abs(world.z)));
    }

    /// <summary>The boards it stands against are somewhere else now; Tick puts it up again there.</summary>
    public static void OnRinkChanged() => DestroyRinkPortal();

    private static void DestroyRinkPortal()
    {
        if (_rinkPortal != null) UnityEngine.Object.Destroy(_rinkPortal);
        _rinkPortal = null;
    }

    // ------------------------------------------------------------------ the hub's portals

    private static readonly Vector3 HubPortalPadding = new(0.8f, 0.5f, 0.8f);

    /// <summary>Makes each laid-out portal with a server id send you there. Called when the hub map is placed.</summary>
    public static void AddHubPortals(List<PortalLayout.Spoke> spokes)
    {
        TravelZones.RemoveAll(HubOwner);
        if (spokes == null) return;

        int added = 0;
        foreach (var bay in spokes.SelectMany(s => s.Bays))
        {
            added += AddHubPortal(bay, "L", bay.Left) ? 1 : 0;
            added += AddHubPortal(bay, "R", bay.Right) ? 1 : 0;
        }
        Plugin.Log($"Travel: {added} hub portals lead somewhere.");
        _ = ServerDirectory.Online();
    }

    private static bool AddHubPortal(PortalLayout.Bay bay, string side, PortalLayout.Entry entry)
    {
        if (entry == null || string.IsNullOrEmpty(entry.ServerId) || bay.Root == null) return false;

        string fieldName = $"PortalField_{bay.SpokeId}_{side}";
        var field = bay.Root.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.gameObject.name == fieldName);
        if (field == null) return false;

        string serverId = entry.ServerId;
        TravelZones.Add(new TravelZones.Zone
        {
            Owner = HubOwner,
            Area = () =>
            {
                if (field == null || !field.gameObject.activeInHierarchy) return null;
                var b = field.bounds;
                b.Expand(HubPortalPadding * 2f);
                return b;
            },
            Destination = () => ServerDirectory.ById(serverId),
            Color = PortalDecor.TypeColor(entry.Type),
        });
        return true;
    }

    /// <summary>The hub map went away.</summary>
    public static void ClearHubPortals() => TravelZones.RemoveAll(HubOwner);

    // ------------------------------------------------------------------ /portalfx

    private static void Preview(string effect) => TravelCountdown.Preview();

    public static void Teardown()
    {
        _rinkPortalOffered = false;
        DestroyRinkPortal();
        HubPortalModel.Teardown();
        TravelRunner.Teardown();
    }
}
