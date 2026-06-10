using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Networked grab ownership controller.
///
/// Prevents multiple clients from grabbing the same object
/// simultaneously by maintaining a server-authoritative
/// ownership lock and synchronizing grab state across clients.
/// </summary>
public class NetworkGrabOwnership : NetworkBehaviour, IXRSelectFilter
{
    #region Constants

    private const ulong NoHolderClientId = ulong.MaxValue;

    // Custom message names
    private const string GrabRequestMessageName =
        "NetworkGrabOwnership_GrabRequest";

    private const string ReleaseRequestMessageName =
        "NetworkGrabOwnership_ReleaseRequest";

    private const string DenyGrabMessageName =
        "NetworkGrabOwnership_DenyGrab";

    // Request throttling
    private const float OwnershipRequestIntervalSeconds = 0.1f;
    private const float TryPickupEventIntervalSeconds = 0.25f;

    #endregion

    #region Static Registration State

    private static NetworkManager registeredNetworkManager = null;
    private static bool serverMessagesRegistered = false;
    private static bool clientMessagesRegistered = false;

    #endregion

    #region Component References and Timers

    private XRGrabInteractable grabInteractable;

    private float nextOwnershipRequestTime = 0f;
    private float nextTryPickupEventTime = 0f;

    public bool canProcess => isActiveAndEnabled;

    #endregion

    #region Networked Grab Lock State
    private readonly NetworkVariable<bool> isHeld = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<ulong> holderClientId = new NetworkVariable<ulong>(
        NoHolderClientId,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);
    #endregion
    private void Awake()
    {
        grabInteractable = GetComponent<XRGrabInteractable>();
        if (grabInteractable != null)
        {
            grabInteractable.throwOnDetach = false;
        }

        RegisterNetworkMessages();
    }

    private void Start()
    {
        RegisterNetworkMessages();
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        isHeld.OnValueChanged += OnHeldStateChanged;
        holderClientId.OnValueChanged += OnHolderChanged;
        ApplyLocalInteractionState();
        RegisterNetworkMessages();
        LogFlow("NETWORK_SPAWN");
    }

    public override void OnNetworkDespawn()
    {
        isHeld.OnValueChanged -= OnHeldStateChanged;
        holderClientId.OnValueChanged -= OnHolderChanged;

        base.OnNetworkDespawn();
    }

    private void OnEnable()
    {
        if (grabInteractable == null)
        {
            return;
        }

        grabInteractable.selectFilters.Remove(this);
        grabInteractable.selectFilters.Add(this);
        grabInteractable.selectEntered.AddListener(OnGrab);
        grabInteractable.selectExited.AddListener(OnRelease);
    }

    private void OnDisable()
    {
        if (grabInteractable == null)
        {
            return;
        }

        grabInteractable.selectFilters.Remove(this);
        grabInteractable.selectEntered.RemoveListener(OnGrab);
        grabInteractable.selectExited.RemoveListener(OnRelease);
    }

    #region Public API
    public bool IsHeldByAnyClient => isHeld.Value && holderClientId.Value != NoHolderClientId;

    public void ReleaseHoldLockForLocalClient(string reason)
    {
        if (NetworkObject == null || !NetworkObject.IsSpawned || NetworkManager.Singleton == null)
        {
            return;
        }

        ulong localClientId = NetworkManager.Singleton.LocalClientId;

        if (!isHeld.Value || holderClientId.Value != localClientId)
        {
            return;
        }

        LogFlow("RELEASE_HELD_LOCK_FOR_LOCAL_CLIENT", $"reason={reason}");

        if (NetworkManager.Singleton.IsServer)
        {
            ServerTryEndGrab(localClientId);
        }
        else
        {
            ReleaseGrabOwnership();
        }
    }


    public static bool IsClientHoldingObject(ulong clientId)
    {
        NetworkGrabOwnership[] grabOwnerships = FindObjectsByType<NetworkGrabOwnership>(FindObjectsSortMode.None);
        for (int i = 0; i < grabOwnerships.Length; i++)
        {
            NetworkGrabOwnership grabOwnership = grabOwnerships[i];
            if (grabOwnership == null ||
                grabOwnership.NetworkObject == null ||
                !grabOwnership.NetworkObject.IsSpawned)
            {
                continue;
            }

            if (grabOwnership.isHeld.Value && grabOwnership.holderClientId.Value == clientId)
            {
                return true;
            }
        }

        return false;
    }

