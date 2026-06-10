using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(Collider))]
public class ServingZoneController : MonoBehaviour
{
    private const string SubmitDishMessageName = "ServingZone_SubmitDish";
    private const string CounterStateMessageName = "ServingZone_CounterState";
    private const float ClientSubmitRequestCooldown = 0.25f;

    private static readonly List<ServingZoneController> ServingZones = new();
    private static bool messagesRegistered = false;

    [Header("Auto Snap Detection")]
    [SerializeField] private bool enableAutoSnap = true;
    [SerializeField] private Transform dishDetectPoint;
    [SerializeField] private float dishDetectRadius = 0.6f;
    [SerializeField] private LayerMask dishLayer;

    [Header("Placement")]
    [SerializeField] private Transform dishSubmitPoint;
    [SerializeField] private float submitDelay = 0.15f;

    [Header("Recipe")]
    [SerializeField] private ServingZoneRecipeDatabase recipeDatabase;

    [Header("Recipe Board UI")]
    [SerializeField] private RecipeBoardNetworkUI recipeBoardUI;
    [SerializeField] private TMP_Text recipeBoardInfoText;

    [Header("Invalid Object Teleport")]
    [SerializeField] private Transform invalidTeleportTarget;
    [SerializeField] private float teleportHeightOffset = 1f;

    [Header("Detection Settings")]
    [SerializeField] private bool countSameObjectOnlyOnceWhileInside = true;
    [SerializeField] private bool destroyCompletedDish = true;
    [SerializeField] private bool teleportInvalidDish = true;

    [Header("Visual Feedback")]
    [SerializeField] private Renderer zoneRenderer;
    [SerializeField] private Color successColor = new Color(0f, 1f, 0.3f, 0.6f);
    [SerializeField] private float flashDuration = 0.8f;

    [Header("UI Feedback")]
    [SerializeField] private string servedMessage = "Dish Served!";
    [SerializeField] private TMP_Text feedbackText;
    [SerializeField] private float textDisplayDuration = 1.5f;

