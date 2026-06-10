using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Maintains ingredient availability by automatically
/// respawning ingredients when none are present near
/// the designated spawn location.
/// </summary>
public class IngredientSpawner : MonoBehaviour
{
    [Header("Spawn")]
    public GameObject ingredientPrefab;
    public Transform spawnPoint;
    public float respawnDelay = 2f;

    [Header("Detection")]
    public float spawnCheckRadius = 0.25f;
    public LayerMask ingredientLayer;

    private bool isRespawning = false;
    private bool IsNetworkActive => NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

    /// <summary>
    /// Initializes the spawner and performs the first spawn
    /// when server authority becomes available.
    /// </summary>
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

    /// <summary>
    /// Monitors ingredient availability and schedules
    /// a replacement when no valid ingredient is detected.
    /// </summary>
    private void Update()
    {
        if (NetworkManager.Singleton != null && (!NetworkManager.Singleton.IsListening || !NetworkManager.Singleton.IsServer))
            return;

        if (isRespawning)
            return;

        if (!HasIngredientNearby())
        {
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

    private bool HasIngredientNearby()
    {
        if (ingredientPrefab == null || spawnPoint == null)
            return false;

        Collider[] hits = Physics.OverlapSphere(
            spawnPoint.position,
            spawnCheckRadius,
            ingredientLayer
        );

        string expectedTag = ingredientPrefab.tag;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider hit = hits[i];
            if (hit == null)
                continue;

            GameObject obj = hit.transform.root.gameObject;

            if (obj.CompareTag(expectedTag))
            {
                return true;
            }
        }

        return false;
    }

    private void TrySpawn()
    {
        if (ingredientPrefab == null || spawnPoint == null)
        {
            Debug.LogWarning($"{name}: Spawner missing ingredientPrefab or spawnPoint.");
            return;
        }

        if (HasIngredientNearby())
            return;

        GameObject instance = Instantiate(
            ingredientPrefab,
            spawnPoint.position,
            spawnPoint.rotation
        );

        if (IsNetworkActive && instance.TryGetComponent(out NetworkObject networkObject) && !networkObject.IsSpawned)
        {
            // Server-authoritative spawning ensures a consistent
            // ingredient state across all connected clients.
            networkObject.Spawn();
        }
    }

    // Visualizes the ingredient detection area in the editor.
    private void OnDrawGizmosSelected()
    {
        Transform point = spawnPoint != null ? spawnPoint : transform;

        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(point.position, spawnCheckRadius);
    }
}
