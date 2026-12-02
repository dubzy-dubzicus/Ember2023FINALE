using System.Text.Json;
using asdfasdf.APIs;

namespace asdfasdf;

[Serializable]
public class LoggedInUser
{
    public string token { get; set; }
    public int id { get; set; }
    public List<OutfitSaveRequest> outfits { get; set; }
    public BulkAccount account { get; set; }
    public int currentStatusVisibility { get; set; }
    public int deviceClass { get; set; }
    public string appVersion { get; set; } = "20230405";
    public Heartbeat heartbeat { get; set; }
    public RoomInstance currentInstance { get; set; }
    public List<PlayerSetting> ps { get; set; }

    private static readonly object PersistLock = new();

    public void UpdateHeartbeat()
    {
        heartbeat = new()
        {
            appVersion = string.IsNullOrWhiteSpace(appVersion) ? "20230405" : appVersion,
            deviceClass = deviceClass,
            errorCode = 0,
            isOnline = true,
            playerId = id,
            roomInstance = null,
            statusVisibility = currentStatusVisibility,
            vrMovementMode = 0
        };

        if (currentInstance != null)
        {
            heartbeat.roomInstance = currentInstance;
        }

        // Concurrent heartbeat/matchmake requests can otherwise collide on the
        // same file and surface as 500s that look like dropped presence.
        lock (PersistLock)
        {
            File.WriteAllText("ServerData/LoggedInUsers.json", JsonSerializer.Serialize(Auth.currentUsers));
        }
    }
}