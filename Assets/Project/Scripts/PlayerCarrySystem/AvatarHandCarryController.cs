using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Handles automatic avatar-hand item carrying, including selected item stashing,
/// hand socket positioning, item return behavior, nearby station release,
/// rigidbody state management, and local-owner input processing.
/// </summary>
[DefaultExecutionOrder(1000)]
public class AvatarHandCarryController : MonoBehaviour
{
    #region Constants

    private const string CarrySocketName = "RightHandCarrySocket";
    private const string BodyMountedAnchorName = "RightHandBodyCarryAnchor";
    private const string VisibleHandTipAnchorName = "RightHandMeshTipCarryAnchor";

    #endregion

    #region Inspector Settings

    [Header("Carry Target")]
    [SerializeField] private Transform rightHand;
    [SerializeField] private Transform rightHandPoseSource;
    [SerializeField] private Vector3 socketLocalPosition = Vector3.zero;
    [SerializeField] private Vector3 socketLocalRotation = Vector3.zero;
    [SerializeField] private bool useVisibleRightHandMeshTipAnchor = true;
    [SerializeField] private bool useBodyMountedRightHandAnchor = false;

    [Header("Visible Hand Anchor")]
    [SerializeField] private bool placeSocketAtVisibleHand = true;
    [SerializeField] private string preferredRightHandVisualName = "RightHandMesh";
    [SerializeField] private string alternateRightHandVisualName = "Right Controller Visual";
    [SerializeField] private float socketSurfacePadding = 0f;
    [SerializeField] private bool keepCarriedItemOutsideHandSurface = true;
    [SerializeField] private float carriedItemSurfaceContactPadding = -0.01f;

    [Header("Release")]
    [SerializeField] private bool releaseToNearbyPot = true;
    [SerializeField] private float potReleaseRadius = 1.0f;
    [SerializeField] private bool releaseToNearbyCuttingBoard = true;
    [SerializeField] private float cuttingBoardReleaseRadius = 0.75f;

    [Header("Automatic Carry")]
    [SerializeField] private bool autoCarrySelectedItems = true;
    [SerializeField] private bool returnOnOriginalSelectPress = true;
    [SerializeField] private bool requireOriginalSelectReleaseBeforeReturn = true;

    #endregion

    #region Runtime State

    private Transform carrySocket;
    private Transform visibleHandTipAnchor;
    private Transform visibleHandTipAnchorParent;
    private Transform bodyMountedAnchor;
    private Transform bodyMountedAnchorParent;
    private Vector3 bodyMountedAnchorLocalPosition;
    private Quaternion bodyMountedAnchorLocalRotation = Quaternion.identity;
    private bool hasBodyMountedAnchorPose;
    private bool isFallbackController;

    private XRGrabInteractable stashedGrabInteractable;
    private IXRSelectInteractor originalInteractor;
    private InteractorHandedness originalHandedness = InteractorHandedness.None;
    private Transform originalReturnPoseSource;
    private Vector3 originalReturnLocalPositionOffset;
    private Quaternion originalReturnLocalRotationOffset = Quaternion.identity;
    private bool hasOriginalReturnPoseOffset;
    private Transform carriedRoot;
    private Transform originalParent;
    private Rigidbody carriedRigidbody;
    private bool originalGrabEnabled;
    private bool originalThrowOnDetach;
    private bool originalUseGravity;
    private bool originalIsKinematic;
    private CollisionDetectionMode originalCollisionDetectionMode;
    private RigidbodyInterpolation originalInterpolation;
    private CarryableItemState carriedState;
    private bool hasCarriedRotationOffsetFromSocket;
    private Quaternion carriedRotationOffsetFromSocket = Quaternion.identity;
    private bool waitingForOriginalSelectRelease;
    private int stashedFrame = -1;
    private XRGrabInteractable suppressedAutoCarryGrab;
    private IXRSelectInteractor suppressedAutoCarryInteractor;

    #endregion

    #region Public Properties

    public bool HasStashedItem => stashedGrabInteractable != null && carriedRoot != null;
    public bool IsFallbackController => isFallbackController;
    public bool CanProcessLocalInputNow => isActiveAndEnabled && rightHand != null && CanProcessLocalInput();

    #endregion

    #region Public API

    public bool TryReleaseStashedItemToCuttingBoard(CuttingBoardController board)
    {
        if (board == null || !HasStashedItem)
        {
            return false;
        }

        XRGrabInteractable grabToRelease = stashedGrabInteractable;
        Transform rootToRelease = carriedRoot;

        RestoreOriginalParent(rootToRelease);
        RestoreRigidbodyState();
        carriedState?.SetStashedOnAvatarHand(false, null);

        grabToRelease.enabled = originalGrabEnabled;
        grabToRelease.throwOnDetach = originalThrowOnDetach;

        Rigidbody itemRigidbody = rootToRelease.GetComponent<Rigidbody>();
        itemRigidbody ??= grabToRelease.GetComponent<Rigidbody>();
        itemRigidbody ??= rootToRelease.GetComponentInParent<Rigidbody>();

        bool accepted = board.TryAcceptCarriedItemForChop(
            rootToRelease.gameObject,
            itemRigidbody);

        if (accepted)
        {
            ReleaseNetworkHoldLockIfNeeded(grabToRelease, "released-to-cutting-board-for-chop");
            Debug.Log($"[AvatarHandCarry] Released '{grabToRelease.name}' to '{board.name}' for chopping.");
            ClearCarryState();
            return true;
        }

        carriedState?.SetStashedOnAvatarHand(true, this);
        grabToRelease.throwOnDetach = false;
        grabToRelease.enabled = false;
        PrepareRigidbodyForCarry(carriedRigidbody);
        EnsureCarrySocket();
        SnapCarriedRootToSocket();
        return false;
    }

    public void Initialize(Transform targetRightHand, bool fallbackController = false, Transform targetPoseSource = null)
    {
        isFallbackController = fallbackController;
        Transform newPoseSource = targetPoseSource != null ? targetPoseSource : targetRightHand;

        if (rightHand == targetRightHand && rightHandPoseSource == newPoseSource)
        {
            EnsureCarrySocket();
            return;
        }

        rightHand = targetRightHand;
        rightHandPoseSource = newPoseSource;
        carrySocket = null;
        if (useBodyMountedRightHandAnchor)
        {
            CaptureBodyMountedAnchorPose(targetRightHand);
        }
        else
        {
            ClearBodyMountedAnchorPose();
        }

        EnsureCarrySocket();

        if (HasStashedItem && carrySocket != null)
        {
            SnapCarriedRootToSocket();
        }
    }

