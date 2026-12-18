using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion;

public static class MOTDUI
{
    private static VisualElement _overlay;
    private static bool _isVisible;

    public static bool IsVisible => _isVisible;

    public static void Show()
    {
        if (Application.isBatchMode) return;

        var root = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (root == null)
        {
            Plugin.LogError("MOTDUI: RootVisualElement is null");
            return;
        }

        // Remove old overlay if it exists
        _overlay?.RemoveFromHierarchy();

        Build();
        root.Add(_overlay);
        _overlay.BringToFront();

        UnityEngine.Cursor.visible = true;
        UnityEngine.Cursor.lockState = CursorLockMode.None;

        _isVisible = true;
        Plugin.Log("MOTD shown.");
    }

    public static void Hide()
    {
        if (_overlay == null) return;

        _overlay.RemoveFromHierarchy();
        _overlay = null;

        // Team selection screen will be behind us - leave cursor visible
        UnityEngine.Cursor.visible = true;
        UnityEngine.Cursor.lockState = CursorLockMode.None;

        _isVisible = false;
    }

    private static void Build()
    {
        // Full-screen overlay
        _overlay = new VisualElement();
        _overlay.name = "MOTDOverlay";
        _overlay.style.position = Position.Absolute;
        _overlay.style.left = 0;
        _overlay.style.top = 0;
        _overlay.style.right = 0;
        _overlay.style.bottom = 0;
        _overlay.style.alignItems = Align.Center;
        _overlay.style.justifyContent = Justify.Center;
        _overlay.style.backgroundColor = new StyleColor(new Color(0f, 0f, 0f, 0.6f));

        // Panel
        var panel = new VisualElement();
        panel.style.width = new StyleLength(new Length(50, LengthUnit.Percent));
        panel.style.maxWidth = 700;
        panel.style.height = new StyleLength(new Length(75, LengthUnit.Percent));
        panel.style.backgroundColor = new StyleColor(new Color(0.12f, 0.12f, 0.12f, 0.97f));
        panel.style.borderTopLeftRadius = 8;
        panel.style.borderTopRightRadius = 8;
        panel.style.borderBottomLeftRadius = 8;
        panel.style.borderBottomRightRadius = 8;
        panel.style.flexDirection = FlexDirection.Column;
        panel.style.overflow = Overflow.Hidden;
        _overlay.Add(panel);

        // Header
        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.justifyContent = Justify.SpaceBetween;
        header.style.alignItems = Align.Center;
        header.style.paddingLeft = 20;
        header.style.paddingRight = 16;
        header.style.paddingTop = 14;
        header.style.paddingBottom = 14;
        header.style.backgroundColor = new StyleColor(new Color(0.08f, 0.08f, 0.08f));
        header.style.flexShrink = 0;
        panel.Add(header);

        var title = new Label("Welcome to Toaster's Rink!");
        title.style.fontSize = 22;
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        title.style.color = Color.white;
        header.Add(title);

        // Server badge cards sit outside the scroll area so they are always visible
        BuildBadgeRow(panel);

        // Scrollable content
        var scrollView = new ScrollView(ScrollViewMode.Vertical);
        scrollView.style.flexGrow = 1;
        scrollView.style.flexShrink = 1;
        scrollView.style.minHeight = 0;
        panel.Add(scrollView);

        var content = scrollView.contentContainer;
        content.style.paddingLeft = 24;
        content.style.paddingRight = 28;
        content.style.paddingTop = 16;
        content.style.paddingBottom = 20;

        // Get panel keybind display name
        string panelKeyDisplay = modifiers.SettingsTab.GetKeyDisplayName(
            Plugin.modSettings?.panelKeybind ?? "<keyboard>/f3");

        BuildKeybindCallout(content, panelKeyDisplay);

        // --- About Section ---
        BuildSectionHeader(content, "About", UIHelpers.AccentBlue);
        BuildParagraph(content,
            $"{H("Toaster's Rink")} is a Puck community focused on {H("expanding the standard Puck experience")} " +
            $"in dynamic, sometimes silly ways. Whether you're here to {H("compete")}, " +
            $"{H("train")}, or {H("vibe")} \u2014 you're welcome here.");

        // --- Features Section ---
        BuildSectionHeader(content, "Features", new Color(0.3f, 0.8f, 0.4f));

        BuildFeature(content, "Game Modifiers",
            $"{H("Vote on modifiers")} that change how the game plays \u2014 big puck, portals, speed bumps, and more.");
        BuildFeature(content, "Collectibles & Cases",
            $"{H("Earn currency")}, {H("open cases")}, and collect items with different rarities and traits. Build your collection and show it off.");
        BuildFeature(content, "Training Tools",
            $"Spawn pucks, set up cones, use the {H("passer")} and {H("goalie trainer")}. Practice your skills without needing a private server.");
        BuildFeature(content, "Community Events",
            $"{H("Rock boss fights")}, {H("daily memes")}, and whatever else the community comes up with.");

        // --- Rules Section ---
        // The rules themselves live only on puckstats.io so there is one copy to maintain
        BuildSectionHeader(content, "Rules", new Color(0.9f, 0.4f, 0.4f));
        BuildParagraph(content,
            $"By playing here you agree to the {H("Toaster's Rink rules")}. " +
            $"Report rule-breakers or appeal bans through {H("TR Modmail")} in the {H("Toaster's Rink Discord")}.");

        var rulesLinkButton = new Button(() => Application.OpenURL("https://puckstats.io/rules"));
        rulesLinkButton.text = "Read the rules";
        rulesLinkButton.style.fontSize = 12;
        rulesLinkButton.style.backgroundColor = new StyleColor(UIHelpers.BgButton);
        rulesLinkButton.style.color = new StyleColor(new Color(0.9f, 0.4f, 0.4f));
        rulesLinkButton.style.paddingLeft = 12;
        rulesLinkButton.style.paddingRight = 12;
        rulesLinkButton.style.paddingTop = 6;
        rulesLinkButton.style.paddingBottom = 6;
        rulesLinkButton.style.marginTop = 4;
        rulesLinkButton.style.marginBottom = 4;
        rulesLinkButton.style.alignSelf = Align.FlexStart;
        rulesLinkButton.style.borderTopLeftRadius = 0;
        rulesLinkButton.style.borderTopRightRadius = 0;
        rulesLinkButton.style.borderBottomLeftRadius = 0;
        rulesLinkButton.style.borderBottomRightRadius = 0;
        UIHelpers.SetBorder(rulesLinkButton, 1, new Color(0.9f, 0.4f, 0.4f, 0.3f));
        rulesLinkButton.RegisterCallback<MouseEnterEvent>(evt =>
        {
            rulesLinkButton.style.backgroundColor = new StyleColor(new Color(0.9f, 0.4f, 0.4f));
            rulesLinkButton.style.color = new StyleColor(UIHelpers.BgDark);
        });
        rulesLinkButton.RegisterCallback<MouseLeaveEvent>(evt =>
        {
            rulesLinkButton.style.backgroundColor = new StyleColor(UIHelpers.BgButton);
            rulesLinkButton.style.color = new StyleColor(new Color(0.9f, 0.4f, 0.4f));
        });
        content.Add(rulesLinkButton);

        // --- Footer / Dismiss ---
        var footer = new VisualElement();
        footer.style.flexDirection = FlexDirection.Row;
        footer.style.justifyContent = Justify.SpaceBetween;
        footer.style.alignItems = Align.Center;
        footer.style.paddingLeft = 20;
        footer.style.paddingRight = 20;
        footer.style.paddingTop = 12;
        footer.style.paddingBottom = 12;
        footer.style.backgroundColor = new StyleColor(new Color(0.08f, 0.08f, 0.08f));
        footer.style.flexShrink = 0;
        panel.Add(footer);

        var footerNote = new Label("You can view this again from the Home tab in the panel.");
        footerNote.style.fontSize = 11;
        footerNote.style.color = new StyleColor(NoteText);
        footer.Add(footerNote);

        var gotItButton = new Button(() => Hide());
        gotItButton.text = "Got it!";
        gotItButton.style.fontSize = 15;
        gotItButton.style.unityFontStyleAndWeight = FontStyle.Bold;
        gotItButton.style.unityTextAlign = TextAnchor.MiddleCenter;
        gotItButton.style.backgroundColor = new StyleColor(UIHelpers.AccentBlue);
        gotItButton.style.color = new StyleColor(Color.white);
        gotItButton.style.paddingLeft = 28;
        gotItButton.style.paddingRight = 28;
        gotItButton.style.paddingTop = 8;
        gotItButton.style.paddingBottom = 8;
        gotItButton.style.marginTop = 0;
        gotItButton.style.marginBottom = 0;
        gotItButton.style.borderTopLeftRadius = 4;
        gotItButton.style.borderTopRightRadius = 4;
        gotItButton.style.borderBottomLeftRadius = 4;
        gotItButton.style.borderBottomRightRadius = 4;

        gotItButton.RegisterCallback<MouseEnterEvent>(evt =>
        {
            gotItButton.style.backgroundColor = new StyleColor(new Color(0.5f, 0.8f, 1f));
        });
        gotItButton.RegisterCallback<MouseLeaveEvent>(evt =>
        {
            gotItButton.style.backgroundColor = new StyleColor(UIHelpers.AccentBlue);
        });
        footer.Add(gotItButton);
    }

    // --- Server Badges ---

    private enum BadgeIcon
    {
        Zap,
        Puck,
        Cone,
        Sprout,
        Bars,
        Sliders
    }

    // Dark text and icons drawn on top of the solid card colors
    private static readonly Color CardInk = new Color(0.07f, 0.07f, 0.08f);
    private static readonly Color CardInkSoft = new Color(0.07f, 0.07f, 0.08f, 0.8f);

    private static void BuildBadgeRow(VisualElement parent)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.paddingLeft = 16;
        row.style.paddingRight = 16;
        row.style.paddingTop = 14;
        row.style.paddingBottom = 4;
        row.style.flexShrink = 0;
        parent.Add(row);

        string flavor = (MessagingHandler.serverFlavor ?? "").ToLower();
        switch (flavor)
        {
            case "chaos":
                BuildBadgeCard(row, BadgeIcon.Zap, ServerBadges.Chaos, "CHAOS",
                    "All modifiers are available, and the lobby votes on what to use.");
                break;
            case "standard":
                BuildBadgeCard(row, BadgeIcon.Puck, ServerBadges.Standard, "STANDARD",
                    "Close to vanilla Puck. A few tame modifiers, but mostly regular games.");
                break;
            case "training":
                BuildBadgeCard(row, BadgeIcon.Cone, ServerBadges.Training, "PRACTICE",
                    "Warmup only. Passer, cones, goalie trainer and dummies.");
                break;
            case "":
                break;
            default:
                BuildBadgeCard(row, BadgeIcon.Puck, new Color(0.6f, 0.6f, 0.6f), flavor.ToUpper(),
                    "A custom Toaster's Rink server.");
                break;
        }

        if (MessagingHandler.serverIsNoob)
        {
            BuildBadgeCard(row, BadgeIcon.Sprout, ServerBadges.Noob, "NEW PLAYERS ONLY",
                "A place to learn the game. Experienced players should pick another server.");
        }
        else
        {
            BuildBadgeCard(row, BadgeIcon.Bars, ServerBadges.AllSkills, "ALL SKILL LEVELS",
                "Everyone of all skill levels is welcome!");
        }

        if (MessagingHandler.serverCompTweaksEnabled)
        {
            BuildBadgeCard(row, BadgeIcon.Sliders, ServerBadges.CompTweaks, "COMP TWEAKS",
                "Adjusted physics: turning, puck size, speeds and recovery.");
        }

        // No right margin on the last card
        if (row.childCount > 0)
            row[row.childCount - 1].style.marginRight = 0;
    }

