using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Lays out the portal hub's spokes for a list of servers. The hub bundle has spokes named
/// PortalSpoke_&lt;id&gt;, each holding one bay (PortalBay_&lt;id&gt;, two portal slots) with its step marker
/// (PortalBayStep_&lt;id&gt;), an end cap (PortalEnd_&lt;id&gt;) and its capacity in bays (PortalCapacity_&lt;id&gt;_&lt;n&gt;).
///
/// Servers are grouped into halls: North America and Europe get one each, every other region shares a
/// third (packed two to a bay whatever their region). The biggest hall takes the spoke with the most
/// capacity, and so on; a hall longer than its spoke's capacity simply makes that spoke longer. Each
/// spoke then clones its bay along the step once per bay it needs, moves its end cap after the last one,
/// switches off unused slots (objects ending _L or _R) and shows the hanging hall sign (PortalRegion*)
/// only on the first bay.
///
/// A copy of Suite's gamemodes/hub/PortalLayout.cs. Suite runs it for the colliders and Companion for what players see; both get the same
/// sorted list (Suite sends it in hub_map), so the layouts match.
/// </summary>
public static class PortalLayout
{
    private static readonly string[] RegionOrder = { "NA", "SA", "EU", "OCE", "ASIA" };
    private static readonly string[] TypeOrder = { "chaos", "standard", "competitive", "training", "events" };

    public class Entry
    {
        public string Region;
        public string City;
        public string Type;
        public string Name;
        /// <summary>Short code shown on the portal's sign (TR-CHI1); filled in by Sort when not given.</summary>
        public string Code;
        /// <summary>PuckStats server id the portal sends you to; empty for a portal that goes nowhere.</summary>
        public string ServerId = "";

        /// <summary>"region|city|type|name", optionally followed by "|code" and "|serverId"</summary>
        public static Entry Parse(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            var parts = line.Split('|');
            if (parts.Length < 4) return null;
            return new Entry
            {
                Region = parts[0].Trim().ToUpperInvariant(),
                City = parts[1].Trim(),
                Type = parts[2].Trim(),
                Name = parts[3].Trim(),
                Code = parts.Length > 4 ? parts[4].Trim() : "",
                ServerId = parts.Length > 5 ? parts[5].Trim() : "",
            };
        }

        public string Encode() => $"{Region}|{City}|{Type}|{Name}|{Code}|{ServerId}";
    }

    public class Bay
    {
        public string SpokeId;
        public Transform Root;
        public string Region;
        public bool RegionStart;
        public Entry Left;
        public Entry Right;
    }

    public class Spoke
    {
        public string Id;
        public Transform Root;
        public int Capacity;
        /// <summary>The hall's key: NA, EU or INTL.</summary>
        public string Hall = "";
        /// <summary>The regions whose servers are in it, in gallery order.</summary>
        public List<string> Regions = new();
        public List<Bay> Bays = new();
    }

    /// <summary>Which hall a region's servers go in.</summary>
    public static string HallOf(string region) => region == "NA" || region == "EU" ? region : "INTL";

    /// <summary>Parses and sorts (region, city, type, name) and fills in missing codes per city.</summary>
    public static List<Entry> Sort(IEnumerable<string> lines)
    {
        var sorted = lines.Select(Entry.Parse).Where(e => e != null)
            .OrderBy(e => Rank(RegionOrder, e.Region)).ThenBy(e => e.Region, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.City, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => Rank(TypeOrder, e.Type.ToLowerInvariant())).ThenBy(e => e.Type, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var perCity = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in sorted)
        {
            perCity.TryGetValue(e.City, out int n);
            perCity[e.City] = ++n;
            if (string.IsNullOrEmpty(e.Code)) e.Code = $"TR-{CityCode(e.City)}{n}";
        }
        return sorted;
    }

    private static int Rank(string[] order, string value)
    {
        int i = Array.IndexOf(order, value);
        return i < 0 ? order.Length : i;
    }

