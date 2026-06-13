using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

public class PotController : MonoBehaviour, IItemReceiver
{
    private const string PotServeMessageName = "Pot_Serve";
    private const string PotStateMessageName = "Pot_State";
    private const string PlateContentAttachMessageName = "PlateContent_Attach";
    private const int PlateContentAttachRetryFrames = 30;
    private static readonly System.Collections.Generic.List<PotController> Pots = new System.Collections.Generic.List<PotController>();
    private static bool messagesRegistered = false;

    [Header("Auto Snap Detection")]
    public bool enableAutoSnap = true;
    public Transform ingredientDetectPoint;
    public float ingredientDetectRadius = 0.3f;
    public float releasedItemMagnetExtraRadius = 0.6f;
    public LayerMask ingredientLayer;

    [Header("Plate Detection")]
    public Transform plateDetectPoint;
    public float plateDetectRadius = 0.8f;
    public LayerMask plateLayer;

    [Header("Player Detection")]
    public Transform playerDetectPoint;
    public float playerDetectRadius = 1.5f;
    public LayerMask playerLayer;

    [Header("Placement")]
    public Transform ingredientPoint;

    [Header("Recipe")]
    [SerializeField] private PotRecipeDatabase recipeDatabase;
    private PotRecipeData currentRecipe;

    [Header("Output")]
    [SerializeField] private GameObject outputFoodPrefab;
    [SerializeField] private bool autoServeWhenPlateNearby = true;

    [Header("Input")]
    [Tooltip("VR 上菜按钮，建议绑定 XRI RightHand Interaction / Activate")]
    public InputActionProperty serveAction;

    [Tooltip("保留旧3D键盘输入")]
    public bool enableKeyboardFallback = true;

    public KeyCode keyboardServeKey = KeyCode.F;

    [Header("Visual")]
    public PotVisual visual;

    [Header("Highlight")]
    public bool enableHighlight = true;
    public BoardHighlight highlight;

    private int currentCount = 0;
    private PotState state = PotState.Idle;
    private ulong lastIngredientOwnerClientId = ulong.MaxValue;

    private bool playerInRange = false;
    private bool isHighlighted = false;
    private bool hasLoggedMissingReferences = false;
    private int potIndex = -1;

    private Coroutine cookingCoroutine;

    private void Awake()
    {
        potIndex = Pots.Count;
        Pots.Add(this);
        RegisterNetworkMessages();

        if (recipeDatabase == null)
        {
            recipeDatabase = GetComponent<PotRecipeDatabase>();
        }

        if (highlight == null)
        {
            highlight = GetComponentInChildren<BoardHighlight>();
        }

        ValidateReferences();
        RefreshVisual();
    }

    private void OnEnable()
    {
        serveAction.action?.Enable();
    }

    private void Start()
    {
        RegisterNetworkMessages();
    }

    private void OnDisable()
    {
        serveAction.action?.Disable();
    }

    private void OnDestroy()
    {
        if (potIndex >= 0 && potIndex < Pots.Count && Pots[potIndex] == this)
        {
            Pots[potIndex] = null;
        }
    }

    private void Update()
    {
        if (!ValidateReferences())
        {
            SetHighlight(false);
            return;
        }

        CheckPlayerInRange();

        if (IsServerOrOffline() && enableAutoSnap && CanPotAcceptIngredient())
        {
            DetectAndAutoAcceptIngredient();
        }

        if (IsServerOrOffline() && autoServeWhenPlateNearby && TryAutoServeToNearbyPlate())
        {
            UpdateHighlight();
            return;
        }

        if (IsNetworkClientOnly())
        {
            SendServeRequestIfPressed();
        }
        else
        {
            HandlePlateServing();
        }

        UpdateHighlight();
    }

    // =====================================================
    // IItemReceiver - VRItemSubmitter / Pickup comes here
    // =====================================================