    public void ForceReturnStashedItem()
    {
        if (HasStashedItem)
        {
            ReturnStashedItem();
        }
    }

    #endregion

    #region Unity Lifecycle

    private void OnDestroy()
    {
        ForceReturnStashedItem();
    }

    private void Update()
    {
        if (!CanProcessLocalInput())
        {
            return;
        }

        EnsureCarrySocket();
        RefreshAutoCarrySuppression();

        if (HasStashedItem)
        {
            if (ShouldReturnStashedItemFromOriginalSelect())
            {
                ReturnStashedItem();
            }

            return;
        }

        TryAutoCarryCurrentSelection();
    }

    private void LateUpdate()
    {
        if (!CanProcessLocalInput())
        {
            return;
        }

        EnsureCarrySocket();

        if (HasStashedItem)
        {
            SnapCarriedRootToSocket();
            return;
        }

        TryAutoCarryCurrentSelection();
    }

    #endregion

    #region Local Ownership

    private bool CanProcessLocalInput()
    {
        NetworkObject networkObject = GetComponent<NetworkObject>();
        return networkObject == null || !networkObject.IsSpawned || networkObject.IsOwner;
    }

    #endregion

    #region Auto Carry

    private void TryAutoCarryCurrentSelection()
    {
        if (!autoCarrySelectedItems)
        {
            return;
        }

        if (TryFindSelectedGrab(out XRGrabInteractable selectedGrab, out IXRSelectInteractor selectedInteractor))
        {
            StashSelectedItem(selectedGrab, selectedInteractor);
        }
    }

    private void RefreshAutoCarrySuppression()
    {
        if (suppressedAutoCarryGrab == null)
        {
            suppressedAutoCarryInteractor = null;
            return;
        }

        bool stillSelected = suppressedAutoCarryGrab.isSelected;

        if (IsInteractorUsable(suppressedAutoCarryInteractor))
        {
            stillSelected = stillSelected || suppressedAutoCarryInteractor.IsSelecting(suppressedAutoCarryGrab);
        }

        if (!stillSelected)
        {
            suppressedAutoCarryGrab = null;
            suppressedAutoCarryInteractor = null;
        }
    }

    private bool IsAutoCarrySuppressed(XRGrabInteractable grabInteractable, IXRSelectInteractor interactor)
    {
        if (grabInteractable == null || suppressedAutoCarryGrab == null)
        {
            return false;
        }

        if (grabInteractable != suppressedAutoCarryGrab)
        {
            return false;
        }

        return suppressedAutoCarryInteractor == null ||
               suppressedAutoCarryInteractor == interactor ||
               suppressedAutoCarryGrab.isSelected;
    }

    private void SuppressAutoCarryUntilSelectionEnds(
        XRGrabInteractable grabInteractable,
        IXRSelectInteractor interactor)
    {
        suppressedAutoCarryGrab = grabInteractable;
        suppressedAutoCarryInteractor = interactor;
    }

    #endregion

    #region Carry Socket

    private void EnsureCarrySocket()
    {
        Transform socketAnchor = GetSocketAnchor();

        if (socketAnchor == null)
        {
            return;
        }

        if (carrySocket == null || carrySocket.parent != socketAnchor)
        {
            Transform existingSocket = socketAnchor.Find(CarrySocketName);
            carrySocket = existingSocket != null
                ? existingSocket
                : new GameObject(CarrySocketName).transform;

            carrySocket.SetParent(socketAnchor, false);
        }

        if (rightHandPoseSource != null && socketAnchor == rightHandPoseSource)
        {
            carrySocket.localPosition = socketLocalPosition;
            carrySocket.localRotation = Quaternion.Euler(socketLocalRotation);
            return;
        }

        if (socketAnchor == visibleHandTipAnchor)
        {
            carrySocket.localPosition = socketLocalPosition;
            carrySocket.localRotation = Quaternion.Euler(socketLocalRotation);
            return;
        }

        if (placeSocketAtVisibleHand && TryGetVisibleHandSocketPose(socketAnchor, out Vector3 worldPosition, out Quaternion worldRotation))
        {
            carrySocket.SetPositionAndRotation(worldPosition, worldRotation);
            return;
        }

        carrySocket.localPosition = socketLocalPosition;
        carrySocket.localRotation = Quaternion.Euler(socketLocalRotation);
    }

    private Transform GetSocketAnchor()
    {
        if (useVisibleRightHandMeshTipAnchor && TryGetVisibleRightHandMeshTipAnchor(out Transform visibleTipAnchor))
        {
            return visibleTipAnchor;
        }

        if (rightHandPoseSource != null)
        {
            return rightHandPoseSource;
        }

        if (useBodyMountedRightHandAnchor && TryGetBodyMountedAnchor(out Transform bodyAnchor))
        {
            return bodyAnchor;
        }

        return rightHand != null ? rightHand : rightHandPoseSource;
    }

    #endregion

    #region Visible Hand Anchor

    private bool TryGetVisibleRightHandMeshTipAnchor(out Transform anchor)
    {
        anchor = null;

        if (rightHand == null)
        {
            return false;
        }

        Renderer renderer = FindBestRightHandRenderer(rightHand);
        if (renderer == null && isFallbackController)
        {
            renderer = FindBestSceneRightHandRenderer();
        }

        if (renderer == null)
        {
            return false;
        }

        Transform anchorParent = renderer.transform;

        if (visibleHandTipAnchor == null || visibleHandTipAnchorParent != anchorParent)
        {
            Transform existingAnchor = anchorParent.Find(VisibleHandTipAnchorName);
            visibleHandTipAnchor = existingAnchor != null
                ? existingAnchor
                : new GameObject(VisibleHandTipAnchorName).transform;

            visibleHandTipAnchor.SetParent(anchorParent, false);
            visibleHandTipAnchorParent = anchorParent;
        }

        Transform referenceAnchor = IsAncestorOrSelf(rightHand, renderer.transform)
            ? rightHand
            : renderer.transform.parent;

        if (!TryGetRightHandMeshFrontTopPose(
                referenceAnchor,
                renderer,
                out Vector3 tipWorldPosition,
                out Quaternion tipWorldRotation) &&
            !TryGetDominantRendererTipPose(
                referenceAnchor,
                renderer,
                0f,
                false,
                out tipWorldPosition,
                out tipWorldRotation))
        {
            return false;
        }

        visibleHandTipAnchor.SetPositionAndRotation(tipWorldPosition, tipWorldRotation);
        visibleHandTipAnchor.localScale = Vector3.one;
        anchor = visibleHandTipAnchor;
        return true;
    }