    [Header("Audio Feedback")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip serveSound;

    private int completedDishCount = 0;
    private int unfinishedDishCount = 0;

    private ulong activeServingClientId = ulong.MaxValue;

    private bool isSubmittingDish = false;
    private bool hasResetAfterTimerEnded = false;

    private readonly HashSet<int> objectsCurrentlyInside = new();
    private readonly HashSet<int> objectsBeingSubmitted = new();
    private readonly HashSet<int> objectsAlreadyServed = new();
    private readonly HashSet<string> servedDishKeys = new();
    private readonly Dictionary<ulong, float> clientSubmitRequestTimes = new();

    private Color originalZoneColor;
    private bool hasOriginalZoneColor = false;

    private Coroutine flashCoroutine;
    private Coroutine textCoroutine;

    private const string CounterBlockStart = "\n\n--- Serving Zone Result ---";

    private void Awake()
    {
        ServingZones.Add(this);
        RegisterNetworkMessages();

        if (recipeDatabase == null)
        {
            recipeDatabase = GetComponent<ServingZoneRecipeDatabase>();
        }

        Collider zoneCollider = GetComponent<Collider>();
        zoneCollider.isTrigger = true;

        if (zoneRenderer == null)
        {
            zoneRenderer = GetComponentInChildren<Renderer>();
        }

        if (zoneRenderer != null)
        {
            originalZoneColor = zoneRenderer.material.color;
            hasOriginalZoneColor = true;
        }

        if (recipeBoardUI == null)
        {
            recipeBoardUI = FindFirstObjectByType<RecipeBoardNetworkUI>();
        }

        if (recipeBoardUI != null && recipeBoardInfoText == null)
        {
            recipeBoardInfoText = recipeBoardUI.RecipeText;
        }

        if (feedbackText != null)
        {
            feedbackText.gameObject.SetActive(false);
        }
    }

    private void Start()
    {
        RegisterNetworkMessages();
    }

    private void OnDestroy()
    {
        ServingZones.Remove(this);
    }

    private void Update()
    {
        RegisterNetworkMessages();

        if (IsNetworkClientOnly())
        {
            if (enableAutoSnap && !isSubmittingDish)
            {
                DetectAndRequestAutoSubmitDish();
            }

            return;
        }

        if (!IsServerOrOffline())
        {
            return;
        }

        if (enableAutoSnap && !isSubmittingDish)
        {
            DetectAndAutoSubmitDish();
        }
    }

    private void LateUpdate()
    {
        if (IsCurrentRoundFinished())
        {
            if (!hasResetAfterTimerEnded || completedDishCount != 0 || unfinishedDishCount != 0)
            {
                ResetDishCounts();
                hasResetAfterTimerEnded = true;
            }
        }
        else
        {
            hasResetAfterTimerEnded = false;
        }

        RefreshRecipeBoardInfo();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (IsNetworkClientOnly())
        {
            if (!enableAutoSnap)
            {
                TrySendClientSubmitRequest(other);
            }

            return;
        }

        if (!IsServerOrOffline())
        {
            return;
        }

        if (enableAutoSnap)
        {
            return;
        }

        TryProcessEnteredObject(other);
    }

    private void OnTriggerExit(Collider other)
    {
        if (!IsServerOrOffline())
        {
            return;
        }

        GameObject detectedObject = GetDishRootObject(other);

        if (detectedObject == null)
        {
            return;
        }

        int objectId = detectedObject.GetInstanceID();
        objectsCurrentlyInside.Remove(objectId);
        objectsBeingSubmitted.Remove(objectId);
    }

    private void TryProcessEnteredObject(Collider other)
    {
        if (IsCurrentRoundFinished())
        {
            ResetDishCounts();
            RefreshRecipeBoardInfo();
            return;
        }

        GameObject detectedObject = GetDishRootObject(other);

        if (detectedObject == null)
        {
            return;
        }

        if (CarryableItemState.IsStashed(detectedObject))
        {
            return;
        }

        int objectId = detectedObject.GetInstanceID();

        if (countSameObjectOnlyOnceWhileInside &&
            (objectsCurrentlyInside.Contains(objectId) ||
             objectsBeingSubmitted.Contains(objectId) ||
             objectsAlreadyServed.Contains(objectId)))
        {
            return;
        }

        if (IsDishAlreadyServed(detectedObject))
        {
            return;
        }

        objectsCurrentlyInside.Add(objectId);

        if (CanServe(detectedObject))
        {
            ServeDish(detectedObject);
        }
        else
        {
            HandleInvalidDish(detectedObject, other.attachedRigidbody);
        }

        RefreshRecipeBoardInfo();
    }

    private void DetectAndAutoSubmitDish()
    {
        if (dishDetectPoint == null)
        {
            Debug.LogWarning("[ServingZone] dishDetectPoint is NULL");
            return;
        }

        if (IsCurrentRoundFinished())
        {
            return;
        }

        Collider[] hits = Physics.OverlapSphere(
            dishDetectPoint.position,
            dishDetectRadius,
            dishLayer
        );

        foreach (Collider hit in hits)
        {
            if (hit == null) continue;

            GameObject candidate = GetDishRootObject(hit);

            if (candidate == null)
            {
                continue;
            }

            if (CarryableItemState.IsStashed(candidate))
            {
                continue;
            }

            if (!CanServe(candidate))
            {
                continue;
            }

            int objectId = candidate.GetInstanceID();

            if (countSameObjectOnlyOnceWhileInside &&
                (objectsCurrentlyInside.Contains(objectId) ||
                 objectsBeingSubmitted.Contains(objectId) ||
                 objectsAlreadyServed.Contains(objectId)))
            {
                continue;
            }

            if (IsDishAlreadyServed(candidate))
            {
                continue;
            }

            Rigidbody candidateRb = candidate.GetComponent<Rigidbody>();

            if (candidateRb == null)
            {
                candidateRb = candidate.GetComponentInParent<Rigidbody>();
            }

            BeginAutoSubmitDish(candidate, candidateRb);
            return;
        }
    }

    private void DetectAndRequestAutoSubmitDish()
    {
        if (dishDetectPoint == null || IsCurrentRoundFinished())
        {
            return;
        }

        Collider[] hits = Physics.OverlapSphere(
            dishDetectPoint.position,
            dishDetectRadius,
            dishLayer
        );

        foreach (Collider hit in hits)
        {
            if (TrySendClientSubmitRequest(hit))
            {
                return;
            }
        }
    }

    private bool TrySendClientSubmitRequest(Collider hit)
    {
        GameObject candidate = GetDishRootObject(hit);

        if (candidate == null ||
            CarryableItemState.IsStashed(candidate) ||
            !CanServe(candidate) ||
            IsDishAlreadyServed(candidate))
        {
            return false;
        }

        NetworkObject networkObject = GetNetworkObject(candidate);

        if (networkObject == null || !networkObject.IsSpawned)
        {
            return false;
        }

        if (clientSubmitRequestTimes.TryGetValue(networkObject.NetworkObjectId, out float nextRequestTime) &&
            Time.time < nextRequestTime)
        {
            return false;
        }

        clientSubmitRequestTimes[networkObject.NetworkObjectId] =
            Time.time + ClientSubmitRequestCooldown;

        FastBufferWriter writer = new FastBufferWriter(
            sizeof(float) * 3 + sizeof(ulong),
            Unity.Collections.Allocator.Temp
        );

        writer.WriteValueSafe(GetZoneMessagePosition());
        writer.WriteValueSafe(networkObject.NetworkObjectId);

        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
            SubmitDishMessageName,
            NetworkManager.ServerClientId,
            writer
        );

        writer.Dispose();

        return true;
    }