    public bool CanReceive(GameObject item)
    {
        if (item == null)
        {
            return false;
        }

        if (CarryableItemState.IsStashed(item))
        {
            return false;
        }

        if (!CanPotAcceptIngredient())
        {
            return false;
        }

        return IsValidPotIngredient(item);
    }

    public void Receive(GameObject item, Rigidbody itemRb)
    {
        if (!IsServerOrOffline())
        {
            return;
        }

        TryAcceptIngredient(item, itemRb);
    }

    public bool TryMagnetizeReleasedItem(GameObject item, Rigidbody itemRb, Vector3 releasePosition, float releaseRadius)
    {
        if (item == null || !CanReceive(item))
        {
            return false;
        }

        if (!IsServerOrOffline())
        {
            return false;
        }

        if (!IsReleasedItemInMagnetRange(item, releasePosition, releaseRadius))
        {
            return false;
        }

        return TryAcceptIngredient(item, itemRb);
    }

    // =====================================================
    // Pot State
    // =====================================================

    private bool CanPotAcceptIngredient()
    {
        if (state != PotState.Idle)
        {
            return false;
        }

        if (recipeDatabase == null)
        {
            return false;
        }

        if (ingredientPoint == null)
        {
            return false;
        }

        if (currentRecipe != null && currentCount >= currentRecipe.requiredAmount)
        {
            return false;
        }

        return true;
    }

    private bool IsValidPotIngredient(GameObject item)
    {
        if (item == null || recipeDatabase == null)
        {
            return false;
        }

        if (!recipeDatabase.TryGetRecipe(item.tag, out PotRecipeData recipe))
        {
            return false;
        }

        if (currentRecipe == null)
        {
            return true;
        }

        return item.tag == currentRecipe.inputTag;
    }

    private bool IsReleasedItemInMagnetRange(GameObject item, Vector3 releasePosition, float releaseRadius)
    {
        Vector3 magnetCenter = GetPotCenterPosition();
        float magnetRadius = Mathf.Max(ingredientDetectRadius + releasedItemMagnetExtraRadius, releaseRadius);

        if ((releasePosition - magnetCenter).sqrMagnitude <= magnetRadius * magnetRadius)
        {
            return true;
        }

        if (BoundsUtility.TryGetWorldBounds(item, out Bounds itemBounds))
        {
            Vector3 closestPoint = itemBounds.ClosestPoint(magnetCenter);
            return (closestPoint - magnetCenter).sqrMagnitude <= magnetRadius * magnetRadius;
        }

        return false;
    }

    // =====================================================
    // Auto Snap Ingredients
    // =====================================================

    private void DetectAndAutoAcceptIngredient()
    {
        if (ingredientDetectPoint == null)
        {
            return;
        }

        Collider[] hits = Physics.OverlapSphere(
            ingredientDetectPoint.position,
            ingredientDetectRadius,
            ingredientLayer
        );

        foreach (Collider hit in hits)
        {
            if (hit == null)
            {
                continue;
            }

            GameObject candidate = GetRootPickupObject(hit);

            if (candidate == null)
            {
                continue;
            }

            if (CarryableItemState.IsStashed(candidate))
            {
                continue;
            }

            if (!IsValidPotIngredient(candidate))
            {
                continue;
            }

            Rigidbody candidateRb = candidate.GetComponent<Rigidbody>();

            if (candidateRb == null)
            {
                candidateRb = candidate.GetComponentInParent<Rigidbody>();
            }

            if (TryAcceptIngredient(candidate, candidateRb))
            {
                return;
            }
        }
    }

    private GameObject GetRootPickupObject(Collider hit)
    {
        if (hit.attachedRigidbody != null)
        {
            return hit.attachedRigidbody.gameObject;
        }

        Ingredient ingredient = hit.GetComponentInParent<Ingredient>();

        if (ingredient != null)
        {
            return ingredient.gameObject;
        }

        return hit.gameObject;
    }