    private static void BuildBadgeCard(VisualElement parent, BadgeIcon icon, Color color, string title, string description)
    {
        var card = new VisualElement();
        card.style.flexGrow = 1;
        card.style.flexBasis = 0;
        card.style.flexDirection = FlexDirection.Column;
        card.style.marginRight = 10;
        card.style.paddingLeft = 12;
        card.style.paddingRight = 12;
        card.style.paddingTop = 12;
        card.style.paddingBottom = 12;
        card.style.backgroundColor = new StyleColor(color);
        card.style.borderTopLeftRadius = 4;
        card.style.borderTopRightRadius = 4;
        card.style.borderBottomLeftRadius = 4;
        card.style.borderBottomRightRadius = 4;
        parent.Add(card);

        card.Add(BuildIcon(icon, CardInk, color, 30));

        var titleLabel = new Label(title);
        titleLabel.style.fontSize = 15;
        titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        titleLabel.style.color = new StyleColor(CardInk);
        titleLabel.style.whiteSpace = WhiteSpace.Normal;
        titleLabel.style.marginTop = 8;
        titleLabel.style.marginBottom = 4;
        card.Add(titleLabel);

        var descLabel = new Label(description);
        descLabel.style.fontSize = 12;
        descLabel.style.color = new StyleColor(CardInkSoft);
        descLabel.style.whiteSpace = WhiteSpace.Normal;
        card.Add(descLabel);
    }