    private void BeginAutoSubmitDish(GameObject candidate, Rigidbody candidateRb)
    {
        if (candidate == null)
        {
            return;
        }

        int objectId = candidate.GetInstanceID();
        objectsCurrentlyInside.Add(objectId);
        objectsBeingSubmitted.Add(objectId);

        StartCoroutine(AutoSubmitDish(candidate, candidateRb));
    }

    private IEnumerator AutoSubmitDish(GameObject dish, Rigidbody dishRb)
    {
        if (dish == null) yield break;

        int objectId = dish.GetInstanceID();
        isSubmittingDish = true;

        SnapDishToSubmitPoint(dish, dishRb);

        yield return new WaitForSeconds(submitDelay);

        if (dish != null)
        {
            ServeDish(dish);
            RefreshRecipeBoardInfo();
        }

        objectsBeingSubmitted.Remove(objectId);
        isSubmittingDish = false;
    }

    private void SnapDishToSubmitPoint(GameObject dish, Rigidbody dishRb)
    {
        if (dish == null) return;

        dish.transform.SetParent(null);

        Transform targetPoint = dishSubmitPoint != null
            ? dishSubmitPoint
            : dishDetectPoint;

        if (targetPoint != null)
        {
            dish.transform.SetPositionAndRotation(
                targetPoint.position,
                targetPoint.rotation
            );
        }

        Rigidbody[] rigidbodies = dish.GetComponentsInChildren<Rigidbody>(true);

        if (rigidbodies.Length == 0 && dishRb != null)
        {
            FreezeRigidbody(dishRb);
            return;
        }

        foreach (Rigidbody rb in rigidbodies)
        {
            FreezeRigidbody(rb);
        }
    }

    private void FreezeRigidbody(Rigidbody rb)
    {
        if (rb == null) return;

        if (!rb.isKinematic)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }

