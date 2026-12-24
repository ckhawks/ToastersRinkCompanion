using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Dresses the portal hub once PortalLayout has grown its halls:
/// - each portal's field, light trims, landing plate and lamp take its server type's colour, and its
///   overhead sign shows the region icon, the code, the type and city, and who is playing;
/// - each hall's floor lines and hanging sign take the hall's colour; the sign over its mouth and the
///   panel in its end wall show its regions' silhouettes;
/// - PortalFx keeps the fields moving and drifts motes out of them, and petals fall from the cherry.
/// Region icon materials come from the bundle's PortalIconLibrary (Tex_icon_na and so on).
/// </summary>
public static class PortalDecor
{
    private const int TextSortingOrder = -50;
    private static readonly Color Muted = new(0.55f, 0.58f, 0.63f);

    public static Color TypeColor(string type)
    {
        switch ((type ?? "").ToLowerInvariant())
        {
            case "chaos": return new Color(1f, 0.42f, 0.18f);
            case "standard": return new Color(0.3f, 0.6f, 1f);
            case "competitive": return new Color(0.75f, 0.4f, 1f);
            case "training": return new Color(0.3f, 0.95f, 0.55f);
            case "events": return new Color(1f, 0.8f, 0.2f);
            default: return new Color(0.4f, 0.9f, 0.95f);
        }
    }

    public static Color HallColor(string hall)
    {
        switch ((hall ?? "").ToUpperInvariant())
        {
            case "NA": return new Color(0.55f, 0.75f, 1f);
            case "EU": return new Color(0.6f, 0.95f, 0.8f);
            default: return new Color(1f, 0.8f, 0.6f);
        }
    }

    public static string RegionName(string region)
    {
        switch ((region ?? "").ToUpperInvariant())
        {
            case "NA": return "NORTH AMERICA";
            case "EU": return "EUROPE";
            case "SA": return "SOUTH AMERICA";
            case "OCE": return "OCEANIA";
            case "ASIA": return "ASIA";
            default: return (region ?? "").ToUpperInvariant();
        }
    }

    public static void Apply(GameObject hub, List<PortalLayout.Spoke> spokes)
    {
        if (spokes == null || spokes.Count == 0) return;
        try
        {
            var font = ResolveFont();
            var icons = IconMaterials(hub);
            var fx = hub.AddComponent<PortalFx>();
            int bays = 0;
            foreach (var spoke in spokes)
            {
                var hallColor = HallColor(spoke.Hall);
                string hallName = spoke.Regions.Count == 0 ? "" : string.Join("  ·  ", spoke.Regions.ConvertAll(RegionName));

                // Over the mouth: the regions' icons, then the hall's name.
                var mouth = Label(spoke.Root, "PortalSpokeSign_" + spoke.Id, "PortalSpokeSignFacing_" + spoke.Id, null, font,
                    hallName, hallColor, 9.0f, 0.6f, TextAlignmentOptions.Center, FontStyles.Bold, 1.0f);
                if (mouth != null) IconsAndText(mouth, icons, spoke.Regions, 0.82f, 0.35f, null);

                // End wall: the regions' silhouettes, large, in the hall's colour.
                var endAnchor = Find(spoke.Root, "PortalEndIcon_" + spoke.Id);
                var endFacing = Find(spoke.Root, "PortalEndIconFacing_" + spoke.Id);
                if (endAnchor != null && endFacing != null)
                {
                    var holder = new GameObject("PortalEndIcons");
                    holder.transform.SetParent(endAnchor, false);
                    holder.transform.rotation = Quaternion.LookRotation(endAnchor.position - endFacing.position, Vector3.up);
                    EndIcons(holder.transform, icons, spoke.Regions, hallColor);
                }
                TintNamed(spoke.Root, "PortalGlow_End_", "Portal_Accent", hallColor, 2.2f);

                foreach (var bay in spoke.Bays)
                {
                    if (bay.Root == null) continue;
                    bays++;
                    TintNamed(bay.Root, "PortalGlow_Floor_", "Portal_Accent", hallColor, 1.6f);
                    TintNamed(bay.Root, "PortalRegionGlow_", "Portal_Accent", hallColor, 2.4f);
                    DressSlot(bay.Root, spoke.Id, "L", bay.Left, font, icons, fx);
                    DressSlot(bay.Root, spoke.Id, "R", bay.Right, font, icons, fx);
                    if (!bay.RegionStart) continue;
                    foreach (var tag in new[] { "A", "B" })
                    {
                        var sign = Label(bay.Root, $"PortalRegionLabel_{spoke.Id}_{tag}", $"PortalRegionLabelFacing_{spoke.Id}_{tag}", null, font,
                            hallName, hallColor, spoke.Regions.Count > 1 ? 4.6f : 6.0f, 0.8f, TextAlignmentOptions.Center, FontStyles.Bold, 0f);
                        if (sign != null) IconsAndText(sign, icons, spoke.Regions, 0.95f, 0.35f, null);
                    }
                }
            }
            var cherry = Find(hub.transform, "FEAT_cherry_canopy");
            if (cherry != null) fx.AddPetals(cherry.position);
            // The fishing garden's maples (rooms/fishing_garden.py marks each canopy's centre).
            foreach (var t in hub.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("FEAT_leaf_canopy_", System.StringComparison.Ordinal)) fx.AddLeaves(t.position);
            var toast = Find(hub.transform, "FEAT_toaster_fx");
            if (toast != null) fx.AddSparkles(toast.position);
            var jets = Find(hub.transform, "FEAT_fountain_jets");
            if (jets != null) fx.AddFountain(jets.position, 2.0f, 8);
            Plugin.Log($"PortalDecor: {bays} bays in {spokes.Count} halls dressed.");
        }
        catch (Exception e)
        {
            Plugin.LogError($"PortalDecor: {e}");
        }
    }

