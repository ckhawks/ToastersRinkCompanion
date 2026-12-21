using HarmonyLib;

namespace ToastersRinkCompanion.net;

/// <summary>
/// Keeps this client's synced-position range (see <see cref="SyncRange"/>) the same as the server's.
///
/// The hub tells every joining client its range (hub_map, wideSync). When that differs from the range
/// this client connected with, the client switches on the spot and acknowledges (hub_range_ack); the
/// server then sends it a full copy of every object (Server_ForceSynchronizeClientId), so nothing
/// decoded with the old range survives, including objects at rest, which are otherwise never re-sent.
/// No reconnect. The switch lands during the join, before the player has spawned.
///
/// Servers known to be wide are remembered in ModSettings.wideSyncServers and used from the first
/// packet on the next connect, which avoids even that brief mismatch.
/// </summary>
public static class WideSyncClient
{
    private static string _endpoint;

    [HarmonyPatch(typeof(ConnectionManager), nameof(ConnectionManager.Client_StartClient))]
    public static class StartClientPatch
    {
        [HarmonyPrefix]
        public static void Prefix(string ipAddress, ushort port)
        {
            _endpoint = $"{ipAddress}:{port}";
            bool wide = Plugin.modSettings?.wideSyncServers?.Contains(_endpoint) == true;
            SyncRange.SetWide(wide);
            Plugin.Log($"Sync range for {_endpoint}: {(wide ? "wide (hub)" : "standard")}");
            if (wide) Plugin.Log(SyncRange.SelfTest());
        }
    }

    /// <summary>Called with the server's wideSync flag from hub_map.</summary>
    public static void OnServerRange(bool serverWide)
    {
        if (serverWide == SyncRange.IsWide) return;

        SyncRange.SetWide(serverWide);
        Plugin.Log($"Sync range switched to {(serverWide ? "wide (hub)" : "standard")} to match {_endpoint}; asking for a full resync.");
        JsonMessageRouter.SendMessage("hub_range_ack", 0, new { wide = serverWide });

        if (_endpoint == null) return;
        var list = Plugin.modSettings.wideSyncServers;
        bool changed = serverWide ? !list.Contains(_endpoint) : list.Remove(_endpoint);
        if (serverWide && changed) list.Add(_endpoint);
        if (changed) Plugin.modSettings.Save();
    }
}