    private static string CityCode(string city)
    {
        switch (city.ToLowerInvariant())
        {
            case "chicago": return "CHI";
            case "new york": return "NYC";
            case "los angeles": return "LAX";
            case "dallas": return "DAL";
            case "seattle": return "SEA";
            case "frankfurt": return "FRA";
            case "london": return "LON";
            case "stockholm": return "STO";
            case "sydney": return "SYD";
            case "sao paulo": return "SAO";
            case "singapore": return "SIN";
        }
        var letters = new string(city.Where(char.IsLetter).ToArray()).ToUpperInvariant();
        return letters.Length >= 3 ? letters.Substring(0, 3) : letters.PadRight(3, 'X');
    }

    /// <summary>Builds the spokes in a freshly placed hub. Call before anything collects its colliders or renderers.</summary>
    public static List<Spoke> Apply(GameObject hub, IList<Entry> sorted)
    {
        var spokes = new List<Spoke>();
        foreach (var t in hub.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("PortalSpoke_", StringComparison.Ordinal)) continue;
            var spoke = new Spoke { Id = t.name.Substring("PortalSpoke_".Length), Root = t };
            foreach (Transform child in t)
            {
                if (!child.name.StartsWith("PortalCapacity_", StringComparison.Ordinal)) continue;
                int.TryParse(child.name.Substring(child.name.LastIndexOf('_') + 1), out spoke.Capacity);
            }
            spokes.Add(spoke);
        }
        if (spokes.Count == 0) return spokes;
        spokes = spokes.OrderByDescending(s => s.Capacity).ThenBy(s => s.Id, StringComparer.Ordinal).ToList();

        // Halls with their entries, in sorted order (so a hall's regions stay in gallery order).
        var halls = new List<(string Hall, List<Entry> Entries)>();
        foreach (var e in sorted)
        {
            string hall = HallOf(e.Region);
            int i = halls.FindIndex(h => h.Hall == hall);
            if (i < 0)
            {
                halls.Add((hall, new List<Entry>()));
                i = halls.Count - 1;
            }
            halls[i].Entries.Add(e);
        }

