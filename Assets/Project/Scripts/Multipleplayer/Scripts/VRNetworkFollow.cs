using System.Collections.Generic;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class VRNetworkFollow : NetworkBehaviour
{
    private static readonly Vector3 BodyDefaultLocalPosition = Vector3.zero;
    private static readonly Vector3 HeadDefaultLocalPosition = new Vector3(0f, 1.02f, 0f);
    private static readonly Vector3 LeftHandDefaultLocalPosition = new Vector3(-0.38f, 1.294231f, 0f);
    private static readonly Vector3 RightHandDefaultLocalPosition = new Vector3(0.31f, 1.294231f, 0f);
    private static readonly Vector3 BodyMeshLocalPosition = Vector3.zero;
    private static readonly Vector3 BodyMeshLocalScale = new Vector3(1.8323066f, 1.7036984f, 0.9173416f);
    private static readonly Vector3 HeadMeshLocalPosition = new Vector3(0f, 1.42f, 0f);
    private static readonly Vector3 HeadMeshLocalScale = new Vector3(0.98898834f, 0.99064225f, 1.0041833f);
    private static readonly Vector3 LeftHandMeshLocalPosition = new Vector3(-0.58f, -0.12f, 0.6088192f);
    private static readonly Vector3 RightHandMeshLocalPosition = new Vector3(0.58f, -0.12f, 0.6088192f);
    private static readonly Vector3 HandMeshLocalScale = new Vector3(0.38898504f, 0.3197972f, 1.6290575f);
    private static readonly Dictionary<int, Vector3> trackingOriginInitialPositions = new Dictionary<int, Vector3>();

    [Header("Avatar Parts")]
    [SerializeField] private Transform body;
    [SerializeField] private Transform head;
    [SerializeField] private Transform leftHand;
    [SerializeField] private Transform rightHand;

    [Header("Local Tracking Sources")]
    [SerializeField] private XROrigin trackingOrigin;
    [SerializeField] private Transform headTrackingSource;
    [SerializeField] private Transform leftHandTrackingSource;
    [SerializeField] private Transform rightHandTrackingSource;
    [SerializeField] private string leftControllerName = "Left Controller";
    [SerializeField] private string rightControllerName = "Right Controller";

    [Header("Root Follow")]
    [SerializeField] private bool normalizeRuntimeRootScale = true;
    [SerializeField] private bool enforceCanonicalAvatarLayout = true;
    [SerializeField] private bool applyClientSpawnOffset = false;
    [SerializeField] private float clientSpawnSpacing = 2f;
    [SerializeField] private float rootHeightBelowHead = 1.2f;
    [SerializeField] private Vector3 positionOffset = Vector3.zero;
    [SerializeField] private Vector3 rotationOffset = Vector3.zero;

    [Header("Part Offsets")]
    [SerializeField] private bool hideLocalOwnerRenderers = false;
    [SerializeField] private bool hideLocalTrackingSourceRenderers = false;
    [SerializeField] private Vector3 headPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 headRotationOffset = Vector3.zero;
    [SerializeField] private Vector3 leftHandPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 leftHandRotationOffset = Vector3.zero;
    [SerializeField] private Vector3 rightHandPositionOffset = Vector3.zero;
    [SerializeField] private Vector3 rightHandRotationOffset = Vector3.zero;

    [Header("Local First Person Hands")]
    [SerializeField] private bool useHeadRelativeLocalOwnerHands = false;
    [SerializeField] private Vector3 localOwnerLeftHandViewPosition = new Vector3(-0.42f, -0.44f, 0.58f);
    [SerializeField] private Vector3 localOwnerLeftHandViewRotation = new Vector3(14f, -18f, 8f);
    [SerializeField] private Vector3 localOwnerRightHandViewPosition = new Vector3(0.42f, -0.44f, 0.58f);
    [SerializeField] private Vector3 localOwnerRightHandViewRotation = new Vector3(14f, 18f, -8f);

    [Header("Remote Avatar Visuals")]
    [SerializeField] private bool usePrefabPoseForRemoteAvatar = true;
    [SerializeField] private bool keepRemoteHandVisualsParallel = true;
    [SerializeField] private Vector3 remoteHandVisualRotationOffset = Vector3.zero;

    private readonly NetworkVariable<bool> rootTracked = new NetworkVariable<bool>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<Vector3> rootPosition = new NetworkVariable<Vector3>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<Quaternion> rootRotation = new NetworkVariable<Quaternion>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<bool> headTracked = new NetworkVariable<bool>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<Vector3> headPosition = new NetworkVariable<Vector3>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<Quaternion> headRotation = new NetworkVariable<Quaternion>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<bool> leftHandTracked = new NetworkVariable<bool>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<Vector3> leftHandPosition = new NetworkVariable<Vector3>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<Quaternion> leftHandRotation = new NetworkVariable<Quaternion>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<bool> rightHandTracked = new NetworkVariable<bool>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<Vector3> rightHandPosition = new NetworkVariable<Vector3>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<Quaternion> rightHandRotation = new NetworkVariable<Quaternion>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    private bool missingHeadWarningLogged;
    private bool missingLeftHandWarningLogged;
    private bool missingRightHandWarningLogged;
    private Collider[] localOwnerColliders;
    private Renderer[] hiddenLocalOwnerRenderers;
    private bool[] hiddenLocalOwnerRendererEnabledStates;
    private readonly Dictionary<Renderer, bool> hiddenLocalTrackingSourceRendererEnabledStates = new Dictionary<Renderer, bool>();
    private AvatarHandCarryController handCarryController;
    private bool ownerSpawnOffsetApplied;

    public Transform RightHandTransform
    {
        get
        {
            BindAvatarParts();
            return rightHand;
        }
    }

    public bool IsLocalOwnerAvatar => IsSpawned && IsOwner;

    private void Awake()
    {
        NormalizeRuntimeRootScale();
        BindAvatarParts();
        ApplyCanonicalAvatarLayout(true);
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        BindAvatarParts();
        ApplyCanonicalAvatarLayout(false);

        if (!IsOwner)
        {
            return;
        }

        DisableLocalOwnerRenderersIfNeeded();
        DisableLocalOwnerColliders();
        BindLocalTrackingSources();
        ApplyOwnerSpawnOffsetIfNeeded();
        HideLocalTrackingSourceRenderersIfNeeded();
        EnsureOwnerHandCarryController();
    }

    public override void OnNetworkDespawn()
    {
        handCarryController?.ForceReturnStashedItem();
        RestoreLocalTrackingSourceRenderers();
        RestoreLocalOwnerRenderers();
        RestoreLocalOwnerColliders();
        base.OnNetworkDespawn();
    }

    private void Update()
    {
        if (!IsOwner)
        {
            return;
        }

        BindLocalTrackingSources();
        ApplyOwnerSpawnOffsetIfNeeded();
        HideLocalTrackingSourceRenderersIfNeeded();
        EnsureOwnerHandCarryController();
        WriteOwnerPose();
    }

    private void LateUpdate()
    {
        ApplyNetworkPose();
        ApplyLocalOwnerFirstPersonHandPose();
        ApplyCanonicalAvatarLayout(ShouldUsePrefabPoseForRemoteAvatar());
        ApplyRemoteParallelHandVisuals();
    }

    private bool ShouldUsePrefabPoseForRemoteAvatar()
    {
        return usePrefabPoseForRemoteAvatar && !IsOwner;
    }

    private void BindAvatarParts()
    {
        body ??= FindChildByName("Body") ?? FindChildByName("BodyMesh");
        head ??= FindChildByName("Head") ?? FindChildByName("head");
        leftHand ??= FindChildByName("LeftHand");
        rightHand ??= FindChildByName("RightHand");
    }

    private void NormalizeRuntimeRootScale()
    {
        if (!normalizeRuntimeRootScale)
        {
            return;
        }

        transform.localScale = Vector3.one;
    }

    private void ApplyCanonicalAvatarLayout(bool resetDefaultAnchorPositions)
    {
        if (!enforceCanonicalAvatarLayout)
        {
            return;
        }

        if (normalizeRuntimeRootScale)
        {
            transform.localScale = Vector3.one;
        }

        ApplyCanonicalPartLayout(
            body,
            "BodyMesh",
            BodyDefaultLocalPosition,
            BodyMeshLocalPosition,
            BodyMeshLocalScale,
            resetDefaultAnchorPositions);
        ApplyCanonicalPartLayout(
            head,
            "HeadMesh",
            HeadDefaultLocalPosition,
            HeadMeshLocalPosition,
            HeadMeshLocalScale,
            resetDefaultAnchorPositions);
        ApplyCanonicalPartLayout(
            leftHand,
            "LeftHandMesh",
            LeftHandDefaultLocalPosition,
            LeftHandMeshLocalPosition,
            HandMeshLocalScale,
            resetDefaultAnchorPositions);
        ApplyCanonicalPartLayout(
            rightHand,
            "RightHandMesh",
            RightHandDefaultLocalPosition,
            RightHandMeshLocalPosition,
            HandMeshLocalScale,
            resetDefaultAnchorPositions);
    }

    private static void ApplyCanonicalPartLayout(
        Transform part,
        string meshName,
        Vector3 defaultPartLocalPosition,
        Vector3 meshLocalPosition,
        Vector3 meshLocalScale,
        bool resetDefaultAnchorPosition)
    {
        if (part == null)
        {
            return;
        }

        if (resetDefaultAnchorPosition)
        {
            part.localPosition = defaultPartLocalPosition;
            part.localRotation = Quaternion.identity;
        }

        part.localScale = Vector3.one;

        Transform mesh = FindChildByName(part, meshName);

        if (mesh == null)
        {
            return;
        }

        mesh.localPosition = meshLocalPosition;
        mesh.localRotation = Quaternion.identity;
        mesh.localScale = meshLocalScale;
    }

    private void EnsureOwnerHandCarryController()
    {
        if (!IsOwner || rightHand == null)
        {
            return;
        }

        handCarryController ??= GetComponent<AvatarHandCarryController>();

        if (handCarryController == null)
        {
            handCarryController = gameObject.AddComponent<AvatarHandCarryController>();
        }

        handCarryController.Initialize(rightHand, false, rightHandTrackingSource);
    }

    private void ApplyOwnerSpawnOffsetIfNeeded()
    {
        if (!applyClientSpawnOffset ||
            ownerSpawnOffsetApplied ||
            !IsOwner ||
            trackingOrigin == null)
        {
            return;
        }

        int trackingOriginId = trackingOrigin.GetInstanceID();

        if (!trackingOriginInitialPositions.TryGetValue(trackingOriginId, out Vector3 initialPosition))
        {
            initialPosition = trackingOrigin.transform.position;
            trackingOriginInitialPositions.Add(trackingOriginId, initialPosition);
        }

        Vector3 spawnOffset = GetClientSpawnOffset(OwnerClientId);
        trackingOrigin.transform.position = initialPosition + spawnOffset;
        ownerSpawnOffsetApplied = true;
    }

    private Vector3 GetClientSpawnOffset(ulong clientId)
    {
        if (clientId == 0 || clientSpawnSpacing <= 0f)
        {
            return Vector3.zero;
        }

        int pairIndex = Mathf.Max(0, ((int)clientId - 1) / 2);
        float side = clientId % 2 == 1 ? 1f : -1f;
        return Vector3.right * side * clientSpawnSpacing * (pairIndex + 1);
    }

    private void BindLocalTrackingSources()
    {
        trackingOrigin ??= FindTrackingOrigin();

        if (headTrackingSource == null)
        {
            headTrackingSource = FindHeadTrackingSource(trackingOrigin);

            if (headTrackingSource != null)
            {
                Debug.Log($"[VRNetworkFollow] Bound '{headTrackingSource.name}' as head tracking source.");
            }
        }

        Transform trackingRoot = trackingOrigin != null ? trackingOrigin.transform : null;
        leftHandTrackingSource ??= FindTrackingTransform(leftControllerName, trackingRoot);
        rightHandTrackingSource ??= FindTrackingTransform(rightControllerName, trackingRoot);
        leftHandTrackingSource ??= FindInteractorTrackingSource(InteractorHandedness.Left, leftControllerName, trackingRoot);
        rightHandTrackingSource ??= FindInteractorTrackingSource(InteractorHandedness.Right, rightControllerName, trackingRoot);

        if (headTrackingSource == null && !missingHeadWarningLogged)
        {
            Debug.LogWarning("[VRNetworkFollow] Head tracking source not found. Assign it, tag the XR camera MainCamera, or keep the XR Origin active.");
            missingHeadWarningLogged = true;
        }

        if (leftHandTrackingSource == null && !missingLeftHandWarningLogged)
        {
            Debug.LogWarning($"[VRNetworkFollow] Left hand tracking source not found. Expected scene object named '{leftControllerName}' or a left-handed XRI interactor.");
            missingLeftHandWarningLogged = true;
        }

        if (rightHandTrackingSource == null && !missingRightHandWarningLogged)
        {
            Debug.LogWarning($"[VRNetworkFollow] Right hand tracking source not found. Expected scene object named '{rightControllerName}' or a right-handed XRI interactor.");
            missingRightHandWarningLogged = true;
        }
    }

    private void WriteOwnerPose()
    {
        bool hasHead = headTrackingSource != null;
        rootTracked.Value = hasHead;
        headTracked.Value = hasHead;

        if (hasHead)
        {
            Vector3 ownerHeadPosition = headTrackingSource.position + headPositionOffset;
            Quaternion ownerHeadRotation = headTrackingSource.rotation * Quaternion.Euler(headRotationOffset);

            headPosition.Value = ownerHeadPosition;
            headRotation.Value = ownerHeadRotation;

            rootPosition.Value = CalculateRootPosition(ownerHeadPosition);
            rootRotation.Value = CalculateRootRotation(ownerHeadRotation);
        }

        WritePartPose(
            leftHandTrackingSource,
            leftHandPositionOffset,
            leftHandRotationOffset,
            leftHandTracked,
            leftHandPosition,
            leftHandRotation);

        WritePartPose(
            rightHandTrackingSource,
            rightHandPositionOffset,
            rightHandRotationOffset,
            rightHandTracked,
            rightHandPosition,
            rightHandRotation);
    }

    private static void WritePartPose(
        Transform trackingSource,
        Vector3 partPositionOffset,
        Vector3 partRotationOffset,
        NetworkVariable<bool> tracked,
        NetworkVariable<Vector3> syncedPosition,
        NetworkVariable<Quaternion> syncedRotation)
    {
        bool hasTrackingSource = trackingSource != null;
        tracked.Value = hasTrackingSource;

        if (!hasTrackingSource)
        {
            return;
        }

        syncedPosition.Value = trackingSource.position + partPositionOffset;
        syncedRotation.Value = trackingSource.rotation * Quaternion.Euler(partRotationOffset);
    }

    private Vector3 CalculateRootPosition(Vector3 currentHeadPosition)
    {
        return currentHeadPosition + positionOffset - Vector3.up * rootHeightBelowHead;
    }

    private Quaternion CalculateRootRotation(Quaternion currentHeadRotation)
    {
        Vector3 euler = currentHeadRotation.eulerAngles;
        return Quaternion.Euler(0f, euler.y, 0f) * Quaternion.Euler(rotationOffset);
    }

    private void ApplyNetworkPose()
    {
        if (rootTracked.Value)
        {
            transform.SetPositionAndRotation(rootPosition.Value, rootRotation.Value);
        }

        if (headTracked.Value)
        {
            ApplyPose(head, headPosition.Value, headRotation.Value);
        }

        if (leftHandTracked.Value)
        {
            ApplyPose(leftHand, leftHandPosition.Value, leftHandRotation.Value);
        }

        if (rightHandTracked.Value)
        {
            ApplyPose(rightHand, rightHandPosition.Value, rightHandRotation.Value);
        }
    }

    private static void ApplyPose(Transform target, Vector3 position, Quaternion rotation)
    {
        if (target == null)
        {
            return;
        }

        target.SetPositionAndRotation(position, rotation);
        target.localScale = Vector3.one;
    }

    private void ApplyLocalOwnerFirstPersonHandPose()
    {
        if (!useHeadRelativeLocalOwnerHands ||
            !IsOwner ||
            headTrackingSource == null)
        {
            return;
        }

        ApplyHeadRelativePose(
            leftHand,
            localOwnerLeftHandViewPosition,
            localOwnerLeftHandViewRotation);
        ApplyHeadRelativePose(
            rightHand,
            localOwnerRightHandViewPosition,
            localOwnerRightHandViewRotation);
    }

    private void ApplyHeadRelativePose(Transform target, Vector3 localPosition, Vector3 localEulerRotation)
    {
        if (target == null)
        {
            return;
        }

        target.SetPositionAndRotation(
            headTrackingSource.TransformPoint(localPosition),
            headTrackingSource.rotation * Quaternion.Euler(localEulerRotation));
        target.localScale = Vector3.one;
    }

    private void ApplyRemoteParallelHandVisuals()
    {
        if (!keepRemoteHandVisualsParallel || IsOwner)
        {
            return;
        }

        Quaternion visualRotation = transform.rotation * Quaternion.Euler(remoteHandVisualRotationOffset);
        ApplyRemoteHandVisual(
            leftHand,
            "LeftHandMesh",
            LeftHandMeshLocalPosition,
            visualRotation);
        ApplyRemoteHandVisual(
            rightHand,
            "RightHandMesh",
            RightHandMeshLocalPosition,
            visualRotation);
    }

    private static void ApplyRemoteHandVisual(
        Transform hand,
        string meshName,
        Vector3 visualOffset,
        Quaternion visualRotation)
    {
        if (hand == null)
        {
            return;
        }

        Transform mesh = FindChildByName(hand, meshName);

        if (mesh == null)
        {
            return;
        }

        Vector3 worldPosition = hand.position + visualRotation * visualOffset;
        mesh.SetPositionAndRotation(worldPosition, visualRotation);
        mesh.localScale = HandMeshLocalScale;
    }

    private Transform FindChildByName(string childName)
    {
        Transform[] children = GetComponentsInChildren<Transform>(true);

        foreach (Transform child in children)
        {
            if (child.name == childName || child.name.Trim() == childName)
            {
                return child;
            }
        }

        return null;
    }

    private static XROrigin FindTrackingOrigin()
    {
        XROrigin[] xrOrigins = FindObjectsByType<XROrigin>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        foreach (XROrigin xrOrigin in xrOrigins)
        {
            if (xrOrigin != null &&
                xrOrigin.isActiveAndEnabled &&
                xrOrigin.Camera != null &&
                xrOrigin.Camera.isActiveAndEnabled)
            {
                return xrOrigin;
            }
        }

        foreach (XROrigin xrOrigin in xrOrigins)
        {
            if (xrOrigin != null && xrOrigin.isActiveAndEnabled)
            {
                return xrOrigin;
            }
        }

        return null;
    }

    private static Transform FindHeadTrackingSource(XROrigin preferredTrackingOrigin)
    {
        if (preferredTrackingOrigin != null && preferredTrackingOrigin.Camera != null)
        {
            return preferredTrackingOrigin.Camera.transform;
        }

        XROrigin fallbackOrigin = FindTrackingOrigin();

        if (fallbackOrigin != null && fallbackOrigin.Camera != null)
        {
            return fallbackOrigin.Camera.transform;
        }

        Camera mainCamera = Camera.main;

        if (mainCamera != null)
        {
            return mainCamera.transform;
        }

        return null;
    }

    private static Transform FindTrackingTransform(string objectName, Transform trackingRoot)
    {
        if (trackingRoot != null)
        {
            return FindChildByName(trackingRoot, objectName);
        }

        return FindSceneTransform(objectName);
    }

    private static Transform FindSceneTransform(string objectName)
    {
        if (string.IsNullOrEmpty(objectName))
        {
            return null;
        }

        GameObject foundObject = GameObject.Find(objectName);

        if (foundObject != null)
        {
            return foundObject.transform;
        }

        Transform[] sceneTransforms = FindObjectsByType<Transform>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        foreach (Transform sceneTransform in sceneTransforms)
        {
            if (sceneTransform == null)
            {
                continue;
            }

            if (!sceneTransform.gameObject.scene.IsValid())
            {
                continue;
            }

            if (sceneTransform.name == objectName)
            {
                return sceneTransform;
            }
        }

        return null;
    }

    private static Transform FindInteractorTrackingSource(
        InteractorHandedness handedness,
        string preferredAncestorName,
        Transform trackingRoot)
    {
        XRBaseInteractor[] interactors = FindObjectsByType<XRBaseInteractor>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);

        Transform fallback = null;

        foreach (XRBaseInteractor interactor in interactors)
        {
            if (interactor == null || interactor.handedness != handedness)
            {
                continue;
            }

            if (trackingRoot != null && !interactor.transform.IsChildOf(trackingRoot))
            {
                continue;
            }

            if (!interactor.gameObject.scene.IsValid())
            {
                continue;
            }

            Transform preferredAncestor = FindAncestorByName(interactor.transform, preferredAncestorName);

            if (preferredAncestor != null)
            {
                Debug.Log($"[VRNetworkFollow] Bound {handedness} hand tracking source from interactor ancestor '{preferredAncestor.name}'.");
                return preferredAncestor;
            }

            fallback ??= interactor.transform;
        }

        if (fallback != null)
        {
            Debug.Log($"[VRNetworkFollow] Bound {handedness} hand tracking source from interactor '{fallback.name}'.");
        }

        return fallback;
    }

    private static Transform FindChildByName(Transform root, string childName)
    {
        if (root == null || string.IsNullOrEmpty(childName))
        {
            return null;
        }

        Transform[] children = root.GetComponentsInChildren<Transform>(true);

        foreach (Transform child in children)
        {
            if (child != null && (child.name == childName || child.name.Trim() == childName))
            {
                return child;
            }
        }

        return null;
    }

    private static Transform FindAncestorByName(Transform child, string ancestorName)
    {
        if (child == null || string.IsNullOrEmpty(ancestorName))
        {
            return null;
        }

        Transform current = child;

        while (current != null)
        {
            if (current.name == ancestorName)
            {
                return current;
            }

            current = current.parent;
        }

        return null;
    }

    private void DisableLocalOwnerRenderersIfNeeded()
    {
        if (!hideLocalOwnerRenderers)
        {
            return;
        }

        hiddenLocalOwnerRenderers = GetComponentsInChildren<Renderer>(true);
        hiddenLocalOwnerRendererEnabledStates = new bool[hiddenLocalOwnerRenderers.Length];

        for (int i = 0; i < hiddenLocalOwnerRenderers.Length; i++)
        {
            Renderer localRenderer = hiddenLocalOwnerRenderers[i];

            if (localRenderer == null)
            {
                continue;
            }

            hiddenLocalOwnerRendererEnabledStates[i] = localRenderer.enabled;
            localRenderer.enabled = false;
        }
    }

    private void HideLocalTrackingSourceRenderersIfNeeded()
    {
        if (!hideLocalTrackingSourceRenderers)
        {
            return;
        }

        if (leftHandTrackingSource == null && rightHandTrackingSource == null)
        {
            return;
        }

        Transform trackingRoot = trackingOrigin != null ? trackingOrigin.transform : null;
        List<Renderer> renderers = new List<Renderer>();
        AddTrackingSourceRenderers(leftHandTrackingSource, leftControllerName, trackingRoot, renderers);
        AddTrackingSourceRenderers(rightHandTrackingSource, rightControllerName, trackingRoot, renderers);

        if (renderers.Count == 0)
        {
            return;
        }

        foreach (Renderer localRenderer in renderers)
        {
            if (localRenderer == null)
            {
                continue;
            }

            if (!hiddenLocalTrackingSourceRendererEnabledStates.ContainsKey(localRenderer))
            {
                hiddenLocalTrackingSourceRendererEnabledStates.Add(localRenderer, localRenderer.enabled);
            }

            localRenderer.enabled = false;
        }
    }

    private static void AddTrackingSourceRenderers(
        Transform trackingSource,
        string controllerName,
        Transform trackingRoot,
        List<Renderer> renderers)
    {
        Transform controllerRoot = FindControllerRoot(trackingSource, controllerName, trackingRoot);
        AddRenderersFromTransform(trackingSource, renderers);
        AddRenderersFromTransform(controllerRoot, renderers);

        if (trackingRoot != null)
        {
            AddRenderersFromTransform(FindChildByName(trackingRoot, $"{controllerName} Visual"), renderers);
        }
    }

    private static Transform FindControllerRoot(Transform trackingSource, string controllerName, Transform trackingRoot)
    {
        Transform controllerRoot = FindAncestorByName(trackingSource, controllerName);

        if (controllerRoot != null)
        {
            return controllerRoot;
        }

        if (trackingRoot != null)
        {
            controllerRoot = FindChildByName(trackingRoot, controllerName);

            if (controllerRoot != null)
            {
                return controllerRoot;
            }
        }

        return FindSceneTransform(controllerName);
    }

    private static void AddRenderersFromTransform(Transform root, List<Renderer> renderers)
    {
        if (root == null)
        {
            return;
        }

        Renderer[] sourceRenderers = root.GetComponentsInChildren<Renderer>(true);

        foreach (Renderer sourceRenderer in sourceRenderers)
        {
            if (sourceRenderer == null ||
                sourceRenderer is LineRenderer ||
                sourceRenderer is TrailRenderer ||
                sourceRenderer is ParticleSystemRenderer ||
                renderers.Contains(sourceRenderer))
            {
                continue;
            }

            renderers.Add(sourceRenderer);
        }
    }

    private void RestoreLocalTrackingSourceRenderers()
    {
        foreach (KeyValuePair<Renderer, bool> rendererState in hiddenLocalTrackingSourceRendererEnabledStates)
        {
            if (rendererState.Key != null)
            {
                rendererState.Key.enabled = rendererState.Value;
            }
        }

        hiddenLocalTrackingSourceRendererEnabledStates.Clear();
    }

    private void RestoreLocalOwnerRenderers()
    {
        if (hiddenLocalOwnerRenderers == null || hiddenLocalOwnerRendererEnabledStates == null)
        {
            return;
        }

        for (int i = 0; i < hiddenLocalOwnerRenderers.Length; i++)
        {
            Renderer localRenderer = hiddenLocalOwnerRenderers[i];

            if (localRenderer != null)
            {
                localRenderer.enabled = hiddenLocalOwnerRendererEnabledStates[i];
            }
        }
    }

    private void DisableLocalOwnerColliders()
    {
        localOwnerColliders = GetComponentsInChildren<Collider>(true);

        foreach (Collider localCollider in localOwnerColliders)
        {
            if (localCollider != null)
            {
                localCollider.enabled = false;
            }
        }
    }

    private void RestoreLocalOwnerColliders()
    {
        if (localOwnerColliders == null)
        {
            return;
        }

        foreach (Collider localCollider in localOwnerColliders)
        {
            if (localCollider != null)
            {
                localCollider.enabled = true;
            }
        }
    }
}
