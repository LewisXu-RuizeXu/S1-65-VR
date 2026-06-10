using Unity.Netcode;

/// <summary>
/// Client-side gateway for reporting gameplay events
/// and player actions to the host.
/// </summary>
public class NetworkEventReporter : NetworkBehaviour
{
    // Global access point for gameplay event reporting.
    public static NetworkEventReporter Instance { get; private set; }

    private void Awake()
    {
        Instance = this;
    }

    /// <summary>
    /// Sends a gameplay interaction event to the server
    /// for centralized logging.
    /// </summary>
    public void LogEvent(string eventType, string objectName, string eventDetail = "")
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsClient ||
            !NetworkManager.Singleton.IsListening)
        {
            return;
        }

        double serverTimestamp = NetworkManager.Singleton.ServerTime.Time;
        ulong clientId = NetworkManager.Singleton.LocalClientId;

        // Centralized event logging ensures that all clients
        // share a consistent server-side event timeline.
        LogEventServerRpc(clientId, serverTimestamp, eventType, objectName, eventDetail);
    }



    /// <summary>
    /// Forwards client-generated event data to the host recorder.
    /// </summary>
    [ServerRpc(RequireOwnership = false)]
    private void LogEventServerRpc(
        ulong clientId,
        double serverTimestamp,
        string eventType,
        string objectName,
        string eventDetail)
    {
        if (HostDataManager.Instance == null) return;

        HostDataManager.Instance.WriteEvent(
            clientId,
            serverTimestamp,
            eventType,
            objectName,
            eventDetail
        );
    }
    /// <summary>
    /// Reports a pickup action for player analytics.
    /// </summary>
    public void ReportPickup()
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsClient ||
            !NetworkManager.Singleton.IsListening)
            return;

        ReportPickupServerRpc(NetworkManager.Singleton.LocalClientId);
    }

    /// <summary>
    /// Updates server-side pickup statistics for the specified player.
    /// </summary>
    [ServerRpc(RequireOwnership = false)]
    private void ReportPickupServerRpc(ulong clientId)
    {
        if (HostDataManager.Instance == null) return;

        HostDataManager.Instance.RecordPickup(clientId);
    }
}