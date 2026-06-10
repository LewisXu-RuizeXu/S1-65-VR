using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Spawns network player objects when the host starts
/// or when new clients join the session.
/// </summary>
public class PlayerSpawner : MonoBehaviour
{
    [SerializeField] private NetworkPrefabsList networkPrefabsList;
    [SerializeField] private Transform spawnPoint;

    private void Start()
    {
        if (NetworkManager.Singleton == null) return;

        NetworkManager.Singleton.OnServerStarted += OnServerStarted;
        NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;
    }

    private void OnDestroy()
    {
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnServerStarted -= OnServerStarted;
            NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
        }
    }

    /// <summary>
    /// Creates the host player's network object after
    /// the server has finished initialization.
    /// </summary>
    private void OnServerStarted()
    {
        Debug.Log("Server started, spawning host player");
        SpawnPlayerForClient(NetworkManager.Singleton.LocalClientId);
    }

    private void OnClientConnected(ulong clientId)
    {
        if (NetworkManager.Singleton.IsServer)
        {
            Debug.Log($"Client {clientId} connected, spawning player");
            SpawnPlayerForClient(clientId);
        }
    }

    /// <summary>
    /// Creates and assigns a player object for the specified client.
    /// </summary>
    private void SpawnPlayerForClient(ulong clientId)
    {
        if (NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client)
            && client.PlayerObject != null)
        {
            Debug.Log($"Client {clientId} already has a player object, skipping manual spawn");
            return;
        }

        Vector3 position = spawnPoint != null ? spawnPoint.position : Vector3.zero;
        Quaternion rotation = spawnPoint != null ? spawnPoint.rotation : Quaternion.identity;
        GameObject playerPrefab = NetworkManager.Singleton.NetworkConfig.PlayerPrefab;

        if (playerPrefab == null)
        {
            playerPrefab = Resources.Load<GameObject>("NetworkPlayer");
        }

        if (playerPrefab == null)
        {
            Debug.LogError("NetworkPlayer prefab not found. Assign PlayerPrefab on NetworkManager or place it under a Resources folder.");
            return;
        }

        GameObject playerInstance = Instantiate(
            playerPrefab,
            position,
            rotation
        );

        NetworkObject networkObject = playerInstance.GetComponent<NetworkObject>();
        if (networkObject != null)
        {
            networkObject.SpawnAsPlayerObject(clientId);
            Debug.Log($"Player spawned for client {clientId}");
        }
        else
        {
            Debug.LogError("NetworkPlayer prefab missing NetworkObject component!");
            Destroy(playerInstance);
        }
    }
}