    // =====================================================
    // Ingredient Accept Logic
    // =====================================================

    private bool TryAcceptIngredient(GameObject ingredient, Rigidbody ingredientRb)
    {
        if (!IsServerOrOffline())
        {
            return false;
        }

        if (!CanPotAcceptIngredient())
        {
            return false;
        }

        if (!IsValidPotIngredient(ingredient))
        {
            return false;
        }

        if (CarryableItemState.IsStashed(ingredient))
        {
            return false;
        }

        if (currentRecipe == null)
        {
            if (!recipeDatabase.TryGetRecipe(ingredient.tag, out currentRecipe))
            {
                return false;
            }
        }

        ClearGrabLockIfNeeded(ingredient);

        if (ingredient.TryGetComponent(out NetworkObject ingredientNetObj) && ingredientNetObj.IsSpawned)
            lastIngredientOwnerClientId = ingredientNetObj.OwnerClientId;

        SnapIngredientToPot(ingredient, ingredientRb);

        currentCount++;

        Debug.Log($"{name}: Accepted ingredient = {ingredient.tag} ({currentCount}/{currentRecipe.requiredAmount})");

        if (currentCount >= currentRecipe.requiredAmount)
        {
            cookingCoroutine = StartCoroutine(CookingRoutine());
        }

        return true;
    }

    private void SnapIngredientToPot(GameObject ingredient, Rigidbody ingredientRb)
    {
        if (ingredient == null)
        {
            return;
        }

        ingredient.transform.SetParent(null);

        ingredient.transform.SetPositionAndRotation(
            ingredientPoint.position,
            ingredientPoint.rotation
        );

        Rigidbody[] rigidbodies = ingredient.GetComponentsInChildren<Rigidbody>(true);

        if (rigidbodies.Length == 0 && ingredientRb != null)
        {
            ingredientRb.linearVelocity = Vector3.zero;
            ingredientRb.angularVelocity = Vector3.zero;
            ingredientRb.useGravity = false;
            ingredientRb.isKinematic = true;
        }
        else
        {
            foreach (Rigidbody rb in rigidbodies)
            {
                if (rb == null)
                {
                    continue;
                }

                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.useGravity = false;
                rb.isKinematic = true;
            }
        }

        DestroyIngredient(ingredient);
    }

    private void DestroyIngredient(GameObject ingredient)
    {
        if (ingredient == null)
        {
            return;
        }

        if (ingredient.TryGetComponent(out NetworkObject networkObject) && networkObject.IsSpawned)
        {
            networkObject.Despawn(true);
        }
        else
        {
            Destroy(ingredient);
        }
    }

    private void ClearGrabLockIfNeeded(GameObject item)
    {
        if (!IsNetworkActive() || !NetworkManager.Singleton.IsServer || item == null)
        {
            return;
        }

        if (item.TryGetComponent(out NetworkGrabOwnership grabOwnership))
        {
            grabOwnership.ServerClearHoldLock();
        }
    }

    // =====================================================
    // Cooking
    // =====================================================

    private IEnumerator CookingRoutine()
    {
        state = PotState.Cooking;
        RefreshVisual();
        BroadcastState();

        yield return new WaitForSeconds(currentRecipe.cookTime);

        state = PotState.Cooked;
        RefreshVisual();
        BroadcastState();

        if (HostDataManager.Instance != null && lastIngredientOwnerClientId != ulong.MaxValue)
            HostDataManager.Instance.RecordCook(lastIngredientOwnerClientId);

        Debug.Log($"{name}: Cooking complete.");
    }

    // =====================================================
    // Plate Serving - VR + 3D
    // =====================================================

    private void HandlePlateServing()
    {
        if (!CanServe())
        {
            return;
        }

        if (!playerInRange)
        {
            return;
        }

        if (!WasServePressedThisFrame())
        {
            return;
        }

        Plate plate = FindNearbyPlate();

        if (plate != null)
        {
            ServeToPlate(plate);
        }
        else
        {
            Debug.Log($"{name}: No plate nearby.");
        }
    }