    public void ServerClearHoldLock()
    {
        if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        if (NetworkObject == null || !NetworkObject.IsSpawned)
        {
            return;
        }

        ulong previousHolderClientId = holderClientId.Value;
        if (previousHolderClientId != NoHolderClientId)
        {
            ForceReleaseClientSelection(previousHolderClientId);
        }

        isHeld.Value = false;
        holderClientId.Value = NoHolderClientId;
        LogFlow("SERVER_CLEAR_HOLD_LOCK", $"previousHolder={FormatClientId(previousHolderClientId)}");
    }

    public void ServerResetReleasedGrabState(string reason)
    {
        if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        if (NetworkObject == null || !NetworkObject.IsSpawned)
        {
            return;
        }

        ulong previousHolderClientId = holderClientId.Value;
        bool wasHeld = isHeld.Value;

        if (previousHolderClientId != NoHolderClientId)
        {
            ForceReleaseClientSelection(previousHolderClientId);
        }

        ForceReleaseLocalSelection();

        isHeld.Value = false;
        holderClientId.Value = NoHolderClientId;
        LogFlow("SERVER_RESET_RELEASED_GRAB_STATE", $"reason={reason}, wasHeld={wasHeld}, previousHolder={FormatClientId(previousHolderClientId)}");
    }
    #endregion

    #region XR Interaction Callbacks

    /// <summary>
    /// XR selection filter that validates whether the
    /// local client is allowed to begin a grab operation.
    /// </summary>
    public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
    {
        if (NetworkManager.Singleton == null ||
            NetworkObject == null ||
            !NetworkObject.IsSpawned)
        {
            return true;
        }

        if (CarryableItemState.IsStashed(gameObject))
        {
            return false;
        }

        if (!IsOwnershipInteractor(interactor))
        {
            LogFlow("SELECT_FILTER_SKIP_LOCK_FOR_NON_PLAYER_INTERACTOR", $"interactor={FormatInteractor(interactor)}");
            return true;
        }

        ulong localClientId = NetworkManager.Singleton.LocalClientId;

        LogTryToPickupThrottled(
            $"interactor={FormatInteractor(interactor)}"
        );

        if (isHeld.Value &&
            holderClientId.Value != NoHolderClientId &&
            holderClientId.Value != localClientId)
        {
            LogTryToPickupThrottled(
                $"failed_held_by={FormatClientId(holderClientId.Value)}"
            );

            return false;
        }

        if (NetworkManager.Singleton.IsServer)
        {
            ServerTryBeginGrab(localClientId);
            return true;
        }

        if (NetworkObject.OwnerClientId != localClientId &&
            holderClientId.Value != localClientId)
        {
            RequestGrabOwnershipThrottled();
        }

        return true;
    }

    private void OnGrab(SelectEnterEventArgs args)
    {
        if (NetworkObject == null || !NetworkObject.IsSpawned || NetworkManager.Singleton == null)
        {
            return;
        }

        if (CarryableItemState.IsStashed(gameObject))
        {
            ForceReleaseLocalSelection();
            return;
        }

        LogFlow("SELECT_ENTER_ON_GRAB", $"interactor={FormatInteractor(args.interactorObject)}");

        if (!IsOwnershipInteractor(args.interactorObject))
        {
            LogFlow("ON_GRAB_SKIP_LOCK_FOR_NON_PLAYER_INTERACTOR", $"interactor={FormatInteractor(args.interactorObject)}");
            return;
        }

        ulong localClientId = NetworkManager.Singleton.LocalClientId;
        if (isHeld.Value && holderClientId.Value != localClientId)
        {
            LogInteractionEvent(
                "Pickup",
                $"failed_held_by={FormatClientId(holderClientId.Value)}"
            );

            LogFlow("ON_GRAB_FORCE_RELEASE", $"reason=held-by-other, local={FormatClientId(localClientId)}");
            ForceReleaseLocalSelection();
            return;
        }

        PrepareForLocalGrab();
        LogInteractionEvent(
            "Pickup",
            $"success_interactor={FormatInteractor(args.interactorObject)}"
        );

        if (NetworkManager.Singleton.IsServer)
        {
            ServerTryBeginGrab(localClientId);
        }
        else
        {
            RequestGrabOwnership();
        }
    }

    private void OnRelease(SelectExitEventArgs args)
    {
        if (NetworkObject == null || !NetworkObject.IsSpawned)
        {
            return;
        }

        if (CarryableItemState.IsStashed(gameObject))
        {
            LogFlow("SELECT_EXIT_KEEP_LOCK_FOR_AVATAR_HAND_STASH", $"interactor={FormatInteractor(args.interactorObject)}");
            return;
        }

        LogFlow("SELECT_EXIT_ON_RELEASE", $"interactor={FormatInteractor(args.interactorObject)}");

        LogInteractionEvent(
            "Release",
            $"success_interactor={FormatInteractor(args.interactorObject)}"
        );

        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
        {
            ServerTryEndGrab(NetworkManager.Singleton.LocalClientId);
        }
        else
        {
            ReleaseGrabOwnership();
        }
    }
    #endregion