    private static void DressSlot(Transform bay, string spokeId, string side, PortalLayout.Entry entry, TMP_FontAsset font,
        Dictionary<string, Material> icons, PortalFx fx)
    {
        if (entry == null) return;
        string tag = spokeId + "_" + side;
        var color = TypeColor(entry.Type);

        // The portal itself in its type's colour.
        foreach (var r in bay.GetComponentsInChildren<Renderer>(true))
        {
            string n = r.gameObject.name;
            if (n == "PortalField_" + tag)
            {
                foreach (var m in r.materials)
                {
                    if (m.name.IndexOf("Tex_portal_field", StringComparison.Ordinal) < 0) continue;
                    SetColor(m, color, 1.6f);
                    fx.AddField(m, color);
                }
            }
            else if (n == "PortalGlow_" + tag)
            {
                foreach (var m in r.materials)
                    if (m.name.IndexOf("Portal_Accent", StringComparison.Ordinal) >= 0) SetColor(m, color, 2.6f);
            }
        }
        foreach (var light in bay.GetComponentsInChildren<Light>(true))
        {
            if (light.gameObject.name.EndsWith("_slot_" + tag, StringComparison.Ordinal)) light.color = Color.Lerp(Color.white, color, 0.75f);
        }

        // Overhead sign: icon at the left, then code, type and city, players.
        string hex = ColorUtility.ToHtmlStringRGB(color);
        var (players, cap) = MockPlayers(entry);
        string countColor = players >= cap ? "F06050" : players > 0 ? "5AD278" : "8A93A0";
        var sign = Label(bay, "PortalSign_" + tag, "PortalSignFacing_" + tag, null, font,
            $"<b><color=#{hex}>{entry.Code}</color></b>\n" +
            $"<size=46%>{entry.Type.ToUpperInvariant()}  <color=#8A93A0>·</color>  {entry.City}</size>\n" +
            $"<size=40%><color=#{countColor}>{players}/{cap}</color> <color=#8A93A0>playing</color></size>",
            new Color(0.92f, 0.94f, 0.97f), 2.5f, 0.95f, TextAlignmentOptions.Center, FontStyles.Normal, 0.45f);
        if (sign != null) IconsAndText(sign, icons, new List<string> { entry.Region }, 0.8f, 0.18f, color);

        // The code again, quiet, on the landing plate.
        Label(bay, "PortalTitle_" + tag, "PortalTitleFacing_" + tag, "PortalTitleUp_" + tag, font,
            entry.Code, new Color(color.r, color.g, color.b, 0.55f), 2.4f, 0.34f, TextAlignmentOptions.Center, FontStyles.Bold, 0f);

        var field = Find(bay, "PortalField_" + tag);
        var title = Find(bay, "PortalTitle_" + tag);
        var fr = field != null ? field.GetComponent<Renderer>() : null;
        if (fr != null && title != null)
        {
            Vector3 centre = fr.bounds.center;
            Vector3 outward = title.position - centre;
            outward.y = 0f;
            fx.AddMotes(centre, outward.normalized, fr.bounds.size, color);
        }
    }