    private void SendServeRequestIfPressed()
    {
        if (!playerInRange || !WasServePressedThisFrame() || potIndex < 0)
        {
            return;
        }

        FastBufferWriter writer = new FastBufferWriter(sizeof(float) * 3, Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(GetPotMessagePosition());
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(PotServeMessageName, NetworkManager.ServerClientId, writer);
        writer.Dispose();
    }

    private bool WasServePressedThisFrame()
    {
        if (serveAction.action != null && serveAction.action.WasPressedThisFrame())
        {
            return true;
        }

        if (enableKeyboardFallback && Input.GetKeyDown(keyboardServeKey))
        {
            return true;
        }

        return false;
    }

    private Plate FindNearbyPlate()
    {
        if (plateDetectPoint == null)
        {
            return null;
        }

        Collider[] hits = Physics.OverlapSphere(
            plateDetectPoint.position,
            plateDetectRadius,
            plateLayer
        );

        foreach (Collider hit in hits)
        {
            if (hit == null)
            {
                continue;
            }

            Plate plate = hit.GetComponentInParent<Plate>();

            if (plate != null)
            {
                return plate;
            }
        }

        return null;
    }

    public bool CanServe()
    {
        return state == PotState.Cooked;
    }

    public bool ServeToPlate(Plate plate)
    {
        if (!CanServe())
        {
            return false;
        }

        if (plate == null)
        {
            return false;
        }

        if (outputFoodPrefab == null)
        {
            Debug.LogWarning($"{name}: No output food prefab assigned.");
            return false;
        }

        Transform spawnPoint = plate.GetFoodPoint();

        GameObject food = Instantiate(
            outputFoodPrefab,
            spawnPoint.position,
            spawnPoint.rotation
        );

        if (IsNetworkActive() && food.TryGetComponent(out NetworkObject networkObject) && !networkObject.IsSpawned)
        {
            networkObject.Spawn();

            if (plate.TryGetComponent(out NetworkObject plateNetworkObject) && plateNetworkObject.IsSpawned)
            {
                networkObject.TrySetParent(plateNetworkObject, true);
            }
        }
        else
        {
            food.transform.SetParent(spawnPoint, true);
        }

        food.transform.SetPositionAndRotation(spawnPoint.position, spawnPoint.rotation);
        ResetServedFoodPhysics(food);
        AttachFoodToPlate(food, plate);

        ResetPot();

        Debug.Log($"{name}: Served food onto plate.");

        return true;
    }

    private void AttachFoodToPlate(GameObject food, Plate plate)
    {
        if (food == null || plate == null)
        {
            return;
        }

        PlateContentFollower.Attach(food, plate);

        if (!IsNetworkActive() ||
            !food.TryGetComponent(out NetworkObject foodNetworkObject) ||
            !foodNetworkObject.IsSpawned ||
            !plate.TryGetComponent(out NetworkObject plateNetworkObject) ||
            !plateNetworkObject.IsSpawned)
        {
            return;
        }

        FastBufferWriter writer = new FastBufferWriter(sizeof(ulong) * 2, Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(foodNetworkObject.NetworkObjectId);
        writer.WriteValueSafe(plateNetworkObject.NetworkObjectId);
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessageToAll(PlateContentAttachMessageName, writer);
        writer.Dispose();
    }

    private void ResetServedFoodPhysics(GameObject food)
    {
        if (food == null)
        {
            return;
        }

        XRGrabInteractable[] grabInteractables = food.GetComponentsInChildren<XRGrabInteractable>(true);
        for (int i = 0; i < grabInteractables.Length; i++)
        {
            if (grabInteractables[i] != null)
            {
                grabInteractables[i].enabled = false;
            }
        }

        Collider[] colliders = food.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider foodCollider = colliders[i];
            if (foodCollider != null)
            {
                foodCollider.isTrigger = true;
            }
        }

        Rigidbody[] rigidbodies = food.GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < rigidbodies.Length; i++)
        {
            Rigidbody rb = rigidbodies[i];
            if (rb == null)
            {
                continue;
            }

            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.useGravity = false;
            rb.isKinematic = true;
        }
    }

