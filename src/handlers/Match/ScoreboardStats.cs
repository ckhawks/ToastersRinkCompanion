using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Decorates the in-game tab scoreboard rows: a match-star badge in front of the username
/// and the single-goalie [SG] tag after it (see SingleGoalieTag).
///
/// b1235 also injected a "SOG/SV%" column fed by PlayerStatsStore. b1494's scoreboard is a
/// Table with native ShotsOnGoal and SavePercentage columns, so that column is no longer
/// injected.
/// </summary>
public static class ScoreboardStats
{
    private const string StarLabelName = "TRC_StarLabel";

    private static readonly FieldInfo PlayerRowsField = AccessTools.Field(typeof(UIScoreboard), "playerRows");

    public static void ResetHeaders()
    {
        // Strip our decorations; the scoreboard rows survive a disconnect.
        ForEachRow((player, row) => Undecorate(row));
    }

    /// <summary>
    /// Re-decorate all players on the scoreboard so our badges update.
    /// </summary>
    public static void RefreshAllPlayers()
    {
        try
        {
            ForEachRow(DecorateRow);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[ScoreboardStats] Error refreshing all players: {e}");
        }
    }

    /// <summary>
    /// Calls action for every player row the scoreboard currently holds. Rows exist once the
    /// view has rendered and persist while it is hidden.
    /// </summary>
    public static void ForEachRow(System.Action<Player, VisualElement> action)
    {
        var scoreboard = UiViews.Get<UIScoreboard>();
        if (scoreboard == null || !scoreboard.IsInitialized || PlayerRowsField == null) return;
        var rows = PlayerRowsField.GetValue(scoreboard) as TableRows<Player>;
        if (rows == null) return;

        foreach (var player in new List<Player>(PlayerRegistry.GetPlayers(false)))
        {
            if (player == null) continue;
            if (rows.TryGetRow(player, out var row) && row != null)
                action(player, row);
        }
    }

    private static void DecorateRow(Player player, VisualElement row)
    {
        if (!MessagingHandler.connectedToToastersRink)
        {
            Undecorate(row);
            return;
        }

        // The Username cell holds PatreonIcon + UsernameLabel; the game only rewrites the
        // label text on repaint, so elements we insert here persist.
        var usernameCell = row.Q<VisualElement>("Username");
        if (usernameCell == null) return;

        // Star badge
        var starLabel = usernameCell.Q<Label>(StarLabelName);
        if (starLabel == null)
        {
            starLabel = CreateStarLabel();
            usernameCell.Insert(0, starLabel);
        }

        int starRank = modifiers.MatchStarsStore.RankBySteamId(player.SteamId);
        switch (starRank)
        {
            case 1:
                starLabel.text = "★";
                starLabel.style.color = new StyleColor(new Color32(0xFF, 0xD7, 0x00, 0xFF));
                break;
            case 2:
                starLabel.text = "★";
                starLabel.style.color = new StyleColor(new Color32(0xED, 0xED, 0xED, 0xFF));
                break;
            case 3:
                starLabel.text = "★";
                starLabel.style.color = new StyleColor(new Color32(0xCD, 0x7F, 0x32, 0xFF));
                break;
            default:
                starLabel.text = "";
                break;
        }

        SingleGoalieTag.DecorateUsernameCell(player, usernameCell);
    }

    private static void Undecorate(VisualElement row)
    {
        row.Q<Label>(StarLabelName)?.RemoveFromHierarchy();
        SingleGoalieTag.RemoveTag(row);
    }

    private static Label CreateStarLabel()
    {
        var label = new Label("");
        label.name = StarLabelName;
        label.style.fontSize = 16;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.unityTextAlign = TextAnchor.MiddleCenter;
        label.style.minWidth = 18;
        label.style.width = 18;
        label.style.paddingLeft = 2;
        label.style.paddingRight = 2;
        GlyphFont.ApplyStarFont(label);
        return label;
    }

    /// <summary>
    /// UIScoreboard.Render reconciles the rows from PlayerRegistry whenever the scoreboard is
    /// visible and dirty (player spawned, stats or team changed, ...). Re-decorate after it.
    /// </summary>
    [HarmonyPatch(typeof(UIScoreboard), "Render")]
    public static class RenderPatch
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            try
            {
                ForEachRow(DecorateRow);
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[ScoreboardStats] Error in Render postfix: {e}");
            }
        }
    }
}
