using System;
using ToastersRinkCompanion.handlers;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.modifiers;

/// <summary>
/// F3 tab for tuning a hub map's own lighting live (see <see cref="MapLighting"/>). Only registered when
/// lightingDebug is true in the settings file, so players never see it. "Log values" writes the current
/// knobs to the log, to bake them into the map.
/// </summary>
public static class LightingDebugTab
{
    public static void BuildContent(VisualElement parent)
    {
        var scroll = new ScrollView(ScrollViewMode.Vertical);
        scroll.style.flexGrow = 1;
        scroll.contentContainer.style.paddingLeft = 16;
        scroll.contentContainer.style.paddingRight = 20;
        scroll.contentContainer.style.paddingTop = 12;
        scroll.contentContainer.style.paddingBottom = 12;
        parent.Add(scroll);

        if (!MapLighting.Active)
        {
            scroll.Add(Note("No map with its own lighting is shown. Join the festival server."));
        }

        Header(scroll, "Light groups (intensity, range)");
        foreach (var group in MapLighting.Groups)
        {
            string g = group;
            FloatRow(scroll, g + " intensity", MapLighting.Intensity[g], 0f, 4f, v => MapLighting.Intensity[g] = v);
            if (g != "moon")
                FloatRow(scroll, g + " range", MapLighting.Range[g], 0.25f, 3f, v => MapLighting.Range[g] = v);
        }

        Header(scroll, "Moon");
        Toggle(scroll, "Moon shadows", MapLighting.MoonShadows, v => MapLighting.MoonShadows = v);
        Toggle(scroll, "Moon lights the inside", MapLighting.MoonIndoors, v => MapLighting.MoonIndoors = v);
        FloatRow(scroll, "Shadow distance", MapLighting.ShadowDistance, 20f, 200f, v => MapLighting.ShadowDistance = v);
        Toggle(scroll, "Lot and hall spot shadows (test)", MapLighting.ExtraShadows, v => MapLighting.ExtraShadows = v);

        Header(scroll, "Environment");
        FloatRow(scroll, "Ambient", MapLighting.Ambient, 0f, 4f, v => MapLighting.Ambient = v);
        Toggle(scroll, "Fog", MapLighting.Fog, v => MapLighting.Fog = v);
        FloatRow(scroll, "Fog density", MapLighting.FogDensity, 0f, 0.04f, v => MapLighting.FogDensity = v);
        FloatRow(scroll, "Stars", MapLighting.Stars, 0f, 3f, v => MapLighting.Stars = v);
        FloatRow(scroll, "Lights per object", MapLighting.PerObjectLights, 1f, 8f, v => MapLighting.PerObjectLights = Mathf.RoundToInt(v));

        var log = new Button(() => Plugin.Log(MapLighting.Describe())) { text = "Log values" };
        log.style.marginTop = 12;
        log.style.height = 30;
        log.style.backgroundColor = UIHelpers.BgButton;
        log.style.color = Color.white;
        scroll.Add(log);
    }

    private static Label Note(string text)
    {
        var label = new Label(text);
        label.style.color = UIHelpers.TextSecondary;
        label.style.whiteSpace = WhiteSpace.Normal;
        label.style.marginBottom = 8;
        return label;
    }

    private static void Header(VisualElement parent, string text)
    {
        var label = new Label(text);
        label.style.fontSize = 16;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.color = Color.white;
        label.style.marginTop = 10;
        label.style.marginBottom = 6;
        parent.Add(label);
    }

    private static VisualElement Row(VisualElement parent, string label)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.marginBottom = 4;
        row.style.paddingLeft = 8;
        row.style.paddingRight = 8;
        row.style.paddingTop = 4;
        row.style.paddingBottom = 4;
        row.style.backgroundColor = UIHelpers.BgRow;
        parent.Add(row);

        var name = new Label(label);
        name.style.color = Color.white;
        name.style.fontSize = 13;
        name.style.minWidth = 160;
        row.Add(name);
        return row;
    }

    private static void FloatRow(VisualElement parent, string label, float value, float min, float max, Action<float> set)
    {
        var row = Row(parent, label);
        var slider = new Slider(min, max) { value = value, showInputField = true };
        slider.style.flexGrow = 1;
        slider.style.minWidth = 200;
        slider.RegisterCallback<AttachToPanelEvent>(_ => UIHelpers.StyleInputField(slider));
        slider.RegisterValueChangedCallback(evt =>
        {
            set(evt.newValue);
            MapLighting.Apply();
        });
        row.Add(slider);
    }

    private static void Toggle(VisualElement parent, string label, bool value, Action<bool> set)
    {
        var row = Row(parent, label);
        var toggle = new Toggle { value = value };
        toggle.RegisterValueChangedCallback(evt =>
        {
            set(evt.newValue);
            MapLighting.Apply();
        });
        row.Add(toggle);
    }
}