    private bool TryAutoServeToNearbyPlate()
    {
        if (!CanServe())
        {
            return false;
        }

        Plate plate = FindNearbyPlate();
        return plate != null && ServeToPlate(plate);
    }

    // =====================================================
    // Player Detection
    // =====================================================

    private void CheckPlayerInRange()
    {
        if (playerDetectPoint == null)
        {
            playerInRange = false;
            return;
        }

        Collider[] hits = Physics.OverlapSphere(
            playerDetectPoint.position,
            playerDetectRadius,
            playerLayer
        );

        playerInRange = hits.Length > 0;
    }

    // =====================================================
    // Highlight
    // =====================================================

    private void UpdateHighlight()
    {
        if (!enableHighlight)
        {
            SetHighlight(false);
            return;
        }

        bool shouldHighlight =
            playerInRange &&
            (CanPotAcceptIngredient() || CanServe());

        SetHighlight(shouldHighlight);
    }

    private void SetHighlight(bool value)
    {
        if (isHighlighted == value)
        {
            return;
        }

        isHighlighted = value;

        if (highlight != null)
        {
            highlight.ToggleHighlight(value);
        }
    }

    // =====================================================
    // Visual
    // =====================================================

    private void RefreshVisual()
    {
        if (visual != null)
        {
            visual.UpdateVisual(state);
        }
    }

    // =====================================================
    // Reset
    // =====================================================

    public void ResetPot()
    {
        if (cookingCoroutine != null)
        {
            StopCoroutine(cookingCoroutine);
            cookingCoroutine = null;
        }

        currentCount = 0;
        currentRecipe = null;
        state = PotState.Idle;
        lastIngredientOwnerClientId = ulong.MaxValue;

        RefreshVisual();
        BroadcastState();
        SetHighlight(false);
    }

    private bool IsNetworkActive()
    {
        return NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
    }

    private bool IsServerOrOffline()
    {
        return !IsNetworkActive() || NetworkManager.Singleton.IsServer;
    }

    private bool IsNetworkClientOnly()
    {
        return IsNetworkActive() && NetworkManager.Singleton.IsClient && !NetworkManager.Singleton.IsServer;
    }

    private void BroadcastState()
    {
        if (!IsNetworkActive() || !NetworkManager.Singleton.IsServer || potIndex < 0)
        {
            return;
        }

        FastBufferWriter writer = new FastBufferWriter(sizeof(float) * 3 + sizeof(int), Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(GetPotMessagePosition());
        writer.WriteValueSafe((int)state);
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessageToAll(PotStateMessageName, writer);
        writer.Dispose();
    }

    private Vector3 GetPotMessagePosition()
    {
        return GetPotCenterPosition();
    }

    public Vector3 GetPotCenterPosition()
    {
        if (ingredientDetectPoint != null)
        {
            return ingredientDetectPoint.position;
        }

        if (ingredientPoint != null)
        {
            return ingredientPoint.position;
        }

        return transform.position;
    }

    private static PotController FindNearestPot(Vector3 position)
    {
        PotController nearestPot = null;
        float nearestSqrDistance = float.MaxValue;

        for (int i = 0; i < Pots.Count; i++)
        {
            PotController pot = Pots[i];
            if (pot == null)
            {
                continue;
            }

            float sqrDistance = (pot.GetPotMessagePosition() - position).sqrMagnitude;
            if (sqrDistance < nearestSqrDistance)
            {
                nearestSqrDistance = sqrDistance;
                nearestPot = pot;
            }
        }

        return nearestPot;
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
        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(PotServeMessageName, OnServeMessage);
    }

    private static void RegisterClientMessages()
    {
        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(PotStateMessageName, OnPotStateMessage);
        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(PlateContentAttachMessageName, OnPlateContentAttachMessage);
    }

    private static void OnServeMessage(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out Vector3 potPosition);

        PotController pot = FindNearestPot(potPosition);
        if (pot == null)
        {
            return;
        }

        if (!pot.CanServe())
        {
            return;
        }

        Plate plate = pot.FindNearbyPlate();
        if (plate != null)
        {
            pot.ServeToPlate(plate);
        }
    }

