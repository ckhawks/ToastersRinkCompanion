using System;
using System.Linq;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The hub's own portal (arch, glow trims and moving field), lifted out of the hub map bundle so a
/// hockey server's warmup portal looks like the ones in the hub. The map is placed once, off to the
/// side and inactive, its first portal is kept as a template and the rest is destroyed.
///
/// The template's origin is the foot of the field, with forward pointing out of the field toward
/// whoever walks up to it.
/// </summary>
public static class HubPortalModel
{
    private const string MapName = "concrete";
    private static readonly Color FieldColor = PortalDecor.TypeColor("");

    private static GameObject _template;
    private static string _tag;
    private static bool _failed;

    /// <summary>Width and height of the field, for the area you stand in.</summary>
    public static Vector2 FieldSize { get; private set; }

    /// <summary>A new portal at that spot, or null when the hub bundle isn't there.</summary>
    public static GameObject Spawn(Vector3 position, Quaternion rotation)
    {
        var template = Template();
        if (template == null) return null;

        var portal = UnityEngine.Object.Instantiate(template, position, rotation);
        portal.name = "TRC_HubPortal";
        portal.SetActive(true);

        var fx = portal.AddComponent<PortalFx>();
        Renderer field = null;
        foreach (var r in portal.GetComponentsInChildren<Renderer>(true))
        {
            string n = r.gameObject.name;
            if (n.StartsWith("PortalField_", StringComparison.Ordinal))
            {
                field = r;
                foreach (var m in r.materials)
                {
                    if (m.name.IndexOf("Tex_portal_field", StringComparison.Ordinal) < 0) continue;
                    PortalDecor.SetColor(m, FieldColor, 1.6f);
                    fx.AddField(m, FieldColor);
                }
            }
            else if (n.StartsWith("PortalGlow_", StringComparison.Ordinal))
            {
                foreach (var m in r.materials)
                    if (m.name.IndexOf("Portal_Accent", StringComparison.Ordinal) >= 0) PortalDecor.SetColor(m, FieldColor, 2.6f);
            }
        }
        if (field != null) fx.AddMotes(field.bounds.center, portal.transform.forward, field.bounds.size, FieldColor);
        string hex = ColorUtility.ToHtmlStringRGB(FieldColor);
        PortalDecor.Sign(portal.transform, _tag,
            $"<b><color=#{hex}>HUB</color></b>\n<size=46%>Toaster's Rink Hub</size>\n<size=40%><color=#8A93A0>Stand here to go</color></size>",
            new Color(0.92f, 0.94f, 0.97f));
        return portal;
    }

    private static GameObject Template()
    {
        if (_template != null || _failed) return _template;
        _failed = true;

        var bundle = HubMapDisplay.Bundle(MapName);
        var prefab = bundle != null ? bundle.LoadAllAssets<GameObject>().FirstOrDefault() : null;
        if (prefab == null)
        {
            Plugin.LogError($"Travel: hub_{MapName} isn't there, so the warmup portal uses the old teleporter.");
            return null;
        }

        // Placed under an inactive parent so none of the map's scripts, lights or colliders wake up.
        var holder = new GameObject("TRC_HubPortalTemplate");
        holder.SetActive(false);
        UnityEngine.Object.DontDestroyOnLoad(holder);
        var map = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, holder.transform);

        var all = map.GetComponentsInChildren<Transform>(true);
        var fieldT = all.FirstOrDefault(t => t.name.StartsWith("PortalField_", StringComparison.Ordinal));
        var field = fieldT != null ? fieldT.GetComponent<Renderer>() : null;
        var fieldMesh = fieldT != null ? fieldT.GetComponent<MeshFilter>() : null;
        if (field == null || fieldMesh == null || fieldMesh.sharedMesh == null || fieldMesh.sharedMesh.normals.Length == 0)
        {
            Plugin.LogError($"Travel: hub_{MapName} has no portal field to copy.");
            UnityEngine.Object.Destroy(holder);
            return null;
        }

        string tag = fieldT.name.Substring("PortalField_".Length);
        Vector3 outward = fieldT.TransformDirection(fieldMesh.sharedMesh.normals[0]);
        outward.y = 0f;
        outward.Normalize();

        string[] keep =
        {
            "PortalArch_" + tag,
            "PortalGlow_" + tag,
            "PortalField_" + tag,
            "PortalSign_" + tag,
            "PortalSignFacing_" + tag,
        };
        var parts = all.Where(t => keep.Contains(t.name)).ToList();
        var arch = parts.Select(t => t.GetComponent<Renderer>()).Where(r => r != null).ToList();
        float floor = arch.Min(r => r.bounds.min.y);
        Vector3 foot = new(field.bounds.center.x, floor, field.bounds.center.z);

        var root = new GameObject("TRC_HubPortalModel");
        root.transform.SetParent(holder.transform, false);
        root.transform.SetPositionAndRotation(foot, Quaternion.LookRotation(outward, Vector3.up));
        foreach (var part in parts) part.SetParent(root.transform, true);

        // Field width across the portal (bounds are axis aligned, so measure along its own right).
        Vector3 right = Vector3.Cross(Vector3.up, outward);
        Vector3 size = field.bounds.size;
        FieldSize = new Vector2(Mathf.Abs(Vector3.Dot(size, new Vector3(Mathf.Abs(right.x), 0f, Mathf.Abs(right.z)))), size.y);

        root.SetActive(false);
        root.transform.SetParent(null, true);
        root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        UnityEngine.Object.DontDestroyOnLoad(root);
        UnityEngine.Object.Destroy(holder);

        foreach (var c in root.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.Destroy(c);
        HubMapDisplay.FixMaterials(root);

        _tag = tag;
        _template = root;
        _failed = false;
        Plugin.Log($"Travel: warmup portal model taken from hub_{MapName} ({tag}), field {FieldSize.x:0.0} x {FieldSize.y:0.0} m.");
        return _template;
    }

    public static void Teardown()
    {
        if (_template != null) UnityEngine.Object.Destroy(_template);
        _template = null;
        _failed = false;
    }
}
