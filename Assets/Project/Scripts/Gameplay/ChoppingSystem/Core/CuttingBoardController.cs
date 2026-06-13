using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class CuttingBoardController : MonoBehaviour, IItemReceiver
{
    private const string AcceptIngredientMessageName = "CuttingBoard_AcceptIngredient";
    private const string ChopInputMessageName = "CuttingBoard_ChopInput";
    private const string ChopEffectMessageName = "CuttingBoard_ChopEffect";
    private const float RemoteChopTimeoutSeconds = 0.3f;
    private const float ClientChopSendInterval = 0.08f;
    private const float PlacedIngredientLeaveDistance = 0.45f;
    private const ulong NoActiveChopperClientId = ulong.MaxValue;

    private static readonly System.Collections.Generic.List<CuttingBoardController> Boards = new System.Collections.Generic.List<CuttingBoardController>();
    private static bool messagesRegistered = false;

    [Header("Auto Snap Detection")]
    public bool enableAutoSnap = true;
    public Transform ingredientDetectPoint;
    public float ingredientDetectRadius = 0.3f;
    public float releasedItemMagnetExtraRadius = 0.45f;
    public LayerMask ingredientLayer;

    [Header("Player Detection")]
    public Transform playerDetectPoint;
    public float playerDetectRadius = 1.5f;
    public LayerMask playerLayer;
    public bool useTrackedPlayerPoseForRange = true;
    public bool requireServerRangeForRemoteChop = false;

    [Header("Placement")]
    public Transform placedIngredientPoint;

    [Header("Output")]
    public Transform outputSpawnPoint;
    public float outputSpawnHeightOffset = 0.02f;

    [Header("VR Chop Settings")]
    public float chopDuration = 3f;

    [Tooltip("Bind to XRI RightHand Interaction / Activate, usually right trigger.")]
    public InputActionProperty chopAction;
    public bool useRightHandInteractorActivateFallback = true;
    public bool enableKeyboardMouseChopFallback = true;

    [Header("Recipe")]
    [SerializeField] private CuttingBoardRecipeDatabase recipeDatabase;

    [Header("Highlight")]
    public bool enableHighlight = true;
    public BoardHighlight boardHighlight;

    [Header("Effects")]
    public AudioSource chopAudioSource;
    public AudioClip chopSoundClip;
    public float chopEffectInterval = 0.3f;
    public ParticleSystem chopVfx;

    private bool isOccupied = false;
    private bool playerInRange = false;
    private bool isHighlighted = false;

    private float chopTimer = 0f;
    private float nextEffectTime = 0f;

    private string currentIngredientTag = "";
    private GameObject currentIngredientObject = null;
    private GameObject currentOutputObject = null;

    private bool hasLoggedMissingReferences = false;
    private int boardIndex = -1;
    private readonly System.Collections.Generic.Dictionary<ulong, float> remoteChopTimes =
        new System.Collections.Generic.Dictionary<ulong, float>();
    private ulong activeChopperClientId = NoActiveChopperClientId;
    private bool lastClientChopHeld = false;
    private float nextClientChopSendTime = 0f;

    private void Awake()
    {
        boardIndex = Boards.Count;
        Boards.Add(this);
        RegisterNetworkMessages();

        if (recipeDatabase == null)
        {
            recipeDatabase = GetComponent<CuttingBoardRecipeDatabase>();
        }

        if (boardHighlight == null)
        {
            boardHighlight = GetComponentInChildren<BoardHighlight>();
        }

        ValidateReferences();
    }

    private void OnEnable()
    {
        chopAction.action?.Enable();
    }

    private void Start()
    {
        RegisterNetworkMessages();
    }

    private void OnDisable()
    {
        chopAction.action?.Disable();
    }

    private void OnDestroy()
    {
        remoteChopTimes.Clear();

        if (boardIndex >= 0 && boardIndex < Boards.Count && Boards[boardIndex] == this)
        {
            Boards[boardIndex] = null;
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

        if (IsServerOrOffline())
        {
            MonitorPlacedIngredientRemoval();
        }

        if (IsServerOrOffline() && enableAutoSnap && CanBoardAcceptNewIngredient())
        {
            DetectAndAutoAcceptIngredient();
        }

        UpdateHighlight();

        if (IsNetworkClientOnly())
        {
            HandleClientChopping();
            return;
        }

        HandleChopping();
    }

    // =====================================================
    // IItemReceiver for 3D pickup interaction
    // =====================================================

    public bool CanReceive(GameObject item)
    {
        if (CarryableItemState.IsStashed(item))
        {
            return false;
        }

        if (!CanBoardAcceptNewIngredient())
        {
            return false;
        }

        return IsValidCuttableIngredient(item);
    }

    public void Receive(GameObject item, Rigidbody itemRb)
    {
        if (!IsServerOrOffline())
        {
            SendAcceptIngredientRequest(item);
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

        if (!IsReleasedItemInMagnetRange(item, releasePosition, releaseRadius))
        {
            return false;
        }

        Receive(item, itemRb);
        return true;
    }

    public bool TryAcceptCarriedItemForChop(GameObject item, Rigidbody itemRb)
    {
        if (item == null || !CanReceive(item))
        {
            return false;
        }

        Receive(item, itemRb);
        return true;
    }

    public static bool IsPlacedIngredient(GameObject item)
    {
        if (item == null)
        {
            return false;
        }

        for (int i = 0; i < Boards.Count; i++)
        {
            CuttingBoardController board = Boards[i];

            if (board == null || board.currentIngredientObject == null)
            {
                continue;
            }

            if (IsSameObjectOrHierarchy(item, board.currentIngredientObject))
            {
                return true;
            }
        }

        return false;
    }

    // =====================================================
    // Board State
    // =====================================================

    private bool CanBoardAcceptNewIngredient()
    {
        if (isOccupied) return false;
        if (currentOutputObject != null) return false;
        if (recipeDatabase == null) return false;
        if (placedIngredientPoint == null) return false;

        return true;
    }

    private bool IsValidCuttableIngredient(GameObject item)
    {
        if (item == null) return false;

        return recipeDatabase != null &&
               recipeDatabase.TryGetOutputPrefab(item.tag, out _);
    }

    private bool IsReleasedItemInMagnetRange(GameObject item, Vector3 releasePosition, float releaseRadius)
    {
        Vector3 magnetCenter = ingredientDetectPoint != null
            ? ingredientDetectPoint.position
            : GetBoardCenterPosition();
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

    private static bool IsSameObjectOrHierarchy(GameObject item, GameObject placedIngredient)
    {
        if (item == null || placedIngredient == null)
        {
            return false;
        }

        Transform itemTransform = item.transform;
        Transform placedTransform = placedIngredient.transform;

        return itemTransform == placedTransform ||
               itemTransform.IsChildOf(placedTransform) ||
               placedTransform.IsChildOf(itemTransform);
    }

    // =====================================================
    // Auto Snap
    // =====================================================

    private void DetectAndAutoAcceptIngredient()
    {
        if (ingredientDetectPoint == null) return;

        Collider[] hits = Physics.OverlapSphere(
            ingredientDetectPoint.position,
            ingredientDetectRadius,
            ingredientLayer
        );

        foreach (Collider hit in hits)
        {
            if (hit == null) continue;

            GameObject candidate = GetRootPickupObject(hit);

            if (candidate == null) continue;
            if (candidate == currentOutputObject) continue;
            if (CarryableItemState.IsStashed(candidate)) continue;
            if (IsIngredientSelected(candidate)) continue;
            if (IsIngredientHeldByAnyClient(candidate)) continue;
            if (!IsValidCuttableIngredient(candidate)) continue;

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
    // Shared Accept Logic
    // =====================================================

    private bool TryAcceptIngredient(GameObject ingredient, Rigidbody ingredientRb)
    {
        if (!IsServerOrOffline())
        {
            return false;
        }

        if (!CanBoardAcceptNewIngredient()) return false;
        if (CarryableItemState.IsStashed(ingredient)) return false;
        if (!IsValidCuttableIngredient(ingredient)) return false;

        currentIngredientTag = ingredient.tag;
        currentIngredientObject = ingredient;

        ClearGrabLockIfNeeded(currentIngredientObject);
        TakeServerOwnershipIfNeeded(currentIngredientObject);
        SnapIngredientToBoard(currentIngredientObject, ingredientRb);

        isOccupied = true;
        chopTimer = 0f;
        nextEffectTime = 0f;
        activeChopperClientId = NoActiveChopperClientId;
        remoteChopTimes.Clear();

        Debug.Log($"{name}: Accepted ingredient = {currentIngredientTag}");

        return true;
    }

    private void SnapIngredientToBoard(GameObject ingredient, Rigidbody ingredientRb)
    {
        if (ingredient == null) return;

        ingredient.transform.SetParent(null);

        ingredient.transform.SetPositionAndRotation(
            placedIngredientPoint.position,
            placedIngredientPoint.rotation
        );

        Rigidbody[] rigidbodies = ingredient.GetComponentsInChildren<Rigidbody>(true);

        if (rigidbodies.Length == 0 && ingredientRb != null)
        {
            if (!ingredientRb.isKinematic)
            {
                ingredientRb.linearVelocity = Vector3.zero;
                ingredientRb.angularVelocity = Vector3.zero;
            }

            ingredientRb.useGravity = false;
            ingredientRb.isKinematic = true;
            return;
        }

        foreach (Rigidbody rb in rigidbodies)
        {
            if (rb == null) continue;

            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            rb.useGravity = false;
            rb.isKinematic = true;
        }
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

        if (IsNetworkActive())
        {
            playerInRange = IsLocalPlayerInRange();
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
            CanBoardAcceptNewIngredient();

        SetHighlight(shouldHighlight);
    }

    private void SetHighlight(bool value)
    {
        if (isHighlighted == value) return;

        isHighlighted = value;

        if (boardHighlight != null)
        {
            boardHighlight.ToggleHighlight(value);
        }
    }

    // =====================================================
    // VR Chopping
    // =====================================================
    private void HandleChopping()
    {
        bool chopPressedThisFrame = IsLocalChopPressedThisFrame();
        bool chopHeld = IsLocalChopHeld();

        if (!isOccupied && playerInRange && (chopPressedThisFrame || chopHeld))
        {
            TryAcceptCarriedIngredientForChop();
        }

        if (chopPressedThisFrame)
        {
            Debug.Log("<color=orange>--- VR chop action pressed on cutting board diagnostic ---</color>");
            Debug.Log($"1. isOccupied = {isOccupied}");
            Debug.Log($"2. playerInRange = {playerInRange}");
            Debug.Log($"3. currentIngredientObject = {currentIngredientObject}");

            if (!isOccupied)
                Debug.LogWarning("❌ Board has no ingredient.");

            if (!playerInRange)
                Debug.LogWarning("❌ Player is not in range or playerLayer is wrong.");
        }

        if (!isOccupied) return;
        if (currentOutputObject != null) return;

        if (currentIngredientObject == null)
        {
            Debug.LogWarning($"{name}: Board occupied but ingredient object is missing.");
            ResetBoard();
            return;
        }
	
        bool isChopping = IsAnyChopHeld(chopHeld);

        if (isChopping)
        {
            chopTimer += Time.deltaTime;

            if (chopTimer >= nextEffectTime)
            {
                PlayChopEffect();
                nextEffectTime = chopTimer + chopEffectInterval;
            }

            if (chopTimer >= chopDuration)
            {
                CompleteChopping();
            }
        }
        else
        {
            nextEffectTime = 0f;
            ReleaseBoardActionLock("chop-stopped-or-cancelled");
        }
    }

    private void CompleteChopping()
    {
        if (!TryGetOutputPrefab(out GameObject outputPrefab))
        {
            ResetBoard();
            return;
        }

        GetIngredientSpawnData(
            out Vector3 ingredientPosition,
            out Quaternion ingredientRotation,
            out Vector3 ingredientBoundsCenter
        );

        GetOutputSpawnPose(
            ingredientPosition,
            ingredientRotation,
            out Vector3 spawnPosition,
            out Quaternion spawnRotation
        );

        DestroyCurrentIngredient();

        currentOutputObject = SpawnAndAlignOutput(
            outputPrefab,
            spawnPosition,
            spawnRotation,
            ingredientBoundsCenter
        );

        if (currentOutputObject == null)
        {
            Debug.LogWarning($"{name}: Failed to spawn output object.");
            ResetBoard();
            return;
        }

        AlignOutputHeight(currentOutputObject);
        ResetOutputRigidbodies(currentOutputObject);
        SetupOutputTracking(currentOutputObject);
        SpawnNetworkObjectIfNeeded(currentOutputObject);
        ResetOutputGrabLock(currentOutputObject);
        LogOutputDebugState("OUTPUT_SPAWNED", currentOutputObject);

        chopTimer = 0f;
        nextEffectTime = 0f;
        ulong chopperToRecord = activeChopperClientId;
        ReleaseBoardActionLock("chop-complete");
        if (HostDataManager.Instance != null && chopperToRecord != NoActiveChopperClientId)
        {
            HostDataManager.Instance.RecordChop(chopperToRecord);
        }
        Debug.Log($"{name}: Chopping complete = {currentIngredientTag}");
    }

    // =====================================================
    // Output
    // =====================================================

    private bool TryGetOutputPrefab(out GameObject outputPrefab)
    {
        outputPrefab = null;

        if (recipeDatabase == null)
        {
            Debug.LogWarning($"{name}: No recipe database assigned.");
            return false;
        }

        if (!recipeDatabase.TryGetOutputPrefab(currentIngredientTag, out outputPrefab))
        {
            Debug.LogWarning($"{name}: No output prefab mapped for tag '{currentIngredientTag}'.");
            return false;
        }

        return true;
    }

    private void GetIngredientSpawnData(
        out Vector3 ingredientPosition,
        out Quaternion ingredientRotation,
        out Vector3 ingredientBoundsCenter)
    {
        ingredientPosition = placedIngredientPoint.position;
        ingredientRotation = placedIngredientPoint.rotation;
        ingredientBoundsCenter = ingredientPosition;

        if (currentIngredientObject == null) return;

        ingredientPosition = currentIngredientObject.transform.position;
        ingredientRotation = currentIngredientObject.transform.rotation;

        if (BoundsUtility.TryGetWorldBounds(currentIngredientObject, out Bounds ingredientBounds))
        {
            ingredientBoundsCenter = ingredientBounds.center;
        }
    }

    private void GetOutputSpawnPose(
        Vector3 ingredientPosition,
        Quaternion ingredientRotation,
        out Vector3 spawnPosition,
        out Quaternion spawnRotation)
    {
        spawnPosition = outputSpawnPoint != null
            ? outputSpawnPoint.position
            : ingredientPosition;

        spawnRotation = outputSpawnPoint != null
            ? outputSpawnPoint.rotation
            : ingredientRotation;
    }

    private void DestroyCurrentIngredient()
    {
        if (currentIngredientObject == null) return;

        if (currentIngredientObject.TryGetComponent(out NetworkObject networkObject) && networkObject.IsSpawned)
        {
            networkObject.Despawn(true);
        }
        else
        {
            Destroy(currentIngredientObject);
        }

        currentIngredientObject = null;
    }

    private GameObject SpawnAndAlignOutput(
        GameObject outputPrefab,
        Vector3 spawnPosition,
        Quaternion spawnRotation,
        Vector3 ingredientBoundsCenter)
    {
        GameObject outputObject = Instantiate(outputPrefab, spawnPosition, spawnRotation);
        outputObject.transform.SetPositionAndRotation(spawnPosition, spawnRotation);

        if (BoundsUtility.TryGetWorldBounds(outputObject, out Bounds outputBounds))
        {
            Vector3 correction = ingredientBoundsCenter - outputBounds.center;
            correction.y = 0f;
            outputObject.transform.position += correction;
        }

        return outputObject;
    }

    private void SpawnNetworkObjectIfNeeded(GameObject outputObject)
    {
        if (!IsNetworkActive() || outputObject == null)
        {
            return;
        }

        if (outputObject.TryGetComponent(out NetworkObject networkObject) && !networkObject.IsSpawned)
        {
            networkObject.Spawn();
        }
        else
        {
            Debug.LogWarning($"{name}: Output prefab '{outputObject.name}' has no NetworkObject, so it will only exist on the server.");
        }
    }

    private void ResetOutputGrabLock(GameObject outputObject)
    {
        if (outputObject == null || !IsNetworkActive() || !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        if (outputObject.TryGetComponent(out NetworkGrabOwnership grabOwnership))
        {
            grabOwnership.ServerResetReleasedGrabState("cutting-output-spawned");
        }
    }

    private void LogOutputDebugState(string eventName, GameObject outputObject)
    {
        DevFlowLog.Log(
            "BOARD_OUTPUT",
            eventName,
            outputObject,
            $"board='{name}'",
            null,
            $"activeChopper={FormatOutputClientId(activeChopperClientId)}, networkActive={IsNetworkActive()}, isServerOrOffline={IsServerOrOffline()}, hasGrabOwnership={(outputObject != null && outputObject.GetComponent<NetworkGrabOwnership>() != null)}");
    }

    private static string FormatOutputClientId(ulong clientId)
    {
        return clientId == NoActiveChopperClientId ? "None" : clientId.ToString();
    }

    private void AlignOutputHeight(GameObject outputObject)
    {
        if (outputObject == null) return;

        Transform heightReference = outputSpawnPoint != null
            ? outputSpawnPoint
            : placedIngredientPoint;

        if (heightReference == null) return;

        if (BoundsUtility.TryGetWorldBounds(outputObject, out Bounds correctedBounds))
        {
            float targetMinY = heightReference.position.y + outputSpawnHeightOffset;
            float deltaY = targetMinY - correctedBounds.min.y;
            outputObject.transform.position += Vector3.up * deltaY;
        }
    }

    private void ResetOutputRigidbodies(GameObject outputObject)
    {
        if (outputObject == null) return;

        Rigidbody[] outputRigidbodies = outputObject.GetComponentsInChildren<Rigidbody>(true);

        foreach (Rigidbody rb in outputRigidbodies)
        {
            if (rb == null) continue;

            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            rb.useGravity = false;
            rb.isKinematic = true;
        }
    }

    private void SetupOutputTracking(GameObject outputObject)
    {
        if (outputObject == null) return;

        BoardOutputItem outputItem = outputObject.GetComponent<BoardOutputItem>();

        if (outputItem == null)
        {
            outputItem = outputObject.AddComponent<BoardOutputItem>();
        }

        outputItem.SetBoard(this);
    }

    public void NotifyOutputRemoved(GameObject outputObject)
    {
        if (currentOutputObject == outputObject)
        {
            Debug.Log($"{name}: Output removed, board reset.");
            ResetBoard();
        }
    }

    public Vector3 GetBoardCenterPosition()
    {
        return placedIngredientPoint != null
            ? placedIngredientPoint.position
            : transform.position;
    }

    private void MonitorPlacedIngredientRemoval()
    {
        if (!isOccupied || currentIngredientObject == null || currentOutputObject != null)
        {
            return;
        }

        if (HasIngredientLeftBoard(currentIngredientObject))
        {
            Debug.Log($"{name}: Ingredient removed from board, board reset.");
            ResetBoard();
        }
    }

    private bool IsIngredientSelected(GameObject ingredient)
    {
        if (ingredient == null)
        {
            return false;
        }

        XRGrabInteractable grabInteractable = ingredient.GetComponent<XRGrabInteractable>();
        return grabInteractable != null && grabInteractable.isSelected;
    }

    private bool HasIngredientOwnershipLeftServer(GameObject ingredient)
    {
        if (!IsNetworkActive() || !NetworkManager.Singleton.IsServer || ingredient == null)
        {
            return false;
        }

        return ingredient.TryGetComponent(out NetworkObject networkObject) &&
               networkObject.IsSpawned &&
               networkObject.OwnerClientId != NetworkManager.ServerClientId;
    }

    private bool IsIngredientHeldByAnyClient(GameObject ingredient)
    {
        if (ingredient == null)
        {
            return false;
        }

        return ingredient.TryGetComponent(out NetworkGrabOwnership grabOwnership) &&
               grabOwnership.IsHeldByAnyClient;
    }

    private bool HasIngredientLeftBoard(GameObject ingredient)
    {
        Vector3 boardCenter = GetBoardCenterPosition();
        Vector3 referencePoint = ingredient.transform.position;

        if (BoundsUtility.TryGetWorldBounds(ingredient, out Bounds ingredientBounds))
        {
            referencePoint = ClosestPointOnBounds(ingredientBounds, boardCenter);
        }

        Vector2 itemXZ = new Vector2(referencePoint.x, referencePoint.z);
        Vector2 boardXZ = new Vector2(boardCenter.x, boardCenter.z);

        return Vector2.Distance(itemXZ, boardXZ) > PlacedIngredientLeaveDistance;
    }

    private static Vector3 ClosestPointOnBounds(Bounds bounds, Vector3 point)
    {
        Vector3 min = bounds.min;
        Vector3 max = bounds.max;

        return new Vector3(
            Mathf.Clamp(point.x, min.x, max.x),
            Mathf.Clamp(point.y, min.y, max.y),
            Mathf.Clamp(point.z, min.z, max.z)
        );
    }

    // =====================================================
    // Effects
    // =====================================================

    private void PlayChopEffect()
    {
        BroadcastChopEffect();
        PlayLocalChopEffect();
    }

    private void PlayLocalChopEffect()
    {
        if (chopVfx != null)
        {
            Transform effectPoint = placedIngredientPoint != null
                ? placedIngredientPoint
                : transform;

            chopVfx.transform.SetPositionAndRotation(
                effectPoint.position,
                effectPoint.rotation
            );

            ParticleSystem[] allPs = chopVfx.GetComponentsInChildren<ParticleSystem>(true);

            foreach (ParticleSystem ps in allPs)
            {
                if (ps == null) continue;

                ps.transform.SetPositionAndRotation(
                    effectPoint.position,
                    effectPoint.rotation
                );

                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.Play(true);
            }
        }

        if (chopAudioSource != null && chopSoundClip != null)
        {
            chopAudioSource.PlayOneShot(chopSoundClip);
        }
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

    private bool IsLocalChopHeld()
    {
        if (chopAction.action != null && chopAction.action.IsPressed())
        {
            return true;
        }

        if (enableKeyboardMouseChopFallback && IsKeyboardMouseChopHeld())
        {
            return true;
        }

        return useRightHandInteractorActivateFallback && IsRightHandInteractorActivateHeld();
    }

    private bool IsLocalChopPressedThisFrame()
    {
        if (chopAction.action != null && chopAction.action.WasPressedThisFrame())
        {
            return true;
        }

        if (enableKeyboardMouseChopFallback && WasKeyboardMouseChopPressedThisFrame())
        {
            return true;
        }

        return useRightHandInteractorActivateFallback && WasRightHandInteractorActivatePressedThisFrame();
    }

    private static bool IsKeyboardMouseChopHeld()
    {
        return Keyboard.current != null &&
               Mouse.current != null &&
               Keyboard.current.spaceKey.isPressed &&
               Mouse.current.leftButton.isPressed;
    }

    private static bool WasKeyboardMouseChopPressedThisFrame()
    {
        if (Keyboard.current == null || Mouse.current == null)
        {
            return false;
        }

        return (Keyboard.current.spaceKey.isPressed && Mouse.current.leftButton.wasPressedThisFrame) ||
               (Mouse.current.leftButton.isPressed && Keyboard.current.spaceKey.wasPressedThisFrame);
    }

    private static bool IsRightHandInteractorActivateHeld()
    {
        XRBaseInputInteractor[] interactors = FindObjectsByType<XRBaseInputInteractor>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        foreach (XRBaseInputInteractor interactor in interactors)
        {
            if (!IsRightHandInteractor(interactor))
            {
                continue;
            }

            if (interactor.activateInput.ReadIsPerformed() ||
                interactor.logicalActivateState.isPerformed ||
                interactor.logicalActivateState.active)
            {
                return true;
            }
        }

        return false;
    }

    private static bool WasRightHandInteractorActivatePressedThisFrame()
    {
        XRBaseInputInteractor[] interactors = FindObjectsByType<XRBaseInputInteractor>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        foreach (XRBaseInputInteractor interactor in interactors)
        {
            if (!IsRightHandInteractor(interactor))
            {
                continue;
            }

            if (interactor.activateInput.ReadWasPerformedThisFrame() ||
                interactor.logicalActivateState.wasPerformedThisFrame)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRightHandInteractor(XRBaseInputInteractor interactor)
    {
        return interactor != null &&
               interactor.gameObject.scene.IsValid() &&
               interactor.handedness == InteractorHandedness.Right;
    }

    private bool TryAcceptCarriedIngredientForChop()
    {
        AvatarHandCarryController[] carryControllers = FindObjectsByType<AvatarHandCarryController>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        foreach (AvatarHandCarryController carryController in carryControllers)
        {
            if (carryController == null ||
                !carryController.CanProcessLocalInputNow ||
                !carryController.HasStashedItem)
            {
                continue;
            }

            if (carryController.TryReleaseStashedItemToCuttingBoard(this))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsAnyChopHeld(bool localChopHeld)
    {
        PruneExpiredRemoteChoppers();
	
        ulong localClientId = GetLocalChopperClientId();
        bool localHeld = playerInRange && localChopHeld;

        if (localHeld && TryAcquireChopLock(localClientId))
        {
            return true;
        }

        if (activeChopperClientId == localClientId && !localHeld)
        {
            ReleaseChopLock(localClientId);
        }

        if (activeChopperClientId != NoActiveChopperClientId)
        {
            return remoteChopTimes.ContainsKey(activeChopperClientId);
        }

        foreach (System.Collections.Generic.KeyValuePair<ulong, float> entry in remoteChopTimes)
        {
            if (TryAcquireChopLock(entry.Key))
            {
                return true;
            }
        }

        return false;
    }

    private void PruneExpiredRemoteChoppers()
    {
        if (remoteChopTimes.Count == 0)
        {
            return;
        }

        s_ExpiredRemoteChoppers.Clear();

        foreach (System.Collections.Generic.KeyValuePair<ulong, float> entry in remoteChopTimes)
        {
            if (Time.time - entry.Value > RemoteChopTimeoutSeconds)
            {
                s_ExpiredRemoteChoppers.Add(entry.Key);
            }
        }

        for (int i = 0; i < s_ExpiredRemoteChoppers.Count; i++)
        {
            ReleaseRemoteChop(s_ExpiredRemoteChoppers[i]);
        }

        s_ExpiredRemoteChoppers.Clear();
    }

    private static readonly System.Collections.Generic.List<ulong> s_ExpiredRemoteChoppers =
        new System.Collections.Generic.List<ulong>();

    private void ReleaseRemoteChop(ulong clientId)
    {
        remoteChopTimes.Remove(clientId);
        ReleaseChopLock(clientId);
    }

    private bool TryAcquireChopLock(ulong clientId)
    {
        if (activeChopperClientId == NoActiveChopperClientId)
        {
            activeChopperClientId = clientId;
            LogBoardActionLock("BOARD_ACTION_LOCK_ACQUIRED", $"holder={FormatOutputClientId(clientId)}");
            return true;
        }

        return activeChopperClientId == clientId;
    }

    private void ReleaseChopLock(ulong clientId)
    {
        if (activeChopperClientId == clientId)
        {
            activeChopperClientId = NoActiveChopperClientId;
            LogBoardActionLock("BOARD_ACTION_LOCK_RELEASED", $"releasedClient={FormatOutputClientId(clientId)}");
        }
    }

    private void ReleaseBoardActionLock(string reason)
    {
        if (activeChopperClientId == NoActiveChopperClientId && remoteChopTimes.Count == 0)
        {
            return;
        }

        ulong previousChopperClientId = activeChopperClientId;
        activeChopperClientId = NoActiveChopperClientId;
        remoteChopTimes.Clear();
        LogBoardActionLock("BOARD_ACTION_LOCK_RELEASED", $"reason={reason}, previousChopper={FormatOutputClientId(previousChopperClientId)}");
    }

    private void LogBoardActionLock(string eventName, string detail)
    {
        DevFlowLog.Log(
            "BOARD_ACTION_LOCK",
            eventName,
            gameObject,
            detail,
            null,
            $"occupied={isOccupied}, hasIngredient={currentIngredientObject != null}, hasOutput={currentOutputObject != null}, activeChopper={FormatOutputClientId(activeChopperClientId)}");
    }

    private static ulong GetLocalChopperClientId()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            return NetworkManager.Singleton.LocalClientId;
        }

        return NetworkManager.ServerClientId;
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

    private void TakeServerOwnershipIfNeeded(GameObject ingredient)
    {
        if (!IsNetworkActive() || !NetworkManager.Singleton.IsServer || ingredient == null)
        {
            return;
        }

        if (ingredient.TryGetComponent(out NetworkObject networkObject) &&
            networkObject.IsSpawned &&
            networkObject.OwnerClientId != NetworkManager.ServerClientId)
        {
            networkObject.ChangeOwnership(NetworkManager.ServerClientId);
        }
    }

    private void HandleClientChopping()
    {
        bool chopPressedThisFrame = IsLocalChopPressedThisFrame();
        bool chopHeld = IsLocalChopHeld();

        if (!isOccupied && playerInRange && (chopPressedThisFrame || chopHeld))
        {
            TryAcceptCarriedIngredientForChop();
        }

        SendClientChopInput(chopHeld);
    }

    private void SendClientChopInput(bool localChopHeld)
    {
        if (boardIndex < 0 || !playerInRange)
        {
            SendClientChopInputIfChanged(false, false);
            return;
        }

        bool forceSend = localChopHeld && Time.time >= nextClientChopSendTime;
        SendClientChopInputIfChanged(localChopHeld, forceSend);
    }

    private void SendClientChopInputIfChanged(bool isHeld, bool forceSend)
    {
        if (!IsNetworkClientOnly())
        {
            return;
        }

        if (!forceSend && isHeld == lastClientChopHeld)
        {
            return;
        }

        lastClientChopHeld = isHeld;
        nextClientChopSendTime = Time.time + ClientChopSendInterval;

        FastBufferWriter writer = new FastBufferWriter(sizeof(float) * 3 + sizeof(bool), Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(GetBoardMessagePosition());
        writer.WriteValueSafe(isHeld);
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(ChopInputMessageName, NetworkManager.ServerClientId, writer);
        writer.Dispose();
    }

    private void BroadcastChopEffect()
    {
        if (!IsNetworkActive() || !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        FastBufferWriter writer = new FastBufferWriter(sizeof(float) * 3, Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(GetBoardMessagePosition());
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessageToAll(ChopEffectMessageName, writer);
        writer.Dispose();
    }

    private Vector3 GetBoardMessagePosition()
    {
        if (placedIngredientPoint != null)
        {
            return placedIngredientPoint.position;
        }

        return transform.position;
    }

    private bool IsLocalPlayerInRange()
    {
        NetworkObject localPlayerObject = GetLocalPlayerObject();
        if (IsNetworkPlayerObjectInRange(localPlayerObject))
        {
            return true;
        }

        return useTrackedPlayerPoseForRange && IsAnyLocalTrackedPoseInRange();
    }

    private bool IsClientPlayerInRange(ulong clientId)
    {
        NetworkObject clientPlayerObject = GetClientPlayerObject(clientId);
        return IsNetworkPlayerObjectInRange(clientPlayerObject);
    }

    private bool IsNetworkPlayerObjectInRange(NetworkObject playerObject)
    {
        if (playerObject == null)
        {
            return false;
        }

        Transform playerTransform = playerObject.transform;

        if (IsPositionInPlayerRange(playerTransform.position))
        {
            return true;
        }

        if (!useTrackedPlayerPoseForRange)
        {
            return false;
        }

        return IsNamedChildInPlayerRange(playerTransform, "Head") ||
               IsNamedChildInPlayerRange(playerTransform, "LeftHand") ||
               IsNamedChildInPlayerRange(playerTransform, "RightHand");
    }

    private bool IsPositionInPlayerRange(Vector3 playerPosition)
    {
        Vector3 detectPosition = playerDetectPoint != null
            ? playerDetectPoint.position
            : transform.position;

        return Vector3.Distance(playerPosition, detectPosition) <= playerDetectRadius;
    }

    private bool IsNamedChildInPlayerRange(Transform root, string childName)
    {
        if (root == null || string.IsNullOrEmpty(childName))
        {
            return false;
        }

        Transform[] children = root.GetComponentsInChildren<Transform>(true);

        foreach (Transform child in children)
        {
            if (child != null && child.name == childName && IsPositionInPlayerRange(child.position))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsAnyLocalTrackedPoseInRange()
    {
        Camera mainCamera = Camera.main;

        if (mainCamera != null && IsPositionInPlayerRange(mainCamera.transform.position))
        {
            return true;
        }

        XRBaseInteractor[] interactors = FindObjectsByType<XRBaseInteractor>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        foreach (XRBaseInteractor interactor in interactors)
        {
            if (interactor == null ||
                !interactor.gameObject.scene.IsValid() ||
                interactor.handedness == InteractorHandedness.None)
            {
                continue;
            }

            if (IsPositionInPlayerRange(interactor.transform.position))
            {
                return true;
            }
        }

        return false;
    }

    private static NetworkObject GetLocalPlayerObject()
    {
        if (NetworkManager.Singleton == null ||
            NetworkManager.Singleton.SpawnManager == null)
        {
            return null;
        }

        return NetworkManager.Singleton.LocalClient.PlayerObject;
    }

    private static NetworkObject GetClientPlayerObject(ulong clientId)
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient client))
        {
            return null;
        }

        return client.PlayerObject;
    }

    private static CuttingBoardController FindNearestBoard(Vector3 position)
    {
        CuttingBoardController nearestBoard = null;
        float nearestSqrDistance = float.MaxValue;

        for (int i = 0; i < Boards.Count; i++)
        {
            CuttingBoardController board = Boards[i];
            if (board == null)
            {
                continue;
            }

            float sqrDistance = (board.GetBoardMessagePosition() - position).sqrMagnitude;
            if (sqrDistance < nearestSqrDistance)
            {
                nearestSqrDistance = sqrDistance;
                nearestBoard = board;
            }
        }

        return nearestBoard;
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
        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(AcceptIngredientMessageName, OnAcceptIngredientMessage);
        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(ChopInputMessageName, OnChopInputMessage);
    }

    private static void RegisterClientMessages()
    {
        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(ChopEffectMessageName, OnChopEffectMessage);
    }

    private void SendAcceptIngredientRequest(GameObject item)
    {
        if (item == null ||
            NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsClient ||
            NetworkManager.Singleton.IsServer ||
            NetworkManager.Singleton.CustomMessagingManager == null ||
            !item.TryGetComponent(out NetworkObject networkObject) ||
            !networkObject.IsSpawned)
        {
            return;
        }

        FastBufferWriter writer = new FastBufferWriter(sizeof(ulong) + sizeof(float) * 3, Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(networkObject.NetworkObjectId);
        writer.WriteValueSafe(GetBoardMessagePosition());
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
            AcceptIngredientMessageName,
            NetworkManager.ServerClientId,
            writer);
        writer.Dispose();
    }

    private static void OnAcceptIngredientMessage(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out ulong ingredientNetworkObjectId);
        reader.ReadValueSafe(out Vector3 boardPosition);

        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer ||
            NetworkManager.Singleton.SpawnManager == null ||
            !NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(ingredientNetworkObjectId, out NetworkObject ingredientNetworkObject))
        {
            return;
        }

        CuttingBoardController board = FindNearestBoard(boardPosition);
        if (board == null)
        {
            return;
        }

        Rigidbody ingredientRb = ingredientNetworkObject.GetComponent<Rigidbody>();
        if (ingredientRb == null)
        {
            ingredientRb = ingredientNetworkObject.GetComponentInParent<Rigidbody>();
        }

        board.TryAcceptIngredient(ingredientNetworkObject.gameObject, ingredientRb);
    }

    private static void OnChopInputMessage(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out Vector3 boardPosition);
        reader.ReadValueSafe(out bool isHeld);

        CuttingBoardController board = FindNearestBoard(boardPosition);
        if (board == null)
        {
            return;
        }

        if (!isHeld ||
            !board.isOccupied ||
            board.currentOutputObject != null ||
            (board.requireServerRangeForRemoteChop && !board.IsClientPlayerInRange(senderClientId)))
        {
            board.ReleaseRemoteChop(senderClientId);
            return;
        }

        if (board.activeChopperClientId != NoActiveChopperClientId &&
            board.activeChopperClientId != senderClientId)
        {
            return;
        }

        board.remoteChopTimes[senderClientId] = Time.time;
    }

    private static void OnChopEffectMessage(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out Vector3 boardPosition);

        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
        {
            return;
        }

        CuttingBoardController board = FindNearestBoard(boardPosition);
        if (board == null)
        {
            return;
        }

        board.PlayLocalChopEffect();
    }

    // =====================================================
    // Reset
    // =====================================================

    private void ResetBoard()
    {
        isOccupied = false;
        playerInRange = false;
        isHighlighted = false;

        chopTimer = 0f;
        nextEffectTime = 0f;

        currentIngredientTag = "";
        currentIngredientObject = null;
        currentOutputObject = null;
        ReleaseBoardActionLock("board-reset");

        SetHighlight(false);
    }

    // =====================================================
    // Validation
    // =====================================================

    private bool ValidateReferences()
    {
        bool isValid =
            playerDetectPoint != null &&
            placedIngredientPoint != null;

        if (enableAutoSnap)
        {
            isValid = isValid && ingredientDetectPoint != null;
        }

        if (!isValid && !hasLoggedMissingReferences)
        {
            Debug.LogWarning(
                $"{name}: Missing required references. " +
                $"playerDetectPoint={playerDetectPoint != null}, " +
                $"placedIngredientPoint={placedIngredientPoint != null}, " +
                $"ingredientDetectPoint={ingredientDetectPoint != null}"
            );

            hasLoggedMissingReferences = true;
        }

        return isValid;
    }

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

        if (playerDetectPoint != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(
                playerDetectPoint.position,
                playerDetectRadius
            );
        }

        if (placedIngredientPoint != null)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawWireSphere(
                placedIngredientPoint.position,
                0.08f
            );
        }

        if (outputSpawnPoint != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(
                outputSpawnPoint.position + Vector3.up * outputSpawnHeightOffset,
                0.08f
            );
        }
    }
}