    private static void OnPotStateMessage(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out Vector3 potPosition);
        reader.ReadValueSafe(out int stateValue);

        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
        {
            return;
        }

        PotController pot = FindNearestPot(potPosition);
        if (pot == null)
        {
            return;
        }

        pot.state = (PotState)stateValue;
        pot.RefreshVisual();
    }

    private static void OnPlateContentAttachMessage(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out ulong foodNetworkObjectId);
        reader.ReadValueSafe(out ulong plateNetworkObjectId);

        if (NetworkManager.Singleton == null)
        {
            return;
        }

        NetworkManager.Singleton.StartCoroutine(
            AttachPlateContentWhenSpawned(foodNetworkObjectId, plateNetworkObjectId));
    }

    private static IEnumerator AttachPlateContentWhenSpawned(ulong foodNetworkObjectId, ulong plateNetworkObjectId)
    {
        for (int i = 0; i < PlateContentAttachRetryFrames; i++)
        {
            if (TryAttachPlateContent(foodNetworkObjectId, plateNetworkObjectId))
            {
                yield break;
            }

            yield return null;
        }
    }

    private static bool TryAttachPlateContent(ulong foodNetworkObjectId, ulong plateNetworkObjectId)
    {
        if (NetworkManager.Singleton == null ||
            NetworkManager.Singleton.SpawnManager == null ||
            !NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(foodNetworkObjectId, out NetworkObject foodNetworkObject) ||
            !NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(plateNetworkObjectId, out NetworkObject plateNetworkObject))
        {
            return false;
        }

        Plate plate = plateNetworkObject.GetComponent<Plate>();
        if (plate == null)
        {
            return false;
        }

        PlateContentFollower.Attach(foodNetworkObject.gameObject, plate);
        return true;
    }

    // =====================================================
    // Validation
    // =====================================================

    private bool ValidateReferences()
    {
        bool isValid =
            playerDetectPoint != null &&
            ingredientPoint != null;

        if (enableAutoSnap)
        {
            isValid = isValid && ingredientDetectPoint != null;
        }

        if (!isValid && !hasLoggedMissingReferences)
        {
            Debug.LogWarning(
                $"{name}: Missing required references. " +
                $"playerDetectPoint={playerDetectPoint != null}, " +
                $"ingredientPoint={ingredientPoint != null}, " +
                $"ingredientDetectPoint={ingredientDetectPoint != null}, " +
                $"plateDetectPoint={plateDetectPoint != null}"
            );

            hasLoggedMissingReferences = true;
        }

        return isValid;
    }

    // =====================================================
    // Gizmos
    // =====================================================

    private void OnDrawGizmosSelected()
    {
        if (ingredientDetectPoint != null)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(
                ingredientDetectPoint.position,
                ingredientDetectRadius
            );
        }

        if (plateDetectPoint != null)
        {
            Gizmos.color = Color.blue;
            Gizmos.DrawWireSphere(
                plateDetectPoint.position,
                plateDetectRadius
            );
        }

        if (playerDetectPoint != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(
                playerDetectPoint.position,
                playerDetectRadius
            );
        }

        if (ingredientPoint != null)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawWireSphere(
                ingredientPoint.position,
                0.08f
            );
        }
    }
}
