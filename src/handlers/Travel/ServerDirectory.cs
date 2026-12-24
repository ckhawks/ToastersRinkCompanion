using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The Toaster's Rink servers PuckStats lists (the same list as the F3 Servers tab), kept for a minute,
/// for travel: the hub with the lowest ping, or a server by its id.
/// </summary>
public static class ServerDirectory
{
    private const string ServersApiUrl = "https://puckstats.io/api/servers";
    private const float CacheSeconds = 60f;
    private const int PingTimeoutMs = 1500;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static List<Server> _servers;
    private static float _fetchedAt = -1000f;

    [Serializable]
    public class Server
    {
        public string server_id;
        public string server_name;
        public string location;
        public string ip;
        public int port;
        public string region;
        public string module;
        public string status;

        [JsonIgnore] public int Ping = -1;

        public string Describe() =>
            Ping >= 0 ? $"{server_name} ({location}, {Ping} ms)" : $"{server_name} ({location})";
    }

    [Serializable]
    private class Response
    {
        public Data data;
    }

    [Serializable]
    private class Data
    {
        public List<Server> servers;
    }

    public static async Task<List<Server>> Online()
    {
        if (_servers == null || UnityEngine.Time.unscaledTime - _fetchedAt > CacheSeconds)
        {
            string json = await Http.GetStringAsync(ServersApiUrl);
            var response = JsonConvert.DeserializeObject<Response>(json);
            _servers = response?.data?.servers ?? new List<Server>();
            _fetchedAt = UnityEngine.Time.unscaledTime;
        }
        return _servers.Where(s => s.status == "online" && !string.IsNullOrEmpty(s.ip) && s.port > 0).ToList();
    }

    /// <summary>The online hub with the lowest ping, or null when no hub is up.</summary>
    public static async Task<Server> NearestHub()
    {
        var hubs = (await Online()).Where(s => s.module == "hub").ToList();
        if (hubs.Count == 0) return null;

        var pings = await Task.WhenAll(hubs.Select(h => MeasurePing(h.ip)));
        for (int i = 0; i < hubs.Count; i++) hubs[i].Ping = pings[i];

        return hubs
            .OrderBy(h => h.Ping < 0 ? int.MaxValue : h.Ping)
            .ThenBy(h => h.server_name)
            .First();
    }

    public static async Task<Server> ById(string serverId)
    {
        if (string.IsNullOrEmpty(serverId)) return null;
        return (await Online()).FirstOrDefault(s => string.Equals(s.server_id, serverId, StringComparison.OrdinalIgnoreCase));
    }

    public static void Connect(Server server)
    {
        Plugin.Log($"Travel: joining {server.server_name} ({server.ip}:{server.port})");
        EventManager.Trigger(new ServerJoinRequested(server.ip, (ushort)server.port, ""));
    }

    private static Task<int> MeasurePing(string ip)
    {
        return Task.Run(() =>
        {
            try
            {
                var reply = new System.Net.NetworkInformation.Ping().Send(ip, PingTimeoutMs);
                return reply.Status == System.Net.NetworkInformation.IPStatus.Success ? (int)reply.RoundtripTime : -1;
            }
            catch
            {
                return -1;
            }
        });
    }
}
