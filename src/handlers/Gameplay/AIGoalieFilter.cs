using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Client-side filtering of AI goalie bots from the scoreboard, player list, and player count.
/// AI goalies are identified by their username prefix "TotBot". Body doubles (Suite's Body Double
/// modifier) are filtered the same way, by their Steam id prefix, since they wear their owner's name.
/// </summary>
public static class AIGoalieFilter
{
    private const string BotNamePrefix = "TotBot";
    private const string DoubleSteamIdPrefix = "DOUBLE";

    public static bool IsDouble(Player player) => player.SteamId.ToString().StartsWith(DoubleSteamIdPrefix);

    /// <summary>
    /// Debug: log when any Player is added to PlayerRegistry to see if replay copies arrive.
    /// </summary>
    [HarmonyPatch(typeof(PlayerRegistry), nameof(PlayerRegistry.Add))]
    public static class DebugPlayerAddedPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Player player)
        {
            if (!MessagingHandler.connectedToToastersRink) return;
            try
            {
                string name = player.Username.ToString();
                if (name.StartsWith(BotNamePrefix))
                {
                    Debug.Log($"[AIGoalieFilter] AddPlayer: {name} clientId={player.OwnerClientId} isReplay={player.IsReplay} isCharSpawned={player.IsCharacterSpawned}");
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// Debug: log when any PlayerBody spawns for a TotBot.
    /// </summary>
    [HarmonyPatch(typeof(Player), "OnNetworkPostSpawn")]
    public static class DebugPlayerPostSpawnPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Player __instance)
        {
            if (!MessagingHandler.connectedToToastersRink) return;
            try
            {
                string name = __instance.Username.ToString();
                if (name.StartsWith(BotNamePrefix))
                {
                    Debug.Log($"[AIGoalieFilter] OnNetworkPostSpawn: {name} clientId={__instance.OwnerClientId} isReplay={__instance.IsReplay}");
                }
            }
            catch { }
        }
    }

    // Grey robot skin color for AI goalie heads
    private static readonly Color RobotSkinColor = new Color(0.55f, 0.57f, 0.60f);
    // Eye colors per team
    private static readonly Color RedEyeColor = new Color(1.0f, 0.15f, 0.1f);
    private static readonly Color BlueEyeColor = new Color(0.1f, 0.4f, 1.0f);

    // Cached reflection access to PlayerHead's private headgear list
    private static readonly FieldInfo HeadgearListField =
        typeof(PlayerHead).GetField("headgear", BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>
    /// Apply robot head/eye colors and headgear to an AI goalie's PlayerHead.
    /// Shared by both the ApplyCustomizations postfix and the TRL ApplyHeadColors postfix.
    /// </summary>
    public static void ApplyRobotAppearance(PlayerHead playerHead, Player player)
    {
        if (playerHead == null || player == null) return;

        Color eyeColor = player.Team == PlayerTeam.Red ? RedEyeColor : BlueEyeColor;

        // Remember what the head looked like before the first robot pass, so Teardown can put it back.
        var original = OriginalFor(playerHead);
        bool capture = !original.CapturedAppearance;
        original.CapturedAppearance = true;

        var renderers = playerHead.GetComponentsInChildren<MeshRenderer>(true);
        foreach (var renderer in renderers)
        {
            string rendererName = renderer.name.ToLower();

            if (rendererName == "head")
            {
                if (capture) CaptureMaterials(original, renderer);
                SetRendererColor(renderer, RobotSkinColor);
            }
            else if (rendererName == "eyes")
            {
                if (capture) CaptureMaterials(original, renderer);
                SetRendererColor(renderer, eyeColor);
                // Enable emission for a glowing effect
                foreach (var mat in renderer.materials)
                {
                    mat.EnableKeyword("_EMISSION");
                    if (mat.HasProperty("_EmissionColor"))
                        mat.SetColor("_EmissionColor", eyeColor * 1.5f);
                    if (mat.HasProperty("_EmissiveColor"))
                        mat.SetColor("_EmissiveColor", eyeColor * 1.5f);
                }
            }
            else if (rendererName == "cage")
            {
                // Hide the cage so the robot face/eyes are visible
                if (capture) original.Renderers.Add((renderer, renderer.enabled));
                renderer.enabled = false;
            }
        }
    }

    /// <summary>A bot head's state before the robot look, restored on plugin disable.</summary>
    private class RobotOriginal
    {
        public bool CapturedAppearance;
        public GameObject ActivatedHeadgear;
        public readonly List<(Renderer Renderer, bool Enabled)> Renderers = new();
        public readonly List<MaterialOriginal> Materials = new();
    }

    private class MaterialOriginal
    {
        public Material Material;
        public Color Color;
        public Color? BaseColor;
        public Color? BaseColorFactor;
        public Color? EmissionColor;
        public Color? EmissiveColor;
        public bool EmissionKeyword;
    }

    private static readonly Dictionary<PlayerHead, RobotOriginal> RobotOriginals = new();

    private static RobotOriginal OriginalFor(PlayerHead playerHead)
    {
        if (!RobotOriginals.TryGetValue(playerHead, out var original))
        {
            // Bots respawn all match long; drop heads that have since been destroyed.
            foreach (var dead in RobotOriginals.Keys.Where(head => head == null).ToList())
                RobotOriginals.Remove(dead);

            original = new RobotOriginal();
            RobotOriginals[playerHead] = original;
        }

        return original;
    }

    private static void CaptureMaterials(RobotOriginal original, MeshRenderer renderer)
    {
        foreach (var mat in renderer.materials)
        {
            if (mat == null) continue;

            original.Materials.Add(new MaterialOriginal
            {
                Material = mat,
                Color = mat.color,
                BaseColor = mat.HasProperty("_BaseColor") ? (Color?)mat.GetColor("_BaseColor") : null,
                BaseColorFactor = mat.HasProperty("baseColorFactor") ? (Color?)mat.GetColor("baseColorFactor") : null,
                EmissionColor = mat.HasProperty("_EmissionColor") ? (Color?)mat.GetColor("_EmissionColor") : null,
                EmissiveColor = mat.HasProperty("_EmissiveColor") ? (Color?)mat.GetColor("_EmissiveColor") : null,
                EmissionKeyword = mat.IsKeywordEnabled("_EMISSION"),
            });
        }
    }

    private static void RestoreRobotAppearances()
    {
        foreach (var kvp in RobotOriginals)
        {
            if (kvp.Key == null) continue;
            var original = kvp.Value;

            foreach (var m in original.Materials)
            {
                if (m.Material == null) continue;

                m.Material.color = m.Color;
                if (m.BaseColor.HasValue) m.Material.SetColor("_BaseColor", m.BaseColor.Value);
                if (m.BaseColorFactor.HasValue) m.Material.SetColor("baseColorFactor", m.BaseColorFactor.Value);
                if (m.EmissionColor.HasValue) m.Material.SetColor("_EmissionColor", m.EmissionColor.Value);
                if (m.EmissiveColor.HasValue) m.Material.SetColor("_EmissiveColor", m.EmissiveColor.Value);
                if (!m.EmissionKeyword) m.Material.DisableKeyword("_EMISSION");
            }

            foreach (var (renderer, enabled) in original.Renderers)
                if (renderer != null) renderer.enabled = enabled;

            if (original.ActivatedHeadgear != null) original.ActivatedHeadgear.SetActive(false);
        }

        RobotOriginals.Clear();
    }

    private static void SetRendererColor(MeshRenderer renderer, Color color)
    {
        foreach (var mat in renderer.materials)
        {
            mat.color = color;
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("baseColorFactor"))
                mat.SetColor("baseColorFactor", color);
        }
    }

    /// <summary>
    /// Activate a goalie headgear on the PlayerHead if none is currently active.
    /// Uses reflection to access the private headgear list and finds the first
    /// goalie-compatible headgear to enable.
    /// </summary>
    private static void ApplyGoalieHeadgear(PlayerHead playerHead)
    {
        if (HeadgearListField == null)
        {
            Debug.LogWarning("[AIGoalieFilter] HeadgearListField reflection failed");
            return;
        }

        var headgearList = HeadgearListField.GetValue(playerHead) as List<Headgear>;
        if (headgearList == null || headgearList.Count == 0)
        {
            Debug.Log($"[AIGoalieFilter] Headgear list is null or empty (count={headgearList?.Count ?? -1})");
            return;
        }

        Debug.Log($"[AIGoalieFilter] Headgear list has {headgearList.Count} entries:");
        foreach (var h in headgearList)
        {
            Debug.Log($"[AIGoalieFilter]   ID={h.ID} role={h.Role} active={h.GameObject?.activeSelf} goalie={h.IsForRole(PlayerRole.Goalie)}");
        }

        // Check if any headgear is already active
        bool anyActive = headgearList.Any(h => h.GameObject != null && h.GameObject.activeSelf);
        if (anyActive)
        {
            Debug.Log("[AIGoalieFilter] A headgear is already active, skipping");
            return;
        }

        // Find the first goalie-compatible headgear and activate it
        Headgear goalieHeadgear = headgearList.FirstOrDefault(h =>
            h.GameObject != null && h.IsForRole(PlayerRole.Goalie));

        if (goalieHeadgear != null)
        {
            goalieHeadgear.GameObject.SetActive(true);
            OriginalFor(playerHead).ActivatedHeadgear = goalieHeadgear.GameObject;
            Debug.Log($"[AIGoalieFilter] Activated goalie headgear ID={goalieHeadgear.ID}");
        }
        else
        {
            Debug.LogWarning("[AIGoalieFilter] No goalie-compatible headgear found in list");
        }
    }

    /// <summary>
    /// Register event listeners. Replaces the old PlayerBody.ApplyCustomizations
    /// Harmony postfix, which conflicted with TRL + StarPlayerGlow patching the same
    /// method (silent IL chain corruption). Using the vanilla spawn event avoids the
    /// patch stack entirely.
    /// </summary>
    public static void Setup()
    {
        ModEvents.Subscribe<PlayerBodySpawned>(OnPlayerBodySpawned);
    }

    private static void OnPlayerBodySpawned(PlayerBodySpawned message)
    {
        try
        {
            var playerBody = message.PlayerBody;
            if (playerBody == null) return;

            Player player = playerBody.Player;
            if (player == null) return;

            string name = player.Username.ToString();
            if (!name.StartsWith(BotNamePrefix)) return;

            PlayerHead playerHead = playerBody.PlayerMesh?.PlayerHead;
            if (playerHead == null)
            {
                Debug.Log($"[AIGoalieFilter] PlayerHead null for {name}, skipping appearance");
                return;
            }

            ApplyGoalieHeadgear(playerHead);
            ApplyRobotAppearance(playerHead, player);

            Debug.Log($"[AIGoalieFilter] Applied robot appearance to {name} (team={player.Team})");
        }
        catch (Exception e)
        {
            Debug.LogError($"[AIGoalieFilter] Error applying robot appearance: {e}");
        }
    }

    /// <summary>
    /// Try to patch TRL's GenderSwapper.ApplyHeadColors so our robot colors
    /// are re-applied after TRL sets skin tones (including async API callbacks).
    /// Call this during plugin init after attribute-based patches are applied.
    /// Safe to call if TRL is not installed — it will simply no-op.
    /// </summary>
    public static void TryPatchTRLHeadColors(Harmony harmony)
    {
        try
        {
            // Find TRL's GenderSwapper type across all loaded assemblies
            System.Type genderSwapperType = null;
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                genderSwapperType = asm.GetType("ToasterReskinLoader.swappers.GenderSwapper");
                if (genderSwapperType != null) break;
            }

            if (genderSwapperType == null)
            {
                Debug.Log("[AIGoalieFilter] TRL not found, skipping ApplyHeadColors patch");
                return;
            }

            var applyHeadColors = genderSwapperType.GetMethod("ApplyHeadColors",
                BindingFlags.Public | BindingFlags.Static);
            if (applyHeadColors == null)
            {
                Debug.LogWarning("[AIGoalieFilter] TRL GenderSwapper found but ApplyHeadColors method missing");
                return;
            }

            var postfix = typeof(AIGoalieFilter).GetMethod(nameof(ApplyHeadColorsPostfix),
                BindingFlags.Public | BindingFlags.Static);

            harmony.Patch(applyHeadColors, postfix: new HarmonyMethod(postfix));
            Debug.Log("[AIGoalieFilter] Patched TRL GenderSwapper.ApplyHeadColors to preserve robot appearance");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[AIGoalieFilter] Failed to patch TRL ApplyHeadColors: {e}");
        }
    }

    /// <summary>
    /// Harmony postfix for TRL's GenderSwapper.ApplyHeadColors.
    /// Re-applies robot colors after TRL has set its skin tone.
    /// </summary>
    public static void ApplyHeadColorsPostfix(PlayerHead playerHead)
    {
        try
        {
            if (playerHead == null) return;

            // Walk up the hierarchy to find the Player
            PlayerBody playerBody = playerHead.GetComponentInParent<PlayerBody>();
            Player player = playerBody?.Player;
            if (player == null) return;

            string name = player.Username.ToString();
            if (!name.StartsWith(BotNamePrefix)) return;

            ApplyRobotAppearance(playerHead, player);
            Debug.Log($"[AIGoalieFilter] Re-applied robot appearance after TRL for {name}");
        }
        catch { }
    }

    public static bool IsAIGoalie(Player player)
    {
        if (!MessagingHandler.connectedToToastersRink) return false;
        if (player == null) return false;
        try
        {
            // Don't filter replay copies - they need to be visible during replays
            if (player.IsReplay) return false;
            string username = player.Username.ToString();
            return username.StartsWith(BotNamePrefix) || player.SteamId.ToString().StartsWith(DoubleSteamIdPrefix);
        }
        catch { return false; }
    }

    /// <summary>
    /// Players without AI goalies. b1494 has no PlayerManager.GetPlayers to patch (the static
    /// PlayerRegistry getters are too small to patch reliably), so the companion's own player
    /// lists filter through this instead.
    /// </summary>
    public static List<Player> Filter(IEnumerable<Player> players)
    {
        if (players == null) return new List<Player>();
        return players.Where(p => !IsAIGoalie(p)).ToList();
    }

    private static readonly FieldInfo ScoreboardPlayerRowsField =
        AccessTools.Field(typeof(UIScoreboard), "playerRows");
    private static readonly MethodInfo ScoreboardStyleServerMethod =
        AccessTools.Method(typeof(UIScoreboard), "StyleServer");

    /// <summary>
    /// Retroactively hide any AI goalies that were added to the scoreboard
    /// before we detected this is a Toaster's Rink server.
    /// Call this right after connectedToToastersRink becomes true.
    /// </summary>
    public static void RemoveExistingAIGoalies()
    {
        try
        {
            var scoreboard = UiViews.Get<UIScoreboard>();
            if (scoreboard == null || !scoreboard.IsInitialized) return;

            InstallScoreboardFilter(scoreboard);
            (ScoreboardPlayerRowsField?.GetValue(scoreboard) as TableRows<Player>)?.Filter();
            StyleScoreboardServer(scoreboard);

            var teamSelect = UiViews.Get<UITeamSelect>();
            if (teamSelect != null && TeamSelectStyleCountsMethod != null)
                TeamSelectStyleCountsMethod.Invoke(teamSelect, null);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[AIGoalieFilter] Error removing existing AI goalies: {e}");
        }
    }

    private static readonly MethodInfo ViewMarkDirtyMethod = AccessTools.Method(typeof(UIView), "MarkDirty", Type.EmptyTypes);

    /// <summary>
    /// Plugin disable: takes the bot filter off the scoreboard, repaints the scoreboard header
    /// and team select counts with the real numbers, and puts bot heads back as they were.
    /// Run after Harmony has unpatched, so the repaints are vanilla.
    /// </summary>
    public static void Teardown()
    {
        try
        {
            var scoreboard = UiViews.Get<UIScoreboard>();
            if (scoreboard != null)
            {
                var rows = ScoreboardPlayerRowsField?.GetValue(scoreboard) as TableRows<Player>;
                rows?.SetFilter(null);
                rows?.Filter();
                ViewMarkDirtyMethod?.Invoke(scoreboard, null);
            }

            var teamSelect = UiViews.Get<UITeamSelect>();
            if (teamSelect != null)
            {
                TeamSelectStyleCountsMethod?.Invoke(teamSelect, null);
                ViewMarkDirtyMethod?.Invoke(teamSelect, null);
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[AIGoalieFilter] Scoreboard teardown failed: {e.Message}");
        }

        try { RestoreRobotAppearances(); }
        catch (Exception e)
        {
            RobotOriginals.Clear();
            Debug.LogError($"[AIGoalieFilter] Robot appearance restore failed: {e.Message}");
        }
    }

    private static void InstallScoreboardFilter(UIScoreboard scoreboard)
    {
        var rows = ScoreboardPlayerRowsField?.GetValue(scoreboard) as TableRows<Player>;
        rows?.SetFilter(player => !IsAIGoalie(player));
    }

    // Rewrites the "players/max" header with the bot-free count.
    private static void StyleScoreboardServer(UIScoreboard scoreboard)
    {
        if (!MessagingHandler.connectedToToastersRink || ScoreboardStyleServerMethod == null) return;
        int count = Filter(PlayerRegistry.GetPlayers(false)).Count;
        ScoreboardStyleServerMethod.Invoke(scoreboard, new object[] { GlobalStateManager.Server, count });
    }

    /// <summary>
    /// Hide AI goalies from the tab scoreboard. b1494's scoreboard reconciles its rows from
    /// PlayerRegistry on every repaint; its TableRows applies a row filter on each update,
    /// so installing one when the view initializes (and after each UI reload) is enough.
    /// </summary>
    [HarmonyPatch(typeof(UIScoreboard), "Initialize")]
    public static class HideFromScoreboardPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIScoreboard __instance)
        {
            try { InstallScoreboardFilter(__instance); }
            catch (Exception e) { Debug.LogError($"[AIGoalieFilter] Scoreboard filter install failed: {e.Message}"); }
        }
    }

    private static readonly MethodInfo TeamSelectStyleCountsMethod =
        AccessTools.Method(typeof(UITeamSelect), "StyleTeamCounts", Type.EmptyTypes);

    /// <summary>
    /// Leave AI goalies out of the "N PLAYERS" counts on the team select buttons. The view
    /// counts PlayerRegistry.CountPlayersByTeam, which includes them.
    /// </summary>
    [HarmonyPatch(typeof(UITeamSelect), "StyleTeamCounts", new[] { typeof(int), typeof(int) })]
    public static class TeamSelectCountPatch
    {
        [HarmonyPrefix]
        public static void Prefix(ref int blueCount, ref int redCount)
        {
            if (!MessagingHandler.connectedToToastersRink) return;
            try
            {
                foreach (Player player in PlayerRegistry.GetPlayers(false))
                {
                    if (!IsAIGoalie(player)) continue;
                    if (player.Team == PlayerTeam.Blue) blueCount--;
                    else if (player.Team == PlayerTeam.Red) redCount--;
                }
                blueCount = Math.Max(0, blueCount);
                redCount = Math.Max(0, redCount);
            }
            catch (Exception e) { Debug.LogError($"[AIGoalieFilter] Team select count fix failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// Fix the player count in the scoreboard header after each repaint.
    /// </summary>
    [HarmonyPatch(typeof(UIScoreboard), "Render")]
    public static class ScoreboardPlayerCountPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIScoreboard __instance)
        {
            try { StyleScoreboardServer(__instance); }
            catch (Exception e) { Debug.LogError($"[AIGoalieFilter] Scoreboard header restyle failed: {e.Message}"); }
        }
    }
}