    /// <summary>Text on a portal's overhead screen, as the hub's portals have (the warmup portal on hockey servers).</summary>
    public static void Sign(Transform root, string tag, string text, Color color)
    {
        Label(root, "PortalSign_" + tag, "PortalSignFacing_" + tag, null, ResolveFont(),
            text, color, 2.5f, 0.95f, TextAlignmentOptions.Center, FontStyles.Normal, 0f);
    }

    private static void TintNamed(Transform root, string prefix, string material, Color color, float emission)
    {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!r.gameObject.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            foreach (var m in r.materials)
                if (m.name.IndexOf(material, StringComparison.Ordinal) >= 0) SetColor(m, color, emission);
        }
    }

    public static void SetColor(Material m, Color color, float emission)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        if (m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color * emission);
        }
    }

    /// <summary>The region icon materials from the bundle's hidden PortalIconLibrary, by region key.</summary>
    private static Dictionary<string, Material> IconMaterials(GameObject hub)
    {
        var result = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        var lib = Find(hub.transform, "PortalIconLibrary");
        if (lib == null) return result;
        var r = lib.GetComponent<Renderer>();
        if (r != null)
        {
            foreach (var m in r.sharedMaterials)
            {
                if (m == null) continue;
                int i = m.name.IndexOf("Tex_icon_", StringComparison.Ordinal);
                if (i < 0) continue;
                string key = m.name.Substring(i + "Tex_icon_".Length).Split(' ')[0];
                result[key] = m;
            }
        }
        lib.gameObject.SetActive(false);
        return result;
    }

    /// <summary>
    /// Centres [icons][gap][text] on the label's anchor as one group: the text is measured as rendered
    /// (after auto-sizing), so the icons sit right beside it however long the name is.
    /// </summary>
    private static void IconsAndText(GameObject label, Dictionary<string, Material> icons, List<string> regions,
        float iconSize, float gap, Color? tint)
    {
        var shown = regions.FindAll(icons.ContainsKey);
        var tmp = label.GetComponentInChildren<TextMeshPro>();
        float textW = 0f;
        if (tmp != null)
        {
            tmp.ForceMeshUpdate();
            textW = tmp.textBounds.size.x;
            if (float.IsNaN(textW) || textW < 0f) textW = 0f;
        }
        float spacing = iconSize * 1.08f;
        float iconsW = shown.Count == 0 ? 0f : iconSize + (shown.Count - 1) * spacing;
        float between = shown.Count > 0 && textW > 0f ? gap : 0f;
        float start = -(iconsW + between + textW) / 2f;
        if (tmp != null)
        {
            // Measure from the text's own centre, so its offset inside the box doesn't move it.
            float boundsCentre = tmp.textBounds.center.x;
            tmp.transform.localPosition = new Vector3(start + iconsW + between + textW / 2f - boundsCentre, 0f, 0f);
        }
        IconRow(label.transform, icons, shown, new Vector3(start + iconSize / 2f, 0f, 0f), iconSize, spacing, tint);
    }

    /// <summary>The end wall's hexagon: one region fills it; several sit in a triangle (or a row of two).</summary>
    private static void EndIcons(Transform holder, Dictionary<string, Material> icons, List<string> regions, Color tint)
    {
        var shown = regions.FindAll(icons.ContainsKey);
        if (shown.Count == 1)
        {
            IconRow(holder, icons, shown, Vector3.zero, 5.0f, 0f, tint);
            return;
        }
        float size = shown.Count == 2 ? 2.9f : 2.6f;
        var spots = shown.Count == 2
            ? new[] { new Vector3(-1.45f, 0f, 0f), new Vector3(1.45f, 0f, 0f) }
            : new[] { new Vector3(0f, 1.05f, 0f), new Vector3(-1.4f, -1.05f, 0f), new Vector3(1.4f, -1.05f, 0f) };
        for (int i = 0; i < shown.Count && i < spots.Length; i++)
            IconRow(holder, icons, new List<string> { shown[i] }, spots[i], size, 0f, tint);
    }

    /// <summary>A row of region icons as quads under `parent` (facing like the text), the first centred on `start`.</summary>
    private static void IconRow(Transform parent, Dictionary<string, Material> icons, List<string> regions, Vector3 start,
        float size, float spacing, Color? tint = null)
    {
        int i = 0;
        foreach (var region in regions)
        {
            if (!icons.TryGetValue(region, out var mat)) continue;
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "PortalIcon_" + region;
            UnityEngine.Object.Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = start + new Vector3(i * spacing, 0f, -0.002f);
            quad.transform.localRotation = Quaternion.identity;
            quad.transform.localScale = new Vector3(size, size, 1f);
            var r = quad.GetComponent<MeshRenderer>();
            r.sharedMaterial = IconMaterial(mat, tint ?? new Color(0.93f, 0.95f, 1f));
            r.sortingOrder = TextSortingOrder;
            i++;
        }
    }

    private static readonly Dictionary<string, Material> _iconCache = new();

    /// <summary>
    /// The icon's silhouette (its texture's alpha) drawn see-through in `tint`, so only the continent
    /// shows on the sign, with no square behind it.
    /// </summary>
    private static Material IconMaterial(Material source, Color tint)
    {
        string key = source.name + "|" + ColorUtility.ToHtmlStringRGBA(tint);
        if (_iconCache.TryGetValue(key, out var cached) && cached != null) return cached;
        var tex = source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap") : source.mainTexture;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null || tex == null) return source;
        var m = new Material(shader) { name = "PortalIcon" };
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", new Color(tint.r * 1.4f, tint.g * 1.4f, tint.b * 1.4f, 1f));
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3000;
        _iconCache[key] = m;
        return m;
    }

    /// <summary>Placeholder player counts until the hook-up pass reads the live servers.</summary>
    private static (int players, int cap) MockPlayers(PortalLayout.Entry entry)
    {
        int cap;
        switch (entry.Type.ToLowerInvariant())
        {
            case "chaos": cap = 32; break;
            case "events": cap = 40; break;
            case "training": cap = 16; break;
            default: cap = 24; break;
        }
        int h = 0;
        foreach (char ch in entry.Name) h = h * 31 + ch;
        return (Math.Abs(h) % (cap + 1), cap);
    }

    /// <summary>
    /// Text at the empty `anchor`, readable from the side of `facing` (a point in front of it). With `up`
    /// the text's top points toward that empty (text lying on the floor); otherwise toward the sky.
    /// `shift` moves the text right along its own line (to leave room for icons on the left).
    /// </summary>
    private static GameObject Label(Transform root, string anchor, string facing, string up, TMP_FontAsset font,
        string text, Color color, float width, float height, TextAlignmentOptions align, FontStyles style, float shift)
    {
        var a = Find(root, anchor);
        var f = Find(root, facing);
        if (a == null || f == null) return null;
        Vector3 forward = a.position - f.position;
        Vector3 upDir = Vector3.up;
        if (up != null)
        {
            var u = Find(root, up);
            if (u != null) upDir = u.position - a.position;
        }

        var go = new GameObject("PortalText");
        go.transform.SetParent(a, false);
        go.transform.position = a.position;
        go.transform.rotation = Quaternion.LookRotation(forward, upDir);
        if (font == null || string.IsNullOrEmpty(text)) return go;

        var textGo = new GameObject("Text");
        textGo.transform.SetParent(go.transform, false);
        textGo.transform.localPosition = new Vector3(shift, 0f, 0f);
        var tmp = textGo.AddComponent<TextMeshPro>();
        tmp.font = font;
        tmp.rectTransform.sizeDelta = new Vector2(width, height);
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 0.1f;
        tmp.fontSizeMax = height * 10f;
        tmp.alignment = align;
        tmp.fontStyle = style;
        tmp.color = color;
        tmp.richText = true;
        tmp.text = text;
        var renderer = textGo.GetComponent<MeshRenderer>();
        if (renderer != null) renderer.sortingOrder = TextSortingOrder;
        return go;
    }

    private static Transform Find(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    /// <summary>The collectibles bundle's TMP font (the one the mod ships), as MemeDisplay uses.</summary>
    private static TMP_FontAsset ResolveFont()
    {
        try
        {
            collectibles.CollectiblePrefabs.InitializeTextPrefab();
            var prefab = collectibles.CollectiblePrefabs.billboardTextPrefab;
            if (prefab != null)
            {
                var source = prefab.GetComponentInChildren<TMP_Text>(true);
                if (source != null && source.font != null) return source.font;
            }
        }
        catch (Exception e)
        {
            Plugin.LogError($"PortalDecor: could not load the collectibles font: {e.Message}");
        }
        try
        {
            if (TMP_Settings.defaultFontAsset != null) return TMP_Settings.defaultFontAsset;
        }
        catch (Exception)
        {
            // No TMP settings in this build.
        }
        Plugin.LogError("PortalDecor: no TMP font available, portal labels will be missing");
        return null;
    }
}