    private static VisualElement BuildIcon(BadgeIcon icon, Color color, Color cutout, float size)
    {
        var el = new VisualElement();
        el.style.width = size;
        el.style.height = size;
        el.style.flexShrink = 0;
        el.generateVisualContent += ctx => DrawIcon(ctx.painter2D, icon, color, cutout, el.contentRect.width / 24f);
        return el;
    }

    // Icons are authored on a 24x24 grid (y down, same as SVG) and scaled by s.
    // Cutout is the background color, used for detail lines drawn over filled shapes.
    private static void DrawIcon(Painter2D p, BadgeIcon icon, Color color, Color cutout, float s)
    {
        Vector2 P(float x, float y) => new Vector2(x * s, y * s);

        p.fillColor = color;
        p.strokeColor = color;
        p.lineWidth = 2f * s;
        p.lineCap = LineCap.Round;
        p.lineJoin = LineJoin.Round;

        switch (icon)
        {
            case BadgeIcon.Zap:
                p.BeginPath();
                p.MoveTo(P(13f, 2f));
                p.LineTo(P(3f, 14f));
                p.LineTo(P(12f, 14f));
                p.LineTo(P(11f, 22f));
                p.LineTo(P(21f, 10f));
                p.LineTo(P(12f, 10f));
                p.ClosePath();
                p.Fill();
                break;

            case BadgeIcon.Puck:
            {
                const float k = 0.5523f;
                p.BeginPath();
                p.MoveTo(P(3f, 9f));
                p.LineTo(P(3f, 15f));
                p.BezierCurveTo(P(3f, 15f + 3.5f * k), P(12f - 9f * k, 18.5f), P(12f, 18.5f));
                p.BezierCurveTo(P(12f + 9f * k, 18.5f), P(21f, 15f + 3.5f * k), P(21f, 15f));
                p.LineTo(P(21f, 9f));
                p.BezierCurveTo(P(21f, 9f - 3.5f * k), P(12f + 9f * k, 5.5f), P(12f, 5.5f));
                p.BezierCurveTo(P(12f - 9f * k, 5.5f), P(3f, 9f - 3.5f * k), P(3f, 9f));
                p.ClosePath();
                p.Fill();

                // Front edge of the top face
                p.strokeColor = cutout;
                p.lineWidth = 1.5f * s;
                p.BeginPath();
                p.MoveTo(P(3f, 9f));
                p.BezierCurveTo(P(3f, 9f + 3.5f * k), P(12f - 9f * k, 12.5f), P(12f, 12.5f));
                p.BezierCurveTo(P(12f + 9f * k, 12.5f), P(21f, 9f + 3.5f * k), P(21f, 9f));
                p.Stroke();
                break;
            }

            case BadgeIcon.Cone:
                FillRect(p, P(3f, 19f), P(21f, 19f), P(21f, 21.5f), P(3f, 21.5f));
                FillRect(p, P(7f, 19f), P(10.5f, 3f), P(13.5f, 3f), P(17f, 19f));

                // Reflective stripes
                p.strokeColor = cutout;
                p.lineWidth = 2f * s;
                p.lineCap = LineCap.Butt;
                p.BeginPath();
                p.MoveTo(P(9.2f, 9f));
                p.LineTo(P(14.8f, 9f));
                p.MoveTo(P(8.1f, 14f));
                p.LineTo(P(15.9f, 14f));
                p.Stroke();
                break;

            case BadgeIcon.Sprout:
                p.BeginPath();
                p.MoveTo(P(12f, 21f));
                p.LineTo(P(12f, 11f));
                p.MoveTo(P(7f, 21f));
                p.LineTo(P(17f, 21f));
                p.Stroke();

                p.BeginPath();
                p.MoveTo(P(12f, 14f));
                p.BezierCurveTo(P(12f, 9f), P(8f, 6f), P(3f, 6f));
                p.BezierCurveTo(P(3f, 11f), P(7f, 14f), P(12f, 14f));
                p.ClosePath();
                p.Fill();

                p.BeginPath();
                p.MoveTo(P(12f, 11f));
                p.BezierCurveTo(P(12f, 6f), P(15f, 3f), P(21f, 3f));
                p.BezierCurveTo(P(21f, 8f), P(17f, 11f), P(12f, 11f));
                p.ClosePath();
                p.Fill();
                break;

            case BadgeIcon.Bars:
                FillRect(p, P(3f, 15f), P(8f, 15f), P(8f, 21f), P(3f, 21f));
                FillRect(p, P(9.5f, 10f), P(14.5f, 10f), P(14.5f, 21f), P(9.5f, 21f));
                FillRect(p, P(16f, 4f), P(21f, 4f), P(21f, 21f), P(16f, 21f));
                break;

            case BadgeIcon.Sliders:
                p.BeginPath();
                p.MoveTo(P(3f, 6f));
                p.LineTo(P(21f, 6f));
                p.MoveTo(P(3f, 12f));
                p.LineTo(P(21f, 12f));
                p.MoveTo(P(3f, 18f));
                p.LineTo(P(21f, 18f));
                p.Stroke();

                FillRect(p, P(6f, 3f), P(10f, 3f), P(10f, 9f), P(6f, 9f));
                FillRect(p, P(13f, 9f), P(17f, 9f), P(17f, 15f), P(13f, 15f));
                FillRect(p, P(8f, 15f), P(12f, 15f), P(12f, 21f), P(8f, 21f));
                break;
        }
    }

