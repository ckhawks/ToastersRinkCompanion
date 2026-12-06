using System.Collections.Generic;
using System.Linq;

namespace ToastersRinkCompanion.compat;

/// The PlayerManager lookups that b1494 did not carry over to PlayerRegistry.
public static class PlayerLookup
{
    public static List<Player> GetSpawnedPlayers(bool includeReplay = false)
    {
        return PlayerRegistry.GetPlayers(includeReplay).Where(player => player.IsCharacterSpawned).ToList();
    }

    public static List<Player> GetSpawnedPlayersByTeam(PlayerTeam team, bool includeReplay = false)
    {
        return GetSpawnedPlayers(includeReplay).Where(player => player.Team == team).ToList();
    }

    public static Player GetPlayerByNumber(int number)
    {
        return PlayerRegistry.GetPlayers().FirstOrDefault(player => player.Number == number);
    }
}