        rb.useGravity = false;
        rb.isKinematic = true;
    }

    private bool CanServe(GameObject dish)
    {
        if (dish == null) return false;
        if (recipeDatabase == null) return false;
        if (CarryableItemState.IsStashed(dish)) return false;

        if (ContainsCompletedDishTag(dish))
        {
            return true;
        }

        Plate plate = dish.GetComponent<Plate>();

        if (plate != null)
        {
            return TryFindCompletedDishNearPlate(plate, out _);
        }

        return false;
    }

    private bool ContainsCompletedDishTag(GameObject root)
    {
        if (root == null || recipeDatabase == null)
        {
            return false;
        }

        Transform[] allTransforms = root.GetComponentsInChildren<Transform>(true);

        foreach (Transform t in allTransforms)
        {
            if (t == null) continue;

            string objectTag = t.gameObject.tag;

            if (recipeDatabase.IsCompletedDish(objectTag))
            {
                return true;
            }
        }

        return false;
    }

    private void ServeDish(GameObject dish)
    {
        if (dish == null) return;

        int objectId = dish.GetInstanceID();

        if (objectsAlreadyServed.Contains(objectId) || IsDishAlreadyServed(dish))
        {
            return;
        }

        MarkDishServed(dish);
        completedDishCount++;

        if (HostDataManager.Instance != null)
        {
            HostDataManager.Instance.RecordServe(activeServingClientId);

            HostDataManager.Instance.RecordCompletedOrder(
                activeServingClientId
            );
        }

        BroadcastCounterState();

        Debug.Log($"[ServingZone] Completed dish served: {dish.name}");

        PlayServeFeedback();

        if (destroyCompletedDish)
        {
            DestroyDish(dish);
        }
    }

    private void DestroyDish(GameObject dish)
    {
        if (dish == null)
        {
            return;
        }

        DestroyLooseCompletedDishContents(dish);

        NetworkObject networkObject = dish.GetComponent<NetworkObject>();

        if (networkObject == null)
        {
            networkObject = dish.GetComponentInParent<NetworkObject>();
        }

        if (networkObject != null &&
            networkObject.IsSpawned &&
            NetworkManager.Singleton != null &&
            NetworkManager.Singleton.IsServer)
        {
            networkObject.Despawn(true);
            return;
        }

        Destroy(dish);
    }

    private void HandleInvalidDish(GameObject dish, Rigidbody dishRb)
    {
        if (dish == null) return;

        unfinishedDishCount++;

        if (HostDataManager.Instance != null)
        {
            HostDataManager.Instance.RecordServe(activeServingClientId);

            HostDataManager.Instance.RecordFailedOrder(
                activeServingClientId
            );

            HostDataManager.Instance.RecordError(
                activeServingClientId
            );
        }

        BroadcastCounterState();

        Debug.Log($"[ServingZone] Unfinished dish detected: {dish.name}");

        if (teleportInvalidDish)
        {
            TeleportInvalidObject(dish, dishRb);
        }
    }

    private GameObject GetRootObject(Collider hit)
    {
        if (hit == null) return null;

        if (hit.attachedRigidbody != null)
        {
            return hit.attachedRigidbody.gameObject;
        }

        return hit.gameObject;
    }

    private GameObject GetDishRootObject(Collider hit)
    {
        if (hit == null)
        {
            return null;
        }

        Plate plate = hit.GetComponentInParent<Plate>();

        if (plate != null)
        {
            return plate.gameObject;
        }

        GameObject rootObject = GetRootObject(hit);

        if (rootObject == null)
        {
            return null;
        }

        if (ContainsCompletedDishTag(rootObject) &&
            TryFindNearbyPlate(rootObject.transform.position, out Plate nearbyPlate))
        {
            return nearbyPlate.gameObject;
        }

        return rootObject;
    }

    private bool TryFindCompletedDishNearPlate(Plate plate, out GameObject completedDish)
    {
        completedDish = null;

        if (plate == null)
        {
            return false;
        }

        Vector3 searchPosition = plate.GetFoodPoint().position;

        Collider[] hits = Physics.OverlapSphere(
            searchPosition,
            0.35f,
            ~0,
            QueryTriggerInteraction.Collide
        );

        for (int i = 0; i < hits.Length; i++)
        {
            Collider hit = hits[i];

            if (hit == null)
            {
                continue;
            }

            GameObject rootObject = GetRootObject(hit);

            if (rootObject == null || rootObject == plate.gameObject)
            {
                continue;
            }

            PlateContentFollower follower = rootObject.GetComponent<PlateContentFollower>();

            if (follower != null &&
                follower.Plate == plate &&
                ContainsCompletedDishTag(rootObject))
            {
                completedDish = rootObject;
                return true;
            }

            if (ContainsCompletedDishTag(rootObject))
            {
                completedDish = rootObject;
                return true;
            }
        }

        return false;
    }

    private bool TryFindNearbyPlate(Vector3 position, out Plate plate)
    {
        plate = null;

        Collider[] hits = Physics.OverlapSphere(
            position,
            0.45f,
            ~0,
            QueryTriggerInteraction.Collide
        );

        for (int i = 0; i < hits.Length; i++)
        {
            Collider hit = hits[i];

            if (hit == null)
            {
                continue;
            }

            PlateContentFollower follower = hit.GetComponentInParent<PlateContentFollower>();

            if (follower != null && follower.Plate != null)
            {
                plate = follower.Plate;
                return true;
            }

            plate = hit.GetComponentInParent<Plate>();

            if (plate != null)
            {
                return true;
            }
        }

        return false;
    }

    private void DestroyLooseCompletedDishContents(GameObject dish)
    {
        Plate plate = dish != null ? dish.GetComponent<Plate>() : null;

        if (plate == null)
        {
            return;
        }

        if (!TryFindCompletedDishNearPlate(plate, out GameObject completedDish) ||
            completedDish == null)
        {
            return;
        }

        PlateContentFollower follower = completedDish.GetComponent<PlateContentFollower>();

        if (follower != null)
        {
            Destroy(follower);
        }

        NetworkObject contentNetworkObject = completedDish.GetComponent<NetworkObject>();

        if (contentNetworkObject != null &&
            contentNetworkObject.IsSpawned &&
            NetworkManager.Singleton != null &&
            NetworkManager.Singleton.IsServer)
        {
            contentNetworkObject.Despawn(true);
            return;
        }

        Destroy(completedDish);
    }

    private bool IsDishAlreadyServed(GameObject dish)
    {
        foreach (string key in GetDishKeys(dish))
        {
            if (servedDishKeys.Contains(key))
            {
                return true;
            }
        }

        return false;
    }

    private void MarkDishServed(GameObject dish)
    {
        if (dish == null)
        {
            return;
        }

        objectsAlreadyServed.Add(dish.GetInstanceID());

        Plate plate = dish.GetComponent<Plate>();

        if (plate != null &&
            TryFindCompletedDishNearPlate(plate, out GameObject completedDish) &&
            completedDish != null)
        {
            objectsAlreadyServed.Add(completedDish.GetInstanceID());
        }

        foreach (string key in GetDishKeys(dish))
        {
            servedDishKeys.Add(key);
        }
    }

    private IEnumerable<string> GetDishKeys(GameObject dish)
    {
        if (dish == null)
        {
            yield break;
        }

        Plate plate = dish.GetComponent<Plate>();

        if (plate != null)
        {
            yield return GetStableObjectKey("plate", plate.gameObject);

            if (TryFindCompletedDishNearPlate(plate, out GameObject completedDish) &&
                completedDish != null)
            {
                yield return GetStableObjectKey("content", completedDish);
                yield return GetStableObjectKey("plate-content", plate.gameObject) + ":" +
                             GetStableObjectKey("content", completedDish);
            }

            yield break;
        }

        yield return GetStableObjectKey("dish", dish);

        if (ContainsCompletedDishTag(dish) &&
            TryFindNearbyPlate(dish.transform.position, out Plate nearbyPlate))
        {
            yield return GetStableObjectKey("plate", nearbyPlate.gameObject);
            yield return GetStableObjectKey("content", dish);
            yield return GetStableObjectKey("plate-content", nearbyPlate.gameObject) + ":" +
                         GetStableObjectKey("content", dish);
        }
    }

    private string GetStableObjectKey(string prefix, GameObject obj)
    {
        if (obj == null)
        {
            return prefix + ":null";
        }

        NetworkObject networkObject = obj.GetComponent<NetworkObject>();

        if (networkObject == null)
        {
            networkObject = obj.GetComponentInParent<NetworkObject>();
        }

        if (networkObject != null && networkObject.IsSpawned)
        {
            return prefix + ":net:" + networkObject.NetworkObjectId;
        }

        return prefix + ":inst:" + obj.GetInstanceID();
    }

    private static void RegisterNetworkMessages()
    {
        if (messagesRegistered || NetworkManager.Singleton == null)
        {
            return;
        }

        NetworkManager.Singleton.OnServerStarted += RegisterServerMessages;
        NetworkManager.Singleton.OnClientStarted += RegisterClientMessages;

        messagesRegistered = true;

        if (NetworkManager.Singleton.IsListening)
        {
            if (NetworkManager.Singleton.IsServer)
            {
                RegisterServerMessages();
            }

            if (NetworkManager.Singleton.IsClient)
            {
                RegisterClientMessages();
            }
        }
    }

    private static void RegisterServerMessages()
    {
        if (NetworkManager.Singleton == null ||
            NetworkManager.Singleton.CustomMessagingManager == null)
        {
            return;
        }

        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
            SubmitDishMessageName,
            OnSubmitDishMessage
        );
    }

    private static void RegisterClientMessages()
    {
        if (NetworkManager.Singleton == null ||
            NetworkManager.Singleton.CustomMessagingManager == null)
        {
            return;
        }

        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
            CounterStateMessageName,
            OnCounterStateMessage
        );
    }

    private static void OnSubmitDishMessage(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out Vector3 zonePosition);
        reader.ReadValueSafe(out ulong dishNetworkObjectId);

        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer ||
            NetworkManager.Singleton.SpawnManager == null ||
            !NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(
                dishNetworkObjectId,
                out NetworkObject dishNetworkObject
            ))
        {
            return;
        }

        ServingZoneController zone = FindNearestServingZone(zonePosition);

        if (zone == null ||
            zone.IsCurrentRoundFinished() ||
            !zone.CanServe(dishNetworkObject.gameObject) ||
            zone.IsDishAlreadyServed(dishNetworkObject.gameObject) ||
            zone.IsObjectAlreadyQueuedOrServed(dishNetworkObject.gameObject))
        {
            return;
        }

        Rigidbody dishRb = dishNetworkObject.GetComponent<Rigidbody>();

        if (dishRb == null)
        {
            dishRb = dishNetworkObject.GetComponentInParent<Rigidbody>();
        }

        zone.activeServingClientId = senderClientId;

        zone.BeginAutoSubmitDish(dishNetworkObject.gameObject, dishRb);
    }

    private static void OnCounterStateMessage(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out Vector3 zonePosition);
        reader.ReadValueSafe(out int unfinishedCount);
        reader.ReadValueSafe(out int completedCount);

        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
        {
            return;
        }

        ServingZoneController zone = FindNearestServingZone(zonePosition);

        if (zone == null)
        {
            return;
        }

        zone.ApplyCounterState(unfinishedCount, completedCount);
    }

    private void ApplyCounterState(int unfinishedCount, int completedCount)
    {
        unfinishedDishCount = unfinishedCount;
        completedDishCount = completedCount;

        RefreshRecipeBoardInfo();
    }

    private void BroadcastCounterState()
    {
        if (!IsNetworkActive() ||
            NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer ||
            NetworkManager.Singleton.CustomMessagingManager == null)
        {
            return;
        }

        FastBufferWriter writer = new FastBufferWriter(
            sizeof(float) * 3 + sizeof(int) * 2,
            Unity.Collections.Allocator.Temp
        );

        writer.WriteValueSafe(GetZoneMessagePosition());
        writer.WriteValueSafe(unfinishedDishCount);
        writer.WriteValueSafe(completedDishCount);

        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessageToAll(
            CounterStateMessageName,
            writer
        );

        writer.Dispose();
    }

    private bool IsObjectAlreadyQueuedOrServed(GameObject obj)
    {
        if (obj == null)
        {
            return true;
        }

        int objectId = obj.GetInstanceID();

        return objectsCurrentlyInside.Contains(objectId) ||
               objectsBeingSubmitted.Contains(objectId) ||
               objectsAlreadyServed.Contains(objectId);
    }

    private static ServingZoneController FindNearestServingZone(Vector3 position)
    {
        ServingZoneController nearestZone = null;
        float nearestSqrDistance = float.MaxValue;

        for (int i = 0; i < ServingZones.Count; i++)
        {
            ServingZoneController zone = ServingZones[i];

            if (zone == null)
            {
                continue;
            }

            float sqrDistance =
                (zone.GetZoneMessagePosition() - position).sqrMagnitude;

            if (sqrDistance < nearestSqrDistance)
            {
                nearestSqrDistance = sqrDistance;
                nearestZone = zone;
            }
        }

        return nearestZone;
    }

    private Vector3 GetZoneMessagePosition()
    {
        if (dishDetectPoint != null)
        {
            return dishDetectPoint.position;
        }

        return transform.position;
    }

    private NetworkObject GetNetworkObject(GameObject obj)
    {
        if (obj == null)
        {
            return null;
        }

        NetworkObject networkObject = obj.GetComponent<NetworkObject>();

        if (networkObject == null)
        {
            networkObject = obj.GetComponentInParent<NetworkObject>();
        }

        return networkObject;
    }

    private bool IsNetworkActive()
    {
        return NetworkManager.Singleton != null &&
               NetworkManager.Singleton.IsListening;
    }

    private bool IsServerOrOffline()
    {
        return !IsNetworkActive() ||
               NetworkManager.Singleton.IsServer;
    }

    private bool IsNetworkClientOnly()
    {
        return IsNetworkActive() &&
               NetworkManager.Singleton.IsClient &&
               !NetworkManager.Singleton.IsServer;
    }

    private void TeleportInvalidObject(GameObject invalidObject, Rigidbody invalidRb)
    {
        if (invalidObject == null || invalidTeleportTarget == null)
        {
            return;
        }

        Vector3 targetPosition =
            invalidTeleportTarget.position + Vector3.up * teleportHeightOffset;

        if (invalidRb == null)
        {
            invalidRb = invalidObject.GetComponent<Rigidbody>();
        }

        if (invalidRb != null)
        {
            invalidRb.isKinematic = false;
            invalidRb.useGravity = true;

            invalidRb.position = targetPosition;
            invalidRb.linearVelocity = Vector3.down * 0.1f;
            invalidRb.angularVelocity = Vector3.zero;
            invalidRb.WakeUp();
        }
        else
        {
            invalidObject.transform.position = targetPosition;
        }
    }

    private void PlayServeFeedback()
    {
        if (audioSource != null && serveSound != null)
        {
            audioSource.PlayOneShot(serveSound);
        }

        if (flashCoroutine != null)
        {
            StopCoroutine(flashCoroutine);
        }

        flashCoroutine = StartCoroutine(FlashZone());

        if (feedbackText != null)
        {
            if (textCoroutine != null)
            {
                StopCoroutine(textCoroutine);
            }

            textCoroutine = StartCoroutine(ShowFeedbackText(servedMessage));
        }
    }

    private IEnumerator FlashZone()
    {
        if (zoneRenderer == null)
        {
            yield break;
        }

        Color returnColor = hasOriginalZoneColor
            ? originalZoneColor
            : zoneRenderer.material.color;

        zoneRenderer.material.color = successColor;

        yield return new WaitForSeconds(flashDuration);

        zoneRenderer.material.color = returnColor;
        flashCoroutine = null;
    }

    private IEnumerator ShowFeedbackText(string message)
    {
        feedbackText.text = message;
        feedbackText.gameObject.SetActive(true);

        yield return new WaitForSeconds(textDisplayDuration);

        feedbackText.gameObject.SetActive(false);
        textCoroutine = null;
    }

    private bool IsCurrentRoundFinished()
    {
        if (recipeBoardUI == null)
        {
            return false;
        }

        return recipeBoardUI.IsRoundFinished;
    }

    private void ResetDishCounts()
    {
        completedDishCount = 0;
        unfinishedDishCount = 0;

        objectsCurrentlyInside.Clear();
        objectsBeingSubmitted.Clear();
        objectsAlreadyServed.Clear();
        servedDishKeys.Clear();

        BroadcastCounterState();
    }

    private void RefreshRecipeBoardInfo()
    {
        if (recipeBoardInfoText == null)
        {
            return;
        }

        string originalBoardText = RemoveOldCounterBlock(recipeBoardInfoText.text);

        recipeBoardInfoText.text =
            originalBoardText +
            CounterBlockStart + "\n" +
            "Unfinished dish: " + unfinishedDishCount + "\n" +
            "Completed dish: " + completedDishCount;
    }

    private string RemoveOldCounterBlock(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        int counterStartIndex = text.IndexOf(CounterBlockStart);

        return counterStartIndex >= 0
            ? text.Substring(0, counterStartIndex)
            : text;
    }

    private void OnDrawGizmosSelected()
    {
        if (dishDetectPoint != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(
                dishDetectPoint.position,
                dishDetectRadius
            );
        }

        if (dishSubmitPoint != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(
                dishSubmitPoint.position,
                0.08f
            );
        }
    }
}