    private static void FillRect(Painter2D p, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        p.BeginPath();
        p.MoveTo(a);
        p.LineTo(b);
        p.LineTo(c);
        p.LineTo(d);
        p.ClosePath();
        p.Fill();
    }

    // --- Builder Helpers ---

    /// <summary>Wraps text in a highlight color tag (white) for use in muted-base-color labels.</summary>
    // Lighter than the panel-wide UIHelpers greys, which were hard to read at MOTD sizes
    private static readonly Color BodyText = new Color(0.74f, 0.74f, 0.76f);
    private static readonly Color NoteText = new Color(0.6f, 0.6f, 0.62f);

    private static string H(string text) => $"<color=#FFFFFF>{text}</color>";

    private static void BuildSectionHeader(VisualElement parent, string text, Color color)
    {
        var label = new Label(text);
        label.style.fontSize = 17;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.color = new StyleColor(color);
        label.style.marginTop = 16;
        label.style.marginBottom = 8;
        parent.Add(label);
    }

    private static void BuildParagraph(VisualElement parent, string text)
    {
        var label = new Label(text);
        label.enableRichText = true;
        label.style.fontSize = 14;
        label.style.color = new StyleColor(BodyText);
        label.style.whiteSpace = WhiteSpace.Normal;
        label.style.marginBottom = 8;
        parent.Add(label);
    }

