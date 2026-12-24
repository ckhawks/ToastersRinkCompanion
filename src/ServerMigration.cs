using System.Collections;
using UnityEngine;

namespace ToastersRinkCompanion;

// Handles a server-pushed "migrate_server" command: the server we're on is being
// drained (e.g. for a restart), so connect to the destination server. Puck's
// ConnectionManager.Client_StartClient handles the disconnect-from-current +
// reconnect-to-target handoff natively (it queues a pendingConnection, disconnects,
// and ClientStopped auto-connects to the pending target). Reached via ServerJoinRequested.
public static class ServerMigration
{
    // The pending delayed connect runs on the game's UIManager, which outlives the plugin.
    private static MonoBehaviour _host;
    private static Coroutine _pending;

    public static void Handle(MessagingHandler.MigrateServerPayload payload)
    {
        if (payload == null || string.IsNullOrEmpty(payload.ip) || payload.port <= 0)
        {
            Plugin.LogError("Received invalid migrate_server payload; ignoring.");
            return;
        }

        string dest = string.IsNullOrEmpty(payload.serverName) ? "another server" : payload.serverName;
        Toast.Show($"This server is restarting — moving you to {dest}...", 6f);
        Plugin.Log($"Migrating to {dest} ({payload.ip}:{payload.port})");

        ushort port = (ushort)payload.port;

        // Give the toast a moment to render before we tear the connection down. Fall back
        // to an instant connect if we can't get a coroutine host.
        var host = GameSingleton<UIManager>.Instance;
        if (host != null)
        {
            Teardown(); // a second migrate command replaces the first
            _host = host;
            _pending = host.StartCoroutine(MigrateAfterDelay(payload.ip, port));
        }
        else
            Connect(payload.ip, port);
    }

    private static IEnumerator MigrateAfterDelay(string ip, ushort port)
    {
        yield return new WaitForSeconds(1.25f);
        _pending = null;
        _host = null;
        Connect(ip, port);
    }

    /// <summary>
    /// Cancel a migration that is still waiting on its delay. Called on plugin disable.
    /// </summary>
    public static void Teardown()
    {
        if (_host != null && _pending != null)
        {
            try { _host.StopCoroutine(_pending); }
            catch (System.Exception e) { Plugin.LogError($"ServerMigration: failed to cancel pending migration: {e.Message}"); }
        }
        _pending = null;
        _host = null;
    }

    private static void Connect(string ip, ushort port)
    {
        // ConnectionManager.OnServerJoinRequested -> Client_StartClient (b1494 request event).
        EventManager.Trigger(new ServerJoinRequested(ip, port));
    }
}