    #region Server Ownership Control
    private void ServerTryBeginGrab(ulong clientId)
    {
        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        LogFlow("SERVER_BEGIN_GRAB_REQUEST", $"requester={FormatClientId(clientId)}");

        if (isHeld.Value && holderClientId.Value != clientId)
        {
            LogFlow("SERVER_BEGIN_GRAB_DENIED", $"requester={FormatClientId(clientId)}, reason=held-by-{FormatClientId(holderClientId.Value)}");
            SendDenyGrabMessage(clientId);
            return;
        }

        if (NetworkObject.OwnerClientId != clientId)
        {
            LogFlow("SERVER_CHANGE_OWNER", $"from={FormatClientId(NetworkObject.OwnerClientId)}, to={FormatClientId(clientId)}");
            NetworkObject.ChangeOwnership(clientId);
        }

        isHeld.Value = true;
        holderClientId.Value = clientId;
        LogFlow("LOCK_ACQUIRED", $"holderSetTo={FormatClientId(clientId)}");
    }

    private void ServerTryEndGrab(ulong clientId)
    {
        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        if (!isHeld.Value || holderClientId.Value != clientId)
        {
            return;
        }

        isHeld.Value = false;
        holderClientId.Value = NoHolderClientId;
        LogFlow("LOCK_RELEASED", $"releasedClient={FormatClientId(clientId)}");
    }

    #endregion

    #region Network State Synchronization
    private void OnHeldStateChanged(bool previousValue, bool newValue)
    {
        ApplyLocalInteractionState();
    }

    private void OnHolderChanged(ulong previousValue, ulong newValue)
    {
        ApplyLocalInteractionState();
    }

    private void ApplyLocalInteractionState()
    {
        if (grabInteractable == null || NetworkManager.Singleton == null)
        {
            return;
        }

        bool heldByLocalClient =
            isHeld.Value &&
            holderClientId.Value == NetworkManager.Singleton.LocalClientId;

        if (heldByLocalClient)
        {
            PrepareForLocalGrab();
        }

        bool heldBySomeoneElse =
            isHeld.Value &&
            holderClientId.Value != NoHolderClientId &&
            holderClientId.Value != NetworkManager.Singleton.LocalClientId;

        if (heldBySomeoneElse)
        {
            ForceReleaseLocalSelection();
        }
    }
    #endregion

    #region Local Interaction Handling
    private void DenyLocalGrab()
    {
        LogInteractionEvent("PickupDenied", "deny_message_received");
        LogFlow("DENY_RECEIVED_FORCE_RELEASE");
        ForceReleaseLocalSelection();
    }

    private void ForceReleaseClientSelection(ulong clientId)
    {
        LogFlow("SEND_FORCE_RELEASE_TO_CLIENT", $"target={FormatClientId(clientId)}");
        SendDenyGrabMessage(clientId);
    }

    private void ForceReleaseLocalSelection()
    {
        if (grabInteractable == null || !grabInteractable.isSelected)
        {
            LogFlow("FORCE_RELEASE_LOCAL_SKIPPED", "reason=not-selected-or-no-grab-interactable");
            return;
        }

        IXRSelectInteractor interactor = grabInteractable.firstInteractorSelecting;
        if (interactor == null || grabInteractable.interactionManager == null)
        {
            LogFlow("FORCE_RELEASE_LOCAL_SKIPPED", "reason=no-interactor-or-manager");
            return;
        }

        LogFlow("FORCE_RELEASE_LOCAL_SELECT_EXIT", $"interactor={FormatInteractor(interactor)}");
        grabInteractable.interactionManager.SelectExit(interactor, grabInteractable);
    }

