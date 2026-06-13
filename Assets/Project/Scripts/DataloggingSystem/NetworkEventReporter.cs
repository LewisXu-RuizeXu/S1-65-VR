using Unity.Netcode;
using UnityEngine;

public class NetworkEventReporter : NetworkBehaviour
{
    public static NetworkEventReporter Instance { get; private set; }

    private void Awake()
    {
        Instance = this;
    }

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

        LogEventServerRpc(clientId, serverTimestamp, eventType, objectName, eventDetail);
    }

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

    public void ReportPickup()
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsClient ||
            !NetworkManager.Singleton.IsListening)
            return;

        ReportPickupServerRpc(NetworkManager.Singleton.LocalClientId);
    }

    [ServerRpc(RequireOwnership = false)]
    private void ReportPickupServerRpc(ulong clientId)
    {
        if (HostDataManager.Instance == null) return;

        HostDataManager.Instance.RecordPickup(clientId);
    }
}