    private bool TryGetVisibleHandSocketPose(Transform socketAnchor, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;

        Renderer renderer = FindBestRightHandRenderer(socketAnchor);

        if (renderer == null)
        {
            return false;
        }

        if (TryGetRightHandMeshFrontTopPose(socketAnchor, renderer, out position, out rotation))
        {
            return true;
        }

        if (TryGetDominantRendererTipPose(
                socketAnchor,
                renderer,
                socketSurfacePadding,
                true,
                out position,
                out rotation))
        {
            return true;
        }

        Bounds bounds = renderer.bounds;
        Transform visualTransform = renderer.transform;
        Vector3 forward = GetFallbackTipDirection(socketAnchor, renderer);
        Vector3 up = visualTransform.up.sqrMagnitude > 0.0001f
            ? visualTransform.up.normalized
            : socketAnchor.up;
        Vector3 extents = bounds.extents;
        float projectedExtent =
            Mathf.Abs(Vector3.Dot(forward, Vector3.right)) * extents.x +
            Mathf.Abs(Vector3.Dot(forward, Vector3.up)) * extents.y +
            Mathf.Abs(Vector3.Dot(forward, Vector3.forward)) * extents.z;

        position = bounds.center +
                   forward * (projectedExtent + socketSurfacePadding) +
                   socketAnchor.TransformVector(socketLocalPosition);
        rotation = Quaternion.LookRotation(forward, up) * Quaternion.Euler(socketLocalRotation);
        return true;
    }

    #endregion

    #region Body Mounted Anchor

    private void CaptureBodyMountedAnchorPose(Transform targetRightHand)
    {
        ClearBodyMountedAnchorPose();

        if (!CanUseBodyMountedAnchor(targetRightHand))
        {
            return;
        }

        bodyMountedAnchorParent = targetRightHand.parent;

        if (placeSocketAtVisibleHand &&
            TryGetVisibleHandSocketPose(targetRightHand, out Vector3 tipWorldPosition, out Quaternion tipWorldRotation))
        {
            bodyMountedAnchorLocalPosition = bodyMountedAnchorParent.InverseTransformPoint(tipWorldPosition);
            bodyMountedAnchorLocalRotation = Quaternion.Inverse(bodyMountedAnchorParent.rotation) * tipWorldRotation;
        }
        else
        {
            bodyMountedAnchorLocalPosition = targetRightHand.localPosition;
            bodyMountedAnchorLocalRotation = targetRightHand.localRotation;
        }

        hasBodyMountedAnchorPose = true;
    }

    private void ClearBodyMountedAnchorPose()
    {
        bodyMountedAnchor = null;
        bodyMountedAnchorParent = null;
        hasBodyMountedAnchorPose = false;
    }

    private bool TryGetBodyMountedAnchor(out Transform anchor)
    {
        anchor = null;

        if (!hasBodyMountedAnchorPose || bodyMountedAnchorParent == null)
        {
            return false;
        }

        if (bodyMountedAnchor == null || bodyMountedAnchor.parent != bodyMountedAnchorParent)
        {
            Transform existingAnchor = bodyMountedAnchorParent.Find(BodyMountedAnchorName);
            bodyMountedAnchor = existingAnchor != null
                ? existingAnchor
                : new GameObject(BodyMountedAnchorName).transform;

            bodyMountedAnchor.SetParent(bodyMountedAnchorParent, false);
        }

        bodyMountedAnchor.localPosition = bodyMountedAnchorLocalPosition;
        bodyMountedAnchor.localRotation = bodyMountedAnchorLocalRotation;
        bodyMountedAnchor.localScale = Vector3.one;
        anchor = bodyMountedAnchor;
        return true;
    }

    private static bool CanUseBodyMountedAnchor(Transform targetRightHand)
    {
        if (targetRightHand == null || targetRightHand.parent == null)
        {
            return false;
        }

        string targetName = targetRightHand.name.ToLowerInvariant();
        string parentName = targetRightHand.parent.name.ToLowerInvariant();

        if (targetName.Contains("controller") ||
            parentName.Contains("camera") ||
            parentName.Contains("xr origin") ||
            parentName.Contains("offset"))
        {
            return false;
        }

        return targetName.Contains("hand");
    }

    #endregion

    #region Renderer Pose Calculation

