using UnityEngine;

namespace ToastersRinkCompanion.modifiers;

/// <summary>
/// Colors for server flavor and server trait badges, shared by the MOTD,
/// server browser and modifier list so they stay in sync.
/// </summary>
public static class ServerBadges
{
    public static readonly Color Chaos = new(1f, 0.6f, 0.1f);
    public static readonly Color Standard = new(0.3f, 0.5f, 1f);
    public static readonly Color Training = new(0.3f, 0.8f, 0.4f);
    public static readonly Color Noob = new(0.25f, 0.85f, 0.8f);
    public static readonly Color AllSkills = new(0.8f, 0.82f, 0.86f);
    public static readonly Color CompTweaks = new(0.7f, 0.5f, 1f);

    public static Color FlavorColor(string flavor)
    {
        return (flavor ?? "").ToLower() switch
        {
            "chaos" => Chaos,
            "standard" => Standard,
            "training" => Training,
            _ => UIHelpers.TextMuted
        };
    }
}
