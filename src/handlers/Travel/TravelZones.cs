using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Places that send you to another server when you stand in them: the hub's portals and the warmup
/// portal to the hub on hockey servers. Standing in one starts the countdown, stepping out cancels it.
/// Only the local player is checked; the server isn't involved until the join.
/// </summary>
public static class TravelZones
{
    public class Zone
    {
        /// <summary>The area to stand in, in world space, or null while it isn't there.</summary>
        public Func<Bounds?> Area;
        public Func<Task<ServerDirectory.Server>> Destination;
        public string Owner;
        /// <summary>The portal's colour, for the screen effect.</summary>
        public Color Color = TravelCountdown.DefaultColor;
    }

    private static readonly List<Zone> Zones = new();
    private static Zone _inside;
    private static int _entry;

    public static void Add(Zone zone)
    {
        Zones.Add(zone);
        TravelRunner.Ensure();
    }

    /// <summary>Drops every zone a feature added (its map went away).</summary>
    public static void RemoveAll(string owner)
    {
        Zones.RemoveAll(z => z.Owner == owner);
        if (_inside != null && _inside.Owner == owner) Leave();
    }

    /// <summary>Called every frame by TravelRunner.</summary>
    public static void Tick()
    {
        Zone now = null;
        var body = PlayerRegistry.LocalPlayer?.PlayerBody;
        if (body != null)
        {
            Vector3 me = body.transform.position;
            foreach (var zone in Zones)
            {
                var area = zone.Area();
                if (area.HasValue && area.Value.Contains(me))
                {
                    now = zone;
                    break;
                }
            }
        }

        if (now == _inside) return;
        Leave();
        if (now != null) Enter(now);
    }

    private static void Leave()
    {
        if (_inside != null && TravelCountdown.IsRunningFor(_inside)) TravelCountdown.Cancel();
        _inside = null;
        _entry++;
    }

    private static async void Enter(Zone zone)
    {
        _inside = zone;
        int entry = ++_entry;

        ServerDirectory.Server destination;
        try
        {
            destination = await zone.Destination();
        }
        catch (Exception e)
        {
            Plugin.LogError($"Travel: couldn't look up the portal's server: {e.Message}");
            destination = null;
        }

        // Stepped out (or into another portal) while we were looking it up.
        if (entry != _entry || _inside != zone) return;

        if (destination == null)
        {
            Toast.Show("This portal's server isn't online right now.", 3f, "tr-travel");
            return;
        }

        TravelCountdown.Begin(destination, zone, zone.Color);
    }

    public static void Teardown()
    {
        Zones.Clear();
        _inside = null;
        _entry++;
    }
}

/// <summary>Runs the travel prompt, countdown and zones every frame.</summary>
public class TravelRunner : MonoBehaviour
{
    private static TravelRunner _instance;

    public static void Ensure()
    {
        if (_instance != null) return;
        var host = new GameObject("ToastersRinkCompanion.Travel");
        DontDestroyOnLoad(host);
        _instance = host.AddComponent<TravelRunner>();
    }

    private void Update()
    {
        try
        {
            TravelPrompt.Tick();
            HubTravel.Tick();
            TravelZones.Tick();
            TravelCountdown.Tick(Time.unscaledDeltaTime);
        }
        catch (Exception e)
        {
            Plugin.LogError($"Travel: {e}");
        }
    }

    public static void Teardown()
    {
        TravelPrompt.Teardown();
        TravelCountdown.Teardown();
        TravelZones.Teardown();
        if (_instance != null) Destroy(_instance.gameObject);
        _instance = null;
    }
}