    private bool TryGetRightHandMeshFrontTopPose(
        Transform socketAnchor,
        Renderer renderer,
        out Vector3 position,
        out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;

        if (renderer == null)
        {
            return false;
        }

        Transform visualTransform = renderer.transform;
        Bounds localBounds = GetRendererLocalBounds(renderer);
        Vector3 extents = localBounds.extents;
        Vector3 scaledExtents = GetRendererScaledExtents(renderer, extents);

        if (extents.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        int frontAxisIndex = GetDominantAxisIndex(scaledExtents);
        Vector3 positiveFrontAxis = GetLocalAxis(frontAxisIndex);
        Vector3 positiveFrontPoint = visualTransform.TransformPoint(
            localBounds.center + positiveFrontAxis * extents[frontAxisIndex]);
        Vector3 negativeFrontPoint = visualTransform.TransformPoint(
            localBounds.center - positiveFrontAxis * extents[frontAxisIndex]);
        Vector3 referencePosition = GetTipReferencePosition(socketAnchor, renderer);
        bool usePositiveFront =
            (positiveFrontPoint - referencePosition).sqrMagnitude >=
            (negativeFrontPoint - referencePosition).sqrMagnitude;
        Vector3 localFrontAxis = usePositiveFront ? positiveFrontAxis : -positiveFrontAxis;
        Vector3 localAboveAxis = GetCameraAlignedLocalAboveAxis(
            visualTransform,
            frontAxisIndex,
            out int aboveAxisIndex);
        Vector3 localSocketPosition =
            localBounds.center +
            localFrontAxis * extents[frontAxisIndex];
        Vector3 aboveDirection = visualTransform.TransformDirection(localAboveAxis);
        Vector3 frontDirection = visualTransform.TransformDirection(localFrontAxis);

        if (aboveDirection.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        aboveDirection.Normalize();

        if (frontDirection.sqrMagnitude < 0.0001f)
        {
            frontDirection = visualTransform.forward;
        }

        frontDirection.Normalize();

        if (Mathf.Abs(Vector3.Dot(aboveDirection, frontDirection)) > 0.95f)
        {
            frontDirection = GetStableUpDirection(aboveDirection, visualTransform, socketAnchor);
        }

        position = visualTransform.TransformPoint(localSocketPosition);
        rotation = Quaternion.LookRotation(frontDirection, aboveDirection);
        return true;
    }

    private bool TryGetDominantRendererTipPose(
        Transform socketAnchor,
        Renderer renderer,
        float surfacePadding,
        bool applySocketRotation,
        out Vector3 position,
        out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;

        if (renderer == null)
        {
            return false;
        }

        Transform visualTransform = renderer.transform;
        Bounds localBounds = GetRendererLocalBounds(renderer);
        Vector3 extents = localBounds.extents;
        Vector3 scaledExtents = GetRendererScaledExtents(renderer, extents);

        if (extents.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        int dominantAxisIndex = GetDominantAxisIndex(scaledExtents);
        Vector3 localAxis = dominantAxisIndex switch
        {
            0 => Vector3.right,
            1 => Vector3.up,
            _ => Vector3.forward,
        };

        Vector3 positiveTip = visualTransform.TransformPoint(localBounds.center + localAxis * extents[dominantAxisIndex]);
        Vector3 negativeTip = visualTransform.TransformPoint(localBounds.center - localAxis * extents[dominantAxisIndex]);
        Vector3 referencePosition = GetTipReferencePosition(socketAnchor, renderer);
        Vector3 positiveDelta = positiveTip - referencePosition;
        Vector3 negativeDelta = negativeTip - referencePosition;
        bool usePositiveTip = positiveDelta.sqrMagnitude >= negativeDelta.sqrMagnitude;
        Vector3 tipPosition = usePositiveTip ? positiveTip : negativeTip;
        Vector3 outward = tipPosition - renderer.bounds.center;

        if (outward.sqrMagnitude < 0.0001f)
        {
            outward = GetFallbackTipDirection(socketAnchor, renderer);
        }

        outward.Normalize();
        Vector3 up = GetStableUpDirection(outward, visualTransform, socketAnchor);
        position = tipPosition + outward * Mathf.Max(0f, surfacePadding);
        rotation = Quaternion.LookRotation(outward, up);

        if (applySocketRotation)
        {
            rotation *= Quaternion.Euler(socketLocalRotation);
        }

        return true;
    }

    #endregion

    #region Renderer Helpers

    private static Bounds GetRendererLocalBounds(Renderer renderer)
    {
        if (renderer == null)
        {
            return new Bounds(Vector3.zero, Vector3.zero);
        }

        if (renderer.TryGetComponent(out MeshFilter meshFilter) && meshFilter.sharedMesh != null)
        {
            return meshFilter.sharedMesh.bounds;
        }

        Vector3 localCenter = renderer.transform.InverseTransformPoint(renderer.bounds.center);
        Vector3 worldExtents = renderer.bounds.extents;
        Vector3 scale = renderer.transform.lossyScale;
        Vector3 localExtents = new Vector3(
            Mathf.Abs(scale.x) > 0.0001f ? Mathf.Abs(worldExtents.x / scale.x) : 0f,
            Mathf.Abs(scale.y) > 0.0001f ? Mathf.Abs(worldExtents.y / scale.y) : 0f,
            Mathf.Abs(scale.z) > 0.0001f ? Mathf.Abs(worldExtents.z / scale.z) : 0f);
        return new Bounds(localCenter, localExtents * 2f);
    }

    private static Vector3 GetRendererScaledExtents(Renderer renderer, Vector3 localExtents)
    {
        if (renderer == null)
        {
            return localExtents;
        }

        Vector3 scale = renderer.transform.lossyScale;
        return new Vector3(
            Mathf.Abs(localExtents.x * scale.x),
            Mathf.Abs(localExtents.y * scale.y),
            Mathf.Abs(localExtents.z * scale.z));
    }

    private static int GetDominantAxisIndex(Vector3 extents)
    {
        if (extents.x >= extents.y && extents.x >= extents.z)
        {
            return 0;
        }

        return extents.y >= extents.z ? 1 : 2;
    }

    private static Vector3 GetLocalAxis(int axisIndex)
    {
        return axisIndex switch
        {
            0 => Vector3.right,
            1 => Vector3.up,
            _ => Vector3.forward,
        };
    }

    private static Vector3 GetCameraAlignedLocalAboveAxis(
        Transform visualTransform,
        int excludedAxisIndex,
        out int aboveAxisIndex)
    {
        Vector3 desiredAbove = Vector3.up;

        if (desiredAbove.sqrMagnitude < 0.0001f)
        {
            desiredAbove = Vector3.up;
        }

        desiredAbove.Normalize();
        aboveAxisIndex = excludedAxisIndex == 1 ? 0 : 1;
        Vector3 bestAxis = GetLocalAxis(aboveAxisIndex);
        float bestAlignment = float.NegativeInfinity;

        for (int axisIndex = 0; axisIndex < 3; axisIndex++)
        {
            if (axisIndex == excludedAxisIndex)
            {
                continue;
            }

            Vector3 localAxis = GetLocalAxis(axisIndex);
            Vector3 worldAxis = visualTransform.TransformDirection(localAxis);

            if (worldAxis.sqrMagnitude < 0.0001f)
            {
                continue;
            }

            worldAxis.Normalize();
            float signedAlignment = Vector3.Dot(worldAxis, desiredAbove);
            float alignment = Mathf.Abs(signedAlignment);

            if (alignment <= bestAlignment)
            {
                continue;
            }

            bestAlignment = alignment;
            aboveAxisIndex = axisIndex;
            bestAxis = signedAlignment >= 0f ? localAxis : -localAxis;
        }

        return bestAxis;
    }

    private static Vector3 GetTipReferencePosition(Transform socketAnchor, Renderer renderer)
    {
        if (socketAnchor != null && socketAnchor.parent != null)
        {
            return socketAnchor.parent.position;
        }

        if (renderer != null && renderer.transform.parent != null)
        {
            return renderer.transform.parent.position;
        }

        return Vector3.zero;
    }

    private static Vector3 GetFallbackTipDirection(Transform socketAnchor, Renderer renderer)
    {
        Vector3 direction = Vector3.zero;

        if (renderer != null && socketAnchor != null)
        {
            direction = renderer.bounds.center - GetTipReferencePosition(socketAnchor, renderer);
        }

        if (direction.sqrMagnitude < 0.0001f && renderer != null)
        {
            direction = renderer.transform.forward;
        }

        if (direction.sqrMagnitude < 0.0001f && socketAnchor != null)
        {
            direction = socketAnchor.forward;
        }

        return direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
    }

    private static Vector3 GetStableUpDirection(Vector3 forward, Transform visualTransform, Transform socketAnchor)
    {
        Vector3 up = visualTransform != null ? visualTransform.up : Vector3.up;

        if (Mathf.Abs(Vector3.Dot(forward, up)) > 0.95f)
        {
            up = socketAnchor != null ? socketAnchor.up : Vector3.up;
        }

        if (Mathf.Abs(Vector3.Dot(forward, up)) > 0.95f)
        {
            up = Vector3.up;
        }

        if (Mathf.Abs(Vector3.Dot(forward, up)) > 0.95f)
        {
            up = Vector3.right;
        }

        return up;
    }

    #endregion

    #region Renderer Lookup

    private Renderer FindBestRightHandRenderer(Transform socketAnchor)
    {
        if (socketAnchor == null)
        {
            return null;
        }

        Renderer[] renderers = socketAnchor.GetComponentsInChildren<Renderer>(true);
        Renderer bestRenderer = null;
        int bestScore = int.MinValue;

        foreach (Renderer candidate in renderers)
        {
            if (candidate == null)
            {
                continue;
            }

            int score = GetRightHandRendererScore(candidate);

            if (score > bestScore)
            {
                bestScore = score;
                bestRenderer = candidate;
            }
        }

        return bestScore > 0 ? bestRenderer : null;
    }

    private Renderer FindBestSceneRightHandRenderer()
    {
        Renderer[] renderers = FindObjectsByType<Renderer>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        Renderer bestRenderer = null;
        int bestScore = int.MinValue;

        foreach (Renderer candidate in renderers)
        {
            if (candidate == null || !candidate.gameObject.scene.IsValid())
            {
                continue;
            }

            int score = GetRightHandRendererScore(candidate);

            if (score <= 0)
            {
                continue;
            }

            NetworkObject networkObject = candidate.GetComponentInParent<NetworkObject>();

            if (networkObject != null)
            {
                if (networkObject.IsSpawned && !networkObject.IsOwner)
                {
                    continue;
                }

                score += networkObject.IsSpawned ? 1000 : 100;
            }

            if (candidate.gameObject.activeInHierarchy)
            {
                score += 20;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestRenderer = candidate;
            }
        }

        return bestRenderer;
    }

    private int GetRightHandRendererScore(Renderer renderer)
    {
        string objectName = renderer.name.Trim().ToLowerInvariant();
        string preferredName = preferredRightHandVisualName.Trim().ToLowerInvariant();
        string alternateName = alternateRightHandVisualName.Trim().ToLowerInvariant();

        if (!string.IsNullOrEmpty(preferredName) && objectName == preferredName)
        {
            return 100;
        }

        if (!string.IsNullOrEmpty(alternateName) && objectName == alternateName)
        {
            return 90;
        }

        if (objectName.Contains("right") && objectName.Contains("hand") && objectName.Contains("mesh"))
        {
            return 80;
        }

        if (objectName.Contains("right") && objectName.Contains("hand"))
        {
            return 70;
        }

        if (objectName.Contains("right") && objectName.Contains("controller"))
        {
            return 60;
        }

        return 0;
    }

    #endregion

    #region Selection Input

    private bool ShouldReturnStashedItemFromOriginalSelect()
    {
        if (!returnOnOriginalSelectPress || !HasStashedItem)
        {
            return false;
        }

        if (Time.frameCount == stashedFrame)
        {
            return false;
        }

        if (waitingForOriginalSelectRelease)
        {
            if (IsOriginalSelectPressed())
            {
                return false;
            }

            waitingForOriginalSelectRelease = false;
        }

        return WasOriginalSelectPressedThisFrame();
    }

    private bool IsOriginalSelectPressed()
    {
        if (originalInteractor is not XRBaseInputInteractor inputInteractor)
        {
            return false;
        }

        return inputInteractor.selectInput.ReadIsPerformed() ||
               inputInteractor.logicalSelectState.isPerformed ||
               inputInteractor.logicalSelectState.active;
    }

    private bool WasOriginalSelectPressedThisFrame()
    {
        if (originalInteractor is not XRBaseInputInteractor inputInteractor)
        {
            return false;
        }

        return inputInteractor.selectInput.ReadWasPerformedThisFrame() ||
               inputInteractor.logicalSelectState.wasPerformedThisFrame;
    }

    #endregion

    #region Selection Lookup

    private bool TryFindSelectedGrab(
        out XRGrabInteractable selectedGrab,
        out IXRSelectInteractor selectedInteractor)
    {
        return TryFindSelectedGrabByHand(InteractorHandedness.Right, out selectedGrab, out selectedInteractor) ||
               TryFindSelectedGrabByHand(InteractorHandedness.Left, out selectedGrab, out selectedInteractor) ||
               TryFindSelectedGrabByHand(InteractorHandedness.None, out selectedGrab, out selectedInteractor);
    }

    private bool TryFindSelectedGrabByHand(
        InteractorHandedness handedness,
        out XRGrabInteractable selectedGrab,
        out IXRSelectInteractor selectedInteractor)
    {
        selectedGrab = null;
        selectedInteractor = null;

        XRBaseInteractor[] interactors = FindObjectsByType<XRBaseInteractor>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        foreach (XRBaseInteractor interactor in interactors)
        {
            if (interactor == null)
            {
                continue;
            }

            if (handedness != InteractorHandedness.None && interactor.handedness != handedness)
            {
                continue;
            }

            List<IXRSelectInteractable> selectedInteractables = interactor.interactablesSelected;

            for (int i = 0; i < selectedInteractables.Count; i++)
            {
                if (selectedInteractables[i] is not XRGrabInteractable grabInteractable)
                {
                    continue;
                }

                if (grabInteractable == null ||
                    CarryableItemState.IsStashed(grabInteractable.gameObject) ||
                    CuttingBoardController.IsPlacedIngredient(grabInteractable.gameObject) ||
                    IsAutoCarrySuppressed(grabInteractable, interactor))
                {
                    continue;
                }

                selectedGrab = grabInteractable;
                selectedInteractor = interactor;
                return true;
            }
        }

        return false;
    }

    #endregion

    #region Stash Item

    private void StashSelectedItem(XRGrabInteractable selectedGrab, IXRSelectInteractor selectedInteractor)
    {
        if (selectedGrab == null || selectedInteractor == null)
        {
            return;
        }

        EnsureCarrySocket();

        if (carrySocket == null)
        {
            return;
        }

        stashedGrabInteractable = selectedGrab;
        originalInteractor = selectedInteractor;
        originalHandedness = selectedInteractor.handedness;
        carriedRoot = GetCarryRoot(selectedGrab);
        CaptureOriginalReturnPose(selectedGrab, selectedInteractor);
        CaptureCarriedRotationOffsetFromSocket();
        originalParent = carriedRoot != null ? carriedRoot.parent : null;
        carriedRigidbody = carriedRoot != null ? carriedRoot.GetComponent<Rigidbody>() : selectedGrab.GetComponent<Rigidbody>();
        originalGrabEnabled = selectedGrab.enabled;
        originalThrowOnDetach = selectedGrab.throwOnDetach;
        carriedState = CarryableItemState.GetOrAdd(carriedRoot != null ? carriedRoot.gameObject : selectedGrab.gameObject);

        if (carriedRigidbody != null)
        {
            originalUseGravity = carriedRigidbody.useGravity;
            originalIsKinematic = carriedRigidbody.isKinematic;
            originalCollisionDetectionMode = carriedRigidbody.collisionDetectionMode;
            originalInterpolation = carriedRigidbody.interpolation;
        }

        carriedState?.SetStashedOnAvatarHand(true, this);
        selectedGrab.throwOnDetach = false;
        ExitAllSelections(selectedGrab);
        selectedGrab.enabled = false;
        stashedFrame = Time.frameCount;
        waitingForOriginalSelectRelease =
            requireOriginalSelectReleaseBeforeReturn &&
            IsOriginalSelectPressed();
        suppressedAutoCarryGrab = null;
        suppressedAutoCarryInteractor = null;

        PrepareRigidbodyForCarry(carriedRigidbody);
        SnapCarriedRootToSocket();

        string socketAnchorName = GetSocketAnchor() != null ? GetSocketAnchor().name : "null";
        Debug.Log($"[AvatarHandCarry] Stashed '{selectedGrab.name}' from {originalHandedness} to '{socketAnchorName}' at {carrySocket.position.ToString("F3")}.");
    }

    private static Transform GetCarryRoot(XRGrabInteractable grabInteractable)
    {
        if (grabInteractable == null)
        {
            return null;
        }

        Rigidbody rigidbody = grabInteractable.GetComponent<Rigidbody>();

        if (rigidbody != null)
        {
            return rigidbody.transform;
        }

        rigidbody = grabInteractable.GetComponentInParent<Rigidbody>();
        return rigidbody != null ? rigidbody.transform : grabInteractable.transform;
    }

    private void CaptureOriginalReturnPose(XRGrabInteractable selectedGrab, IXRSelectInteractor selectedInteractor)
    {
        originalReturnPoseSource = GetInteractorPoseSource(selectedInteractor, selectedGrab);
        hasOriginalReturnPoseOffset = false;
        originalReturnLocalPositionOffset = Vector3.zero;
        originalReturnLocalRotationOffset = Quaternion.identity;

        if (carriedRoot == null || !IsTransformUsable(originalReturnPoseSource))
        {
            return;
        }

        originalReturnLocalPositionOffset =
            Quaternion.Inverse(originalReturnPoseSource.rotation) *
            (carriedRoot.position - originalReturnPoseSource.position);
        originalReturnLocalRotationOffset =
            Quaternion.Inverse(originalReturnPoseSource.rotation) *
            carriedRoot.rotation;
        hasOriginalReturnPoseOffset = true;
    }

    private void CaptureCarriedRotationOffsetFromSocket()
    {
        hasCarriedRotationOffsetFromSocket = false;
        carriedRotationOffsetFromSocket = Quaternion.identity;

        if (carriedRoot == null || carrySocket == null)
        {
            return;
        }

        carriedRotationOffsetFromSocket = Quaternion.Inverse(carrySocket.rotation) * carriedRoot.rotation;
        hasCarriedRotationOffsetFromSocket = true;
    }

    #endregion

    #region Carry Positioning

    private void SnapCarriedRootToSocket()
    {
        if (carriedRoot == null || carrySocket == null)
        {
            return;
        }

        Quaternion targetRotation = hasCarriedRotationOffsetFromSocket
            ? carrySocket.rotation * carriedRotationOffsetFromSocket
            : carriedRoot.rotation;
        Vector3 contactDirection = carrySocket.forward.sqrMagnitude > 0.0001f
            ? carrySocket.forward.normalized
            : Vector3.forward;

        carriedRoot.SetPositionAndRotation(carrySocket.position, targetRotation);

        if (!keepCarriedItemOutsideHandSurface)
        {
            return;
        }

        if (TryGetCarriedObjectSurfaceOffset(carriedRoot, contactDirection, out float surfaceOffset))
        {
            float contactOffset = Mathf.Max(0f, surfaceOffset + carriedItemSurfaceContactPadding);
            carriedRoot.position += contactDirection * contactOffset;
        }
    }

    private static bool TryGetCarriedObjectSurfaceOffset(
        Transform root,
        Vector3 outwardDirection,
        out float surfaceOffset)
    {
        surfaceOffset = 0f;

        if (root == null || outwardDirection.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        outwardDirection.Normalize();

        if (!TryGetCombinedBounds(root, out Bounds bounds))
        {
            return false;
        }

        Vector3 rootToBoundsCenter = bounds.center - root.position;
        float centerProjection = Vector3.Dot(rootToBoundsCenter, outwardDirection);
        float projectedExtent =
            Mathf.Abs(Vector3.Dot(outwardDirection, Vector3.right)) * bounds.extents.x +
            Mathf.Abs(Vector3.Dot(outwardDirection, Vector3.up)) * bounds.extents.y +
            Mathf.Abs(Vector3.Dot(outwardDirection, Vector3.forward)) * bounds.extents.z;

        surfaceOffset = Mathf.Max(0f, projectedExtent - centerProjection);
        return surfaceOffset > 0.0001f;
    }

    private static bool TryGetCombinedBounds(Transform root, out Bounds bounds)
    {
        bounds = default;

        if (root == null)
        {
            return false;
        }

        bool hasBounds = false;
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);

        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled)
            {
                continue;
            }

            if (hasBounds)
            {
                bounds.Encapsulate(renderer.bounds);
            }
            else
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
        }

        if (hasBounds)
        {
            return true;
        }

        Collider[] colliders = root.GetComponentsInChildren<Collider>(true);

        foreach (Collider collider in colliders)
        {
            if (collider == null || !collider.enabled)
            {
                continue;
            }

            if (hasBounds)
            {
                bounds.Encapsulate(collider.bounds);
            }
            else
            {
                bounds = collider.bounds;
                hasBounds = true;
            }
        }

        return hasBounds;
    }

    #endregion

    #region Rigidbody State

    private static void PrepareRigidbodyForCarry(Rigidbody rigidbody)
    {
        if (rigidbody == null)
        {
            return;
        }

        if (!rigidbody.isKinematic)
        {
            rigidbody.linearVelocity = Vector3.zero;
            rigidbody.angularVelocity = Vector3.zero;
        }

        rigidbody.useGravity = false;
        rigidbody.isKinematic = true;
        rigidbody.collisionDetectionMode = CollisionDetectionMode.Discrete;
    }

    private void RestoreRigidbodyState()
    {
        if (carriedRigidbody == null)
        {
            return;
        }

        carriedRigidbody.isKinematic = originalIsKinematic;
        carriedRigidbody.useGravity = originalUseGravity;
        carriedRigidbody.collisionDetectionMode = originalCollisionDetectionMode;
        carriedRigidbody.interpolation = originalInterpolation;

        if (!carriedRigidbody.isKinematic)
        {
            carriedRigidbody.linearVelocity = Vector3.zero;
            carriedRigidbody.angularVelocity = Vector3.zero;
        }
    }

    #endregion

    #region Return Item

    private void ReturnStashedItem()
    {
        if (!HasStashedItem)
        {
            ClearCarryState();
            return;
        }

        XRGrabInteractable grabToReturn = stashedGrabInteractable;
        Transform rootToReturn = carriedRoot;
        IXRSelectInteractor interactorToReturn = originalInteractor;

        RestoreOriginalParent(rootToReturn);
        RestoreRigidbodyState();
        carriedState?.SetStashedOnAvatarHand(false, null);

        grabToReturn.enabled = originalGrabEnabled;
        grabToReturn.throwOnDetach = originalThrowOnDetach;

        if (TryReleaseToNearbyPot(rootToReturn, grabToReturn))
        {
            Debug.Log($"[AvatarHandCarry] Released '{grabToReturn.name}' to nearby pot.");
            ClearCarryState();
            return;
        }

        if (TryReleaseToNearbyCuttingBoard(rootToReturn, grabToReturn))
        {
            Debug.Log($"[AvatarHandCarry] Released '{grabToReturn.name}' to nearby cutting board.");
            ClearCarryState();
            return;
        }

        MoveReturnedItemToInteractor(
            rootToReturn,
            interactorToReturn,
            grabToReturn,
            originalReturnPoseSource,
            originalReturnLocalPositionOffset,
            originalReturnLocalRotationOffset,
            hasOriginalReturnPoseOffset);
        bool returnedToInteractor = TrySelectWithOriginalInteractor(interactorToReturn, grabToReturn);

        if (returnedToInteractor)
        {
            SuppressAutoCarryUntilSelectionEnds(grabToReturn, interactorToReturn);
        }
        else
        {
            ReleaseNetworkHoldLockIfNeeded(grabToReturn, "return-without-original-interactor");
        }

        Debug.Log($"[AvatarHandCarry] Returned '{grabToReturn.name}' to {originalHandedness} controller.");
        ClearCarryState();
    }

    private void RestoreOriginalParent(Transform rootToReturn)
    {
        if (rootToReturn == null || rootToReturn.parent == originalParent)
        {
            return;
        }

        NetworkObject networkObject = rootToReturn.GetComponent<NetworkObject>();

        if (networkObject != null && networkObject.IsSpawned)
        {
            if (originalParent == null)
            {
                networkObject.TryRemoveParent(true);
            }
            else if (!networkObject.TrySetParent(originalParent, true))
            {
                Debug.LogWarning($"[AvatarHandCarry] Could not restore network parent '{originalParent.name}' for '{rootToReturn.name}'. Keeping world pose.");
            }

            return;
        }

        rootToReturn.SetParent(originalParent, true);
    }

    private static void MoveReturnedItemToInteractor(
        Transform rootToReturn,
        IXRSelectInteractor interactorToReturn,
        XRGrabInteractable grabToReturn,
        Transform returnPoseSource,
        Vector3 returnLocalPositionOffset,
        Quaternion returnLocalRotationOffset,
        bool hasReturnPoseOffset)
    {
        if (rootToReturn == null)
        {
            return;
        }

        if (hasReturnPoseOffset && IsTransformUsable(returnPoseSource))
        {
            rootToReturn.SetPositionAndRotation(
                returnPoseSource.position + returnPoseSource.rotation * returnLocalPositionOffset,
                returnPoseSource.rotation * returnLocalRotationOffset);
            return;
        }

        Transform poseSource = GetInteractorPoseSource(interactorToReturn, grabToReturn);

        if (IsTransformUsable(poseSource))
        {
            rootToReturn.SetPositionAndRotation(poseSource.position, poseSource.rotation);
            return;
        }

        if (IsInteractorUsable(interactorToReturn))
        {
            rootToReturn.SetPositionAndRotation(interactorToReturn.transform.position, interactorToReturn.transform.rotation);
        }
    }

    private static bool TrySelectWithOriginalInteractor(
        IXRSelectInteractor interactorToReturn,
        XRGrabInteractable grabToReturn)
    {
        if (grabToReturn == null || !IsInteractorUsable(interactorToReturn))
        {
            return false;
        }

        XRInteractionManager interactionManager = grabToReturn.interactionManager;

        if (interactionManager == null && interactorToReturn is XRBaseInteractor baseInteractor)
        {
            interactionManager = baseInteractor.interactionManager;
        }

        if (interactionManager == null)
        {
            return false;
        }

        interactionManager.SelectEnter(interactorToReturn, grabToReturn);

        if (!interactorToReturn.IsSelecting(grabToReturn))
        {
            interactionManager.SelectEnterUnconditionally(interactorToReturn, grabToReturn);
        }

        return interactorToReturn.IsSelecting(grabToReturn);
    }

    #endregion

    #region Nearby Release

    private bool TryReleaseToNearbyPot(Transform rootToReturn, XRGrabInteractable grabToReturn)
    {
        if (!releaseToNearbyPot || rootToReturn == null || grabToReturn == null)
        {
            return false;
        }

        GameObject item = rootToReturn.gameObject;
        PotController pot = FindBestReleasePot(item, rootToReturn.position);

        if (pot == null)
        {
            return false;
        }

        Rigidbody itemRigidbody = rootToReturn.GetComponent<Rigidbody>();
        itemRigidbody ??= grabToReturn.GetComponent<Rigidbody>();
        itemRigidbody ??= rootToReturn.GetComponentInParent<Rigidbody>();

        return pot.TryMagnetizeReleasedItem(
            item,
            itemRigidbody,
            rootToReturn.position,
            potReleaseRadius);
    }

    private bool TryReleaseToNearbyCuttingBoard(Transform rootToReturn, XRGrabInteractable grabToReturn)
    {
        if (!releaseToNearbyCuttingBoard || rootToReturn == null || grabToReturn == null)
        {
            return false;
        }

        GameObject item = rootToReturn.gameObject;
        CuttingBoardController board = FindBestReleaseCuttingBoard(item, rootToReturn.position);

        if (board == null)
        {
            return false;
        }

        Rigidbody itemRigidbody = rootToReturn.GetComponent<Rigidbody>();
        itemRigidbody ??= grabToReturn.GetComponent<Rigidbody>();
        itemRigidbody ??= rootToReturn.GetComponentInParent<Rigidbody>();

        bool accepted = board.TryMagnetizeReleasedItem(
            item,
            itemRigidbody,
            rootToReturn.position,
            cuttingBoardReleaseRadius);

        if (accepted)
        {
            ReleaseNetworkHoldLockIfNeeded(grabToReturn, "released-to-nearby-cutting-board");
        }

        return accepted;
    }

    private PotController FindBestReleasePot(GameObject item, Vector3 releasePosition)
    {
        if (item == null)
        {
            return null;
        }

        PotController[] pots = FindObjectsByType<PotController>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);
        PotController bestPot = null;
        float bestSqrDistance = float.MaxValue;

        foreach (PotController pot in pots)
        {
            if (pot == null || !pot.CanReceive(item))
            {
                continue;
            }

            float sqrDistance = (pot.GetPotCenterPosition() - releasePosition).sqrMagnitude;

            if (sqrDistance < bestSqrDistance)
            {
                bestSqrDistance = sqrDistance;
                bestPot = pot;
            }
        }

        return bestPot;
    }