        // Biggest hall to the roomiest spoke; any extra halls to whichever has the most room left.
        var used = spokes.ToDictionary(s => s.Id, _ => 0);
        var free = new List<Spoke>(spokes);
        foreach (var (hall, entries) in halls.OrderByDescending(h => h.Entries.Count).ThenBy(h => h.Hall, StringComparer.Ordinal))
        {
            int need = (entries.Count + 1) / 2;
            var spoke = free.Count > 0 ? free[0] : spokes.OrderByDescending(s => s.Capacity - used[s.Id]).First();
            free.Remove(spoke);
            if (spoke.Hall.Length == 0) spoke.Hall = hall;
            used[spoke.Id] += need;
            foreach (var r in entries.Select(e => e.Region).Distinct())
                if (!spoke.Regions.Contains(r)) spoke.Regions.Add(r);
            for (int i = 0; i < entries.Count; i += 2)
            {
                spoke.Bays.Add(new Bay
                {
                    SpokeId = spoke.Id,
                    Region = hall,
                    // The sign over the spoke's mouth names its first hall; a hanging sign only marks
                    // where another hall's servers start further along the same spoke.
                    RegionStart = i == 0 && spoke.Bays.Count > 0,
                    Left = entries[i],
                    Right = i + 1 < entries.Count ? entries[i + 1] : null,
                });
            }
        }
        foreach (var spoke in spokes)
        {
            if (spoke.Bays.Count == 0) spoke.Bays.Add(new Bay { SpokeId = spoke.Id, Region = "" });
            Grow(spoke);
        }
        return spokes;
    }

    private static void Grow(Spoke spoke)
    {
        var bay = Child(spoke.Root, "PortalBay_" + spoke.Id);
        var end = Child(spoke.Root, "PortalEnd_" + spoke.Id);
        var step = bay != null ? Child(bay, "PortalBayStep_" + spoke.Id) : null;
        if (bay == null || step == null) return;

        // The step in the bay's parent's space, so it holds whatever axis conversion the import applied.
        Vector3 worldStep = step.position - bay.position;
        Vector3 localStep = bay.parent != null ? bay.parent.InverseTransformVector(worldStep) : worldStep;

        spoke.Bays[0].Root = bay;
        for (int i = 1; i < spoke.Bays.Count; i++)
        {
            var clone = UnityEngine.Object.Instantiate(bay.gameObject, bay.parent);
            clone.name = $"PortalBay_{spoke.Id}_{i}";
            clone.transform.localPosition = bay.localPosition + localStep * i;
            clone.transform.localRotation = bay.localRotation;
            clone.transform.localScale = bay.localScale;
            spoke.Bays[i].Root = clone.transform;
        }
        if (end != null) end.localPosition += localStep * (spoke.Bays.Count - 1);
        MergeFloor(spoke, end);

        foreach (var b in spoke.Bays)
        {
            SetSlot(b.Root, "_L", b.Left != null);
            SetSlot(b.Root, "_R", b.Right != null);
            foreach (Transform child in b.Root)
            {
                if (child.name.StartsWith("PortalRegion", StringComparison.Ordinal))
                    child.gameObject.SetActive(b.RegionStart);
            }
        }
    }

    /// <summary>
    /// One box collider for the whole hall floor in place of each bay's own slab (and the end alcove's),
    /// so pucks and skates crossing from bay to bay meet no edge to catch on.
    /// </summary>
    private static void MergeFloor(Spoke spoke, Transform end)
    {
        var floors = new List<MeshCollider>();
        foreach (var b in spoke.Bays)
            foreach (var c in b.Root.GetComponentsInChildren<MeshCollider>(true))
                if (c.gameObject.name.StartsWith("COL_Ice_PortalBay_", StringComparison.Ordinal)) floors.Add(c);
        if (end != null)
            foreach (var c in end.GetComponentsInChildren<MeshCollider>(true))
                if (c.gameObject.name.StartsWith("COL_Ice_PortalEnd_", StringComparison.Ordinal)) floors.Add(c);
        bool any = false;
        var box = new Bounds();
        foreach (var c in floors)
        {
            if (c.sharedMesh == null) continue;
            var mb = c.sharedMesh.bounds;
            var m = c.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var w = m.MultiplyPoint3x4(corner);
                if (!any)
                {
                    box = new Bounds(w, Vector3.zero);
                    any = true;
                }
                else box.Encapsulate(w);
            }
        }
        if (!any) return;
        var go = new GameObject("COL_Ice_PortalFloor_" + spoke.Id);
        go.transform.SetParent(spoke.Root, false);
        go.transform.position = box.center;
        go.transform.rotation = Quaternion.identity;
        var lossy = go.transform.lossyScale;
        var collider = go.AddComponent<BoxCollider>();
        collider.size = new Vector3(box.size.x / lossy.x, box.size.y / lossy.y, box.size.z / lossy.z);
        foreach (var c in floors) c.enabled = false;
    }

    private static void SetSlot(Transform bay, string suffix, bool on)
    {
        foreach (Transform child in bay)
        {
            if (child.name.EndsWith(suffix, StringComparison.Ordinal)) child.gameObject.SetActive(on);
        }
    }

    private static Transform Child(Transform root, string name)
    {
        foreach (Transform t in root)
            if (t.name == name) return t;
        return null;
    }

    public static Transform Find(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    /// <summary>A sample of the fleet, until the hub reads the live server list.</summary>
    public static readonly string[] SampleServers =
    {
        "NA|Chicago|Chaos|TR Chicago 1",
        "NA|Chicago|Chaos|TR Chicago 2",
        "NA|Chicago|Chaos|TR Chicago 3",
        "NA|Chicago|Standard|TR Chicago Standard 1",
        "NA|Chicago|Standard|TR Chicago Standard 2",
        "NA|Chicago|Training|TR Chicago Training",
        "NA|Chicago|Events|TR Events",
        "NA|New York|Chaos|TR New York 1",
        "NA|New York|Standard|TR New York 2",
        "NA|Dallas|Chaos|TR Dallas",
        "NA|Los Angeles|Chaos|TR Los Angeles 1",
        "NA|Los Angeles|Standard|TR Los Angeles 2",
        "NA|Seattle|Chaos|TR Seattle",
        "EU|Frankfurt|Chaos|TR Frankfurt 1",
        "EU|Frankfurt|Standard|TR Frankfurt 2",
        "EU|London|Chaos|TR London",
        "EU|Stockholm|Chaos|TR Stockholm",
        "OCE|Sydney|Chaos|TR Sydney",
        "SA|Sao Paulo|Chaos|TR Sao Paulo",
        "ASIA|Singapore|Chaos|TR Singapore",
    };
}