    private static void BuildKeybindCallout(VisualElement parent, string keyDisplay)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.paddingLeft = 14;
        row.style.paddingRight = 14;
        row.style.paddingTop = 12;
        row.style.paddingBottom = 12;
        row.style.marginBottom = 4;
        row.style.backgroundColor = new StyleColor(new Color(0.4f, 0.7f, 1f, 0.12f));
        UIHelpers.SetBorder(row, 1, new Color(0.4f, 0.7f, 1f, 0.5f));
        row.style.borderTopLeftRadius = 4;
        row.style.borderTopRightRadius = 4;
        row.style.borderBottomLeftRadius = 4;
        row.style.borderBottomRightRadius = 4;
        parent.Add(row);

        var keycap = new Label(keyDisplay);
        keycap.style.fontSize = 20;
        keycap.style.unityFontStyleAndWeight = FontStyle.Bold;
        keycap.style.unityTextAlign = TextAnchor.MiddleCenter;
        keycap.style.color = new StyleColor(CardInk);
        keycap.style.backgroundColor = new StyleColor(UIHelpers.AccentBlue);
        keycap.style.minWidth = 48;
        keycap.style.paddingLeft = 10;
        keycap.style.paddingRight = 10;
        keycap.style.paddingTop = 6;
        keycap.style.paddingBottom = 6;
        keycap.style.marginRight = 14;
        keycap.style.flexShrink = 0;
        keycap.style.borderTopLeftRadius = 4;
        keycap.style.borderTopRightRadius = 4;
        keycap.style.borderBottomLeftRadius = 4;
        keycap.style.borderBottomRightRadius = 4;
        row.Add(keycap);