    private void PrepareForLocalGrab()
    {
        if (grabInteractable != null)
        {
            grabInteractable.throwOnDetach = false;
        }

        Rigidbody[] rigidbodies = GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < rigidbodies.Length; i++)
        {
            Rigidbody rb = rigidbodies[i];
            if (rb == null)
            {
                continue;
            }

            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            rb.useGravity = false;
        }
    }
    #endregion

    #region Ownership Requests
    private void RequestGrabOwnership()
    {
        LogFlow("REQUEST_OWNERSHIP_SEND", $"requester={FormatLocalClientId()}");
        RequestGrabOwnershipServerRpc();
        SendGrabRequestMessage();
    }

    private void RequestGrabOwnershipThrottled()
    {
        if (Time.time < nextOwnershipRequestTime)
        {
            return;
        }

        nextOwnershipRequestTime = Time.time + OwnershipRequestIntervalSeconds;
        RequestGrabOwnership();
    }

    [ServerRpc(RequireOwnership = false)]
    private void RequestGrabOwnershipServerRpc(ServerRpcParams rpcParams = default)
    {
        LogFlow("SERVER_RPC_GRAB_REQUEST", $"sender={FormatClientId(rpcParams.Receive.SenderClientId)}");
        ServerTryBeginGrab(rpcParams.Receive.SenderClientId);
    }

    private void ReleaseGrabOwnership()
    {
        ReleaseGrabOwnershipServerRpc();
        SendReleaseRequestMessage();
    }

    [ServerRpc(RequireOwnership = false)]
    private void ReleaseGrabOwnershipServerRpc(ServerRpcParams rpcParams = default)
    {
        LogFlow("SERVER_RPC_RELEASE_REQUEST", $"sender={FormatClientId(rpcParams.Receive.SenderClientId)}");
        ServerTryEndGrab(rpcParams.Receive.SenderClientId);
    }

    private void SendGrabRequestMessage()
    {
        SendGrabStateRequestMessage(GrabRequestMessageName);
    }

    private void SendReleaseRequestMessage()
    {
        SendGrabStateRequestMessage(ReleaseRequestMessageName);
    }

    private void SendGrabStateRequestMessage(string messageName)
    {
        if (NetworkManager.Singleton == null ||
            NetworkObject == null ||
            !NetworkObject.IsSpawned)
        {
            return;
        }

        FastBufferWriter writer = new FastBufferWriter(sizeof(ulong), Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(NetworkObject.NetworkObjectId);
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
            messageName,
            NetworkManager.ServerClientId,
            writer);
        writer.Dispose();
        LogFlow("CUSTOM_MESSAGE_SENT", $"message={messageName}, target={FormatClientId(NetworkManager.ServerClientId)}");
    }

    private void SendDenyGrabMessage(ulong targetClientId)
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer ||
            NetworkObject == null ||
            !NetworkObject.IsSpawned)
        {
            return;
        }

        FastBufferWriter writer = new FastBufferWriter(sizeof(ulong), Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(NetworkObject.NetworkObjectId);
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
            DenyGrabMessageName,
            targetClientId,
            writer);
        writer.Dispose();
        LogFlow("DENY_MESSAGE_SENT", $"target={FormatClientId(targetClientId)}");
    }

    #endregion

    #region Custom Message Registration
    private static void RegisterNetworkMessages()
    {
        NetworkManager networkManager = NetworkManager.Singleton;
        if (networkManager == null)
        {
            return;
        }

        if (registeredNetworkManager != networkManager)
        {
            registeredNetworkManager = networkManager;
            serverMessagesRegistered = false;
            clientMessagesRegistered = false;

            networkManager.OnServerStarted -= RegisterServerMessages;
            networkManager.OnClientStarted -= RegisterClientMessages;
            networkManager.OnServerStarted += RegisterServerMessages;
            networkManager.OnClientStarted += RegisterClientMessages;
        }

        if (networkManager.IsListening)
        {
            if (networkManager.IsServer)
            {
                RegisterServerMessages();
            }

            if (networkManager.IsClient)
            {
                RegisterClientMessages();
            }
        }
    }

    private static void RegisterServerMessages()
    {
        if (NetworkManager.Singleton == null || serverMessagesRegistered)
        {
            return;
        }

        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
            GrabRequestMessageName,
            OnGrabRequestMessage);
        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
            ReleaseRequestMessageName,
            OnReleaseRequestMessage);
        serverMessagesRegistered = true;
    }

    private static void RegisterClientMessages()
    {
        if (NetworkManager.Singleton == null || clientMessagesRegistered)
        {
            return;
        }

        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
            DenyGrabMessageName,
            OnDenyGrabMessage);
        clientMessagesRegistered = true;
    }
    #endregion

    #region Custom Message Handlers

    // Custom messages supplement standard RPCs
    // to reduce grab ownership synchronization latency.
    private static void OnGrabRequestMessage(ulong senderClientId, FastBufferReader reader)
    {
        if (!TryGetGrabOwnershipFromMessage(reader, out NetworkGrabOwnership grabOwnership))
        {
            DevFlowLog.Log("GRAB_LOCK", "CUSTOM_GRAB_REQUEST_MISSING_OBJECT", null, $"sender={FormatClientId(senderClientId)}");
            return;
        }

        grabOwnership.LogFlow("CUSTOM_GRAB_REQUEST_RECEIVED", $"sender={FormatClientId(senderClientId)}");
        grabOwnership.ServerTryBeginGrab(senderClientId);
    }

    private static void OnReleaseRequestMessage(ulong senderClientId, FastBufferReader reader)
    {
        if (!TryGetGrabOwnershipFromMessage(reader, out NetworkGrabOwnership grabOwnership))
        {
            DevFlowLog.Log("GRAB_LOCK", "CUSTOM_RELEASE_REQUEST_MISSING_OBJECT", null, $"sender={FormatClientId(senderClientId)}");
            return;
        }

        grabOwnership.LogFlow("CUSTOM_RELEASE_REQUEST_RECEIVED", $"sender={FormatClientId(senderClientId)}");
        grabOwnership.ServerTryEndGrab(senderClientId);
    }

    private static void OnDenyGrabMessage(ulong senderClientId, FastBufferReader reader)
    {
        if (!TryGetGrabOwnershipFromMessage(reader, out NetworkGrabOwnership grabOwnership))
        {
            DevFlowLog.Log("GRAB_LOCK", "DENY_MESSAGE_MISSING_OBJECT", null, $"sender={FormatClientId(senderClientId)}");
            return;
        }

        grabOwnership.LogFlow("DENY_MESSAGE_RECEIVED", $"sender={FormatClientId(senderClientId)}");
        grabOwnership.DenyLocalGrab();
    }

    private static bool TryGetGrabOwnershipFromMessage(
        FastBufferReader reader,
        out NetworkGrabOwnership grabOwnership)
    {
        grabOwnership = null;
        reader.ReadValueSafe(out ulong networkObjectId);

        if (NetworkManager.Singleton == null ||
            NetworkManager.Singleton.SpawnManager == null ||
            !NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(networkObjectId, out NetworkObject networkObject) ||
            networkObject == null)
        {
            return false;
        }

        return networkObject.TryGetComponent(out grabOwnership);
    }

    #endregion

    #region Analytics Logging
    private void LogTryToPickupThrottled(string detail)
    {
        if (Time.time < nextTryPickupEventTime)
        {
            return;
        }

        nextTryPickupEventTime = Time.time + TryPickupEventIntervalSeconds;

        LogInteractionEvent("TryToPickup", detail);
    }

    private void LogInteractionEvent(string eventType, string detail)
    {
        if (NetworkEventReporter.Instance == null)
        {
            return;
        }

        NetworkEventReporter.Instance.LogEvent(
            eventType,
            gameObject.name,
            detail
        );
    }
    #endregion

    #region Debug Flow Logging
    private void LogFlow(string node, string detail = null)
    {
        DevFlowLog.Log(
            "GRAB_LOCK",
            node,
            gameObject,
            detail,
            $"isHeld={isHeld.Value}, holder={FormatClientId(holderClientId.Value)}",
            BuildNetworkRoleText());
    }

    private string BuildNetworkRoleText()
    {
        if (NetworkManager.Singleton == null)
        {
            return "NetworkManager=null";
        }

        string role = NetworkManager.Singleton.IsServer ? "Server" : "Client";
        string netId = NetworkObject != null && NetworkObject.IsSpawned
            ? NetworkObject.NetworkObjectId.ToString()
            : "not-spawned";
        string owner = NetworkObject != null && NetworkObject.IsSpawned
            ? FormatClientId(NetworkObject.OwnerClientId)
            : "none";

        return $"role={role}, local={FormatClientId(NetworkManager.Singleton.LocalClientId)}, netId={netId}, owner={owner}";
    }
    #endregion

    #region Utility Methods
    private static string FormatInteractor(object interactor)
    {
        if (interactor == null)
        {
            return "null";
        }

        if (interactor is Component component)
        {
            return $"{component.name}#{component.GetInstanceID()}";
        }

        return interactor.ToString();
    }

    private static bool IsOwnershipInteractor(object interactor)
    {
        if (interactor is not Component component)
        {
            return true;
        }

        string interactorName = component.name;
        return !interactorName.Contains("PlacedIngredientPoint") &&
               !interactorName.Contains("IngredientPoint") &&
               !interactorName.Contains("OutputSpawnPoint");
    }

    private static string FormatLocalClientId()
    {
        if (NetworkManager.Singleton == null)
        {
            return "NetworkManager=null";
        }

        return FormatClientId(NetworkManager.Singleton.LocalClientId);
    }

    private static string FormatClientId(ulong clientId)
    {
        return clientId == NoHolderClientId ? "None" : clientId.ToString();
    }
    #endregion
}