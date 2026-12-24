using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Client-side detection of the single goalie and [SG] tag on the tab scoreboard.
/// Mirrors the server logic: exactly one goalie spawned = single goalie.
/// </summary>
public static class SingleGoalieTag
{
    /// <summary>
    /// Returns the single goalie player if exactly one non-replay goalie is spawned,
    /// the DisableSingleGoalie modifier is not active, and we're on a Toaster's Rink server.
    /// </summary>
    public static Player GetSingleGoalie()
    {
        if (!MessagingHandler.connectedToToastersRink) return null;

        // Training flavor: each net is independent, single-goalie logic does not apply.
        if (string.Equals(MessagingHandler.serverFlavor, "training", System.StringComparison.OrdinalIgnoreCase))
            return null;

        // Check if the DisableSingleGoalie modifier is active
        if (modifiers.ModifierRegistry.ActiveModifiers.Exists(m => m.key == "disablesinglegoalie"))
            return null;

        var players = PlayerLookup.GetSpawnedPlayers();
        if (players == null) return null;

        Player foundGoalie = null;
        int goalieCount = 0;

        foreach (var player in players)
        {
            if (player == null) continue;
            if (player.IsReplay) continue;
            if (player.Role == PlayerRole.Goalie)
            {
                goalieCount++;
                foundGoalie = player;
                if (goalieCount > 1) return null;
            }
        }

        return goalieCount == 1 ? foundGoalie : null;
    }

    /// <summary>
    /// Append " [SG]" to the username label on the tab scoreboard for the single goalie.
    /// Called by ScoreboardStats for each row after the b1494 scoreboard repaints.
    /// </summary>
    public static void DecorateUsernameCell(Player player, VisualElement usernameCell)
    {
        try
        {
            Label usernameLabel = usernameCell.Q<Label>("UsernameLabel");
            if (usernameLabel == null) return;

            // Remove any previous SG label we injected
            RemoveTag(usernameCell);

            Player singleGoalie = GetSingleGoalie();
            if (singleGoalie != null && singleGoalie == player)
            {
                // Clone UsernameLabel's USS classes so font weight/line-height match
                var sgLabel = new Label("SG");
                sgLabel.name = "TRC_SGLabel";
                foreach (var cls in usernameLabel.GetClasses())
                    sgLabel.AddToClassList(cls);
                sgLabel.style.color = new StyleColor(new Color(1f, 0.8f, 0f)); // gold
                sgLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                sgLabel.style.marginLeft = 16;

                // Font size: 2pt smaller than the username. Read from resolvedStyle
                // (valid once the scoreboard has been rendered at least once).
                float refFontSize = usernameLabel.resolvedStyle.fontSize;
                if (refFontSize > 2f)
                    sgLabel.style.fontSize = refFontSize - 2f;

                // Insert as a sibling right after the username label.
                var parent = usernameLabel.parent;
                if (parent != null)
                {
                    int idx = parent.IndexOf(usernameLabel);
                    parent.Insert(idx + 1, sgLabel);
                }
                else
                {
                    usernameCell.Add(sgLabel);
                }
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[SingleGoalieTag] Error decorating scoreboard row: {e}");
        }
    }

    public static void RemoveTag(VisualElement element)
    {
        element?.Q<Label>("TRC_SGLabel")?.RemoveFromHierarchy();
    }

    /// <summary>Plugin disable: strips every [SG] label we injected into the game's UI.</summary>
    public static void Teardown()
    {
        try
        {
            var root = UiViews.Root;
            if (root == null) return;

            foreach (var label in root.Query<Label>("TRC_SGLabel").ToList())
                label.RemoveFromHierarchy();
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[SingleGoalieTag] Teardown failed: {e.Message}");
        }
    }
}