        var text = new Label($"Press {H(keyDisplay)} to open the {H("Toaster's Rink panel")}: vote on modifiers, open cases and use training tools.");
        text.enableRichText = true;
        text.style.fontSize = 14;
        text.style.color = new StyleColor(BodyText);
        text.style.whiteSpace = WhiteSpace.Normal;
        text.style.flexShrink = 1;
        row.Add(text);
    }
    private static void BuildFeature(VisualElement parent, string title, string description)
    {
        var container = new VisualElement();
        container.style.marginBottom = 10;
        container.style.paddingLeft = 12;
        container.style.borderLeftWidth = 3;
        container.style.borderLeftColor = new StyleColor(new Color(0.3f, 0.8f, 0.4f));
        parent.Add(container);

        var titleLabel = new Label(title);
        titleLabel.style.fontSize = 14;
        titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        titleLabel.style.color = new StyleColor(UIHelpers.TextPrimary);
        titleLabel.style.marginBottom = 2;
        container.Add(titleLabel);

        var descLabel = new Label(description);
        descLabel.enableRichText = true;
        descLabel.style.fontSize = 13;
        descLabel.style.color = new StyleColor(BodyText);
        descLabel.style.whiteSpace = WhiteSpace.Normal;
        container.Add(descLabel);
    }
}
