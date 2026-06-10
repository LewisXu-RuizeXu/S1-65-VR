using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Maintains a persistent plate supply by respawning plates
/// when the current plate is removed from the spawn area.
/// </summary>
public class PlateSpawner : MonoBehaviour
{
    [Header("Spawn")]
    public GameObject platePrefab;
    public Transform spawnPoint;
    public float respawnDelay = 0.5f;

    [Header("Detection")]
    public float takenDistance = 0.3f;
    public float spawnCheckRadius = 0.15f;
    public LayerMask plateLayer;

    private GameObject currentPlate;
    private bool isRespawning = false;
    private bool IsNetworkActive => NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

    private void Start()
    {
        if (NetworkManager.Singleton == null)
        {
            TrySpawn();
            return;
        }

        NetworkManager.Singleton.OnServerStarted += OnServerStarted;

        if (!NetworkManager.Singleton.IsListening || !NetworkManager.Singleton.IsServer)
            return;

        TrySpawn();
    }

    private void OnDestroy()
    {
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnServerStarted -= OnServerStarted;
        }
    }

    private void OnServerStarted()
    {
        TrySpawn();
    }

    private void Update()
    {
        if (NetworkManager.Singleton != null && (!NetworkManager.Singleton.IsListening || !NetworkManager.Singleton.IsServer))
            return;

        if (isRespawning)
        {
            return;
        }

        if (currentPlate == null)
        {
            StartCoroutine(RespawnRoutine());
            return;
        }

        float distance = Vector3.Distance(
            currentPlate.transform.position,
            spawnPoint.position
        );

        if (distance > takenDistance)
        {
            currentPlate = null;
            StartCoroutine(RespawnRoutine());
        }
    }

    private IEnumerator RespawnRoutine()
    {
        isRespawning = true;

        yield return new WaitForSeconds(respawnDelay);

        TrySpawn();

        isRespawning = false;
    }

    // Server-authoritative spawning:
    // only the server is allowed to create replacement plates,
    // ensuring a consistent object state across all clients.
    private void TrySpawn()
    {
        if (platePrefab == null || spawnPoint == null)
        {
            Debug.LogWarning($"{name}: Spawner missing platePrefab or spawnPoint.");
            return;
        }

        Collider[] hits = Physics.OverlapSphere(
            spawnPoint.position,
            spawnCheckRadius,
            plateLayer
        );

        for (int i = 0; i < hits.Length; i++)
        {
            Collider hit = hits[i];
            if (hit == null || hit.gameObject == null)
            {
                continue;
            }

            if (hit.gameObject.CompareTag("Plate"))
            {
                currentPlate = hit.gameObject;
                return;
            }
        }

        currentPlate = Instantiate(
            platePrefab,
            spawnPoint.position,
            spawnPoint.rotation
        );

        if (IsNetworkActive && currentPlate.TryGetComponent(out NetworkObject networkObject) && !networkObject.IsSpawned)
        {
            // Synchronize the newly spawned plate across all clients.
            networkObject.Spawn();
        }
    }

    // Visualizes spawn and pickup detection ranges in the editor.
    private void OnDrawGizmosSelected()
    {
        Transform point = spawnPoint != null ? spawnPoint : transform;

        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(point.position, spawnCheckRadius);

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(point.position, takenDistance);
    }
}