/// <summary>
/// The hub's motion: each portal field's texture drifts and breathes while its glow pulses, soft motes
/// drift out of the fields, and petals fall slowly from the cherry's canopy.
/// </summary>
public class PortalFx : MonoBehaviour
{
    private struct Field
    {
        public Material Material;
        public Color Color;
        public float Phase;
    }

    private readonly List<Field> _fields = new();
    private static Material _moteMaterial;
    private static Material _petalMaterial;
    private static bool _shaderMissing;

    public void AddField(Material m, Color color)
    {
        _fields.Add(new Field { Material = m, Color = color, Phase = _fields.Count * 1.7f });
    }

    public void AddMotes(Vector3 centre, Vector3 outward, Vector3 size, Color color)
    {
        var mat = ParticleMaterial(ref _moteMaterial, "PortalMote", additive: true);
        if (mat == null || outward.sqrMagnitude < 0.01f) return;

        var go = new GameObject("PortalMotes");
        go.transform.SetParent(transform, true);
        go.transform.position = centre + outward * 0.1f;
        go.transform.rotation = Quaternion.LookRotation(outward, Vector3.up);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 5f;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.13f);
        main.startColor = new Color(Mathf.Lerp(color.r, 1f, 0.3f), Mathf.Lerp(color.g, 1f, 0.3f), Mathf.Lerp(color.b, 1f, 0.3f), 1f);
        main.gravityModifier = -0.02f;
        main.maxParticles = 70;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = ps.emission;
        emission.rateOverTime = 14f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(Mathf.Max(size.x, size.z) * 0.8f, size.y * 0.85f, 0.05f);
        FadeInOut(ps);
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.25f;
        noise.frequency = 0.4f;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = mat;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        ps.Play();
    }

    /// <summary>Petals drifting down and turning from the canopy, centred on `canopy`.</summary>
    public void AddPetals(Vector3 canopy)
    {
        var mat = ParticleMaterial(ref _petalMaterial, "CherryPetal", additive: false);
        if (mat == null) return;
        var go = new GameObject("CherryPetals");
        go.transform.SetParent(transform, true);
        go.transform.position = canopy;
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 10f;
        main.loop = true;
        main.prewarm = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(9f, 13f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.05f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.11f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.72f, 0.82f), 0f), new GradientColorKey(new Color(1f, 0.93f, 0.95f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        main.startColor = new ParticleSystem.MinMaxGradient(g) { mode = ParticleSystemGradientMode.RandomColor };
        main.gravityModifier = 0.012f;
        main.maxParticles = 220;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = ps.emission;
        emission.rateOverTime = 14f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 5.5f;
        shape.radiusThickness = 1f;
        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.35f;
        noise.frequency = 0.25f;
        noise.scrollSpeed = 0.2f;
        FadeInOut(ps);
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = mat;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        ps.Play();
    }

    /// <summary>Maple leaves, red to gold, drifting down and turning from a canopy centred on `canopy`; fewer and a little heavier than the petals.</summary>
    public void AddLeaves(Vector3 canopy)
    {
        var mat = ParticleMaterial(ref _petalMaterial, "CherryPetal", additive: false);
        if (mat == null) return;
        var go = new GameObject("MapleLeaves");
        go.transform.SetParent(transform, true);
        go.transform.position = canopy;
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 10f;
        main.loop = true;
        main.prewarm = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 12f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.05f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var g = new Gradient();
        g.SetKeys(new[]
            {
                new GradientColorKey(new Color(0.75f, 0.12f, 0.05f), 0f),
                new GradientColorKey(new Color(0.85f, 0.35f, 0.06f), 0.5f),
                new GradientColorKey(new Color(0.9f, 0.6f, 0.12f), 1f),
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        main.startColor = new ParticleSystem.MinMaxGradient(g) { mode = ParticleSystemGradientMode.RandomColor };
        main.gravityModifier = 0.02f;
        main.maxParticles = 120;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = ps.emission;
        emission.rateOverTime = 6f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 3.5f;
        shape.radiusThickness = 1f;
        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.35f;
        noise.frequency = 0.25f;
        noise.scrollSpeed = 0.2f;
        FadeInOut(ps);
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = mat;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        ps.Play();
    }

    /// <summary>White and warm sparkles drifting up and around the floating toaster.</summary>
    public void AddSparkles(Vector3 centre)
    {
        var mat = ParticleMaterial(ref _moteMaterial, "PortalMote", additive: true);
        if (mat == null) return;
        var go = new GameObject("ToasterSparkles");
        go.transform.SetParent(transform, true);
        go.transform.position = centre;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.97f, 0.9f), new Color(1f, 0.7f, 0.35f));
        main.gravityModifier = -0.05f;
        main.maxParticles = 260;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = ps.emission;
        emission.rateOverTime = 60f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 3.2f;
        FadeInOut(ps);
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.4f;
        noise.frequency = 0.6f;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = mat;
        ps.Play();
    }

    /// <summary>A ring of arcing water jets round the fountain's pedestal, falling back into the basin.</summary>
    public void AddFountain(Vector3 water, float radius, int jets)
    {
        var mat = ParticleMaterial(ref _moteMaterial, "PortalMote", additive: true);
        if (mat == null) return;
        for (int i = 0; i < jets; i++)
        {
            float a = Mathf.PI * 2f * i / jets;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var go = new GameObject("FountainJet");
            go.transform.SetParent(transform, true);
            go.transform.position = water + dir * radius;
            // Aim up and in, so the arc lands near the pedestal.
            go.transform.rotation = Quaternion.LookRotation((Vector3.up * 2.2f - dir).normalized, Vector3.up);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.75f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4.2f, 4.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
            main.startColor = new Color(0.75f, 0.9f, 1f, 0.8f);
            main.gravityModifier = 1f;
            main.maxParticles = 80;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = 70f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 2f;
            shape.radius = 0.02f;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = mat;
            ps.Play();
        }
    }

    private static void FadeInOut(ParticleSystem ps)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.12f), new GradientAlphaKey(0.9f, 0.85f), new GradientAlphaKey(0f, 1f) });
        col.color = gradient;
    }

    private static Material ParticleMaterial(ref Material cache, string name, bool additive)
    {
        if (cache != null || _shaderMissing) return cache;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
        {
            _shaderMissing = true;
            Plugin.LogError("PortalFx: no URP particle shader in this build; no motes or petals.");
            return null;
        }
        var m = new Material(shader) { name = name };
        m.SetTexture("_BaseMap", additive ? SoftDot() : Petal());
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", additive ? 2f : 0f);
        m.SetFloat("_SrcBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.SrcAlpha));
        m.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3000;
        cache = m;
        return m;
    }

    private static Texture2D SoftDot()
    {
        const int n = 32;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f;
                float dy = (y + 0.5f) / n * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
            }
        }
        tex.Apply();
        return tex;
    }

    /// <summary>A petal: a soft-edged teardrop, white (tinted by the particle colour).</summary>
    private static Texture2D Petal()
    {
        const int n = 32;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f;
                float v = (y + 0.5f) / n * 2f - 1f;
                // Wider toward the top, pinched at the bottom.
                float halfWidth = 0.55f * Mathf.Sqrt(Mathf.Clamp01((v + 1f) / 2f)) * (1f - v * v * 0.3f);
                float edge = halfWidth - Mathf.Abs(u);
                float inside = Mathf.Clamp01(edge * 12f) * Mathf.Clamp01((1f - Mathf.Abs(v)) * 8f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, inside));
            }
        }
        tex.Apply();
        return tex;
    }

    private void Update()
    {
        float t = Time.time;
        foreach (var f in _fields)
        {
            if (f.Material == null) continue;
            float scale = 1f + 0.05f * Mathf.Sin(t * 0.6f + f.Phase);
            var offset = new Vector2(
                0.035f * Mathf.Sin(t * 0.17f + f.Phase) - (scale - 1f) / 2f,
                0.035f * Mathf.Cos(t * 0.13f + f.Phase * 0.7f) - (scale - 1f) / 2f);
            if (f.Material.HasProperty("_BaseMap"))
            {
                f.Material.SetTextureScale("_BaseMap", new Vector2(scale, scale));
                f.Material.SetTextureOffset("_BaseMap", offset);
            }
            if (f.Material.HasProperty("_EmissionColor"))
                f.Material.SetColor("_EmissionColor", f.Color * (1.4f + 0.4f * Mathf.Sin(t * 1.3f + f.Phase)));
        }
    }
}