    private CuttingBoardController FindBestReleaseCuttingBoard(GameObject item, Vector3 releasePosition)
    {
        if (item == null)
        {
            return null;
        }

        CuttingBoardController[] boards = FindObjectsByType<CuttingBoardController>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);
        CuttingBoardController bestBoard = null;
        float bestSqrDistance = float.MaxValue;

        foreach (CuttingBoardController board in boards)
        {
            if (board == null || !board.CanReceive(item))
            {
                continue;
            }

            float sqrDistance = (board.GetBoardCenterPosition() - releasePosition).sqrMagnitude;

            if (sqrDistance < bestSqrDistance)
            {
                bestSqrDistance = sqrDistance;
                bestBoard = board;
            }
        }

        return bestBoard;
    }

    #endregion

    #region Interaction Helpers

    private static Transform GetInteractorPoseSource(
        IXRSelectInteractor interactor,
        XRGrabInteractable grabInteractable)
    {
        if (!IsInteractorUsable(interactor))
        {
            return null;
        }

        Transform attachTransform = interactor.GetAttachTransform(grabInteractable);
        return attachTransform != null ? attachTransform : interactor.transform;
    }

    private static void ExitAllSelections(XRGrabInteractable grabInteractable)
    {
        if (grabInteractable == null || grabInteractable.interactionManager == null)
        {
            return;
        }

        List<IXRSelectInteractor> selectingInteractors = new List<IXRSelectInteractor>(grabInteractable.interactorsSelecting);

        for (int i = 0; i < selectingInteractors.Count; i++)
        {
            IXRSelectInteractor interactor = selectingInteractors[i];

            if (interactor != null)
            {
                grabInteractable.interactionManager.SelectExit(interactor, grabInteractable);
            }
        }
    }

    private static bool IsInteractorUsable(IXRSelectInteractor interactor)
    {
        if (interactor == null)
        {
            return false;
        }

        if (interactor is Object unityObject && unityObject == null)
        {
            return false;
        }

        return interactor.transform != null;
    }

    private static bool IsTransformUsable(Transform transformToCheck)
    {
        return transformToCheck != null;
    }

    #endregion

    #region Network Helpers

    private static void ReleaseNetworkHoldLockIfNeeded(XRGrabInteractable grabInteractable, string reason)
    {
        if (grabInteractable == null)
        {
            return;
        }

        NetworkGrabOwnership grabOwnership = grabInteractable.GetComponent<NetworkGrabOwnership>();
        grabOwnership ??= grabInteractable.GetComponentInParent<NetworkGrabOwnership>();
        grabOwnership ??= grabInteractable.GetComponentInChildren<NetworkGrabOwnership>(true);

        grabOwnership?.ReleaseHoldLockForLocalClient(reason);
    }

    #endregion

    #region Utility

    private static bool IsAncestorOrSelf(Transform ancestor, Transform descendant)
    {
        if (ancestor == null || descendant == null)
        {
            return false;
        }

        Transform current = descendant;

        while (current != null)
        {
            if (current == ancestor)
            {
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    private void ClearCarryState()
    {
        stashedGrabInteractable = null;
        originalInteractor = null;
        originalHandedness = InteractorHandedness.None;
        originalReturnPoseSource = null;
        originalReturnLocalPositionOffset = Vector3.zero;
        originalReturnLocalRotationOffset = Quaternion.identity;
        hasOriginalReturnPoseOffset = false;
        carriedRoot = null;
        originalParent = null;
        carriedRigidbody = null;
        carriedState = null;
        hasCarriedRotationOffsetFromSocket = false;
        carriedRotationOffsetFromSocket = Quaternion.identity;
        waitingForOriginalSelectRelease = false;
        stashedFrame = -1;
    }

    #endregion
}