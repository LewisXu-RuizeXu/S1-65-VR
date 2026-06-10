using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Automatically manages fallback avatar hand carry support by creating,
/// updating, and removing a local carry controller when no valid network-owned
/// avatar carry controller is available. Provides right-hand target discovery,
/// simulator support, and scene-wide fallback initialization for item carrying.
/// </summary>
public class AvatarHandCarryBootstrapper : MonoBehaviour
{
    private const float ScanInterval = 0.5f;
    private const string SimulatorRightHandAnchorName = "[Simulator Avatar Right Hand Carry Anchor]";

    private static AvatarHandCarryBootstrapper instance;

    private AvatarHandCarryController fallbackController;
    private Transform simulatorRightHandAnchor;
    private float nextScanTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance != null)
        {
            return;
        }

        GameObject bootstrapperObject = new GameObject("[AvatarHandCarryBootstrapper]");
        bootstrapperObject.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(bootstrapperObject);
        instance = bootstrapperObject.AddComponent<AvatarHandCarryBootstrapper>();
    }

    private void Update()
    {
        TryUpdateSimulatorRightHandAnchorPose();

        if (Time.unscaledTime < nextScanTime)
        {
            return;
        }

        nextScanTime = Time.unscaledTime + ScanInterval;
        RefreshFallbackController();
    }

    private void OnDestroy()
    {
        DestroyFallbackController();
        DestroySimulatorRightHandAnchor();

        if (instance == this)
        {
            instance = null;
        }
    }

    private void RefreshFallbackController()
    {
        if (HasNetworkOwnedCarryController())
        {
            DestroyFallbackController();
            return;
        }

        Transform fallbackTarget = FindFallbackRightHandTarget() ?? EnsureSimulatorRightHandAnchor();

        if (fallbackTarget == null)
        {
            DestroyFallbackController();
            return;
        }

        if (fallbackController == null)
        {
            GameObject fallbackObject = new GameObject("[Local Avatar Hand Carry Fallback]");
            fallbackObject.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(fallbackObject);
            fallbackController = fallbackObject.AddComponent<AvatarHandCarryController>();
        }

        Transform fallbackPoseSource = FindSceneTransform("Right Controller") ?? fallbackTarget;
        fallbackController.Initialize(fallbackTarget, true, fallbackPoseSource);
    }

    private void DestroyFallbackController()
    {
        if (fallbackController == null)
        {
            return;
        }

        fallbackController.ForceReturnStashedItem();
        Destroy(fallbackController.gameObject);
        fallbackController = null;
    }

    private Transform EnsureSimulatorRightHandAnchor()
    {
        if (simulatorRightHandAnchor == null)
        {
            GameObject anchorObject = new GameObject(SimulatorRightHandAnchorName);
            anchorObject.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(anchorObject);
            simulatorRightHandAnchor = anchorObject.transform;
        }

        return TryUpdateSimulatorRightHandAnchorPose() ? simulatorRightHandAnchor : null;
    }

    private void DestroySimulatorRightHandAnchor()
    {
        if (simulatorRightHandAnchor == null)
        {
            return;
        }

        Destroy(simulatorRightHandAnchor.gameObject);
        simulatorRightHandAnchor = null;
    }

    private bool TryUpdateSimulatorRightHandAnchorPose()
    {
        if (simulatorRightHandAnchor == null)
        {
            return false;
        }

        Transform head = Camera.main != null ? Camera.main.transform : FindSceneTransform("Main Camera");

        if (head == null)
        {
            return false;
        }

        Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);

        if (forward.sqrMagnitude < 0.0001f)
        {
            forward = Vector3.ProjectOnPlane(head.parent != null ? head.parent.forward : Vector3.forward, Vector3.up);
        }

        if (forward.sqrMagnitude < 0.0001f)
        {
            forward = Vector3.forward;
        }

        forward.Normalize();
        Quaternion yawRotation = Quaternion.LookRotation(forward, Vector3.up);
        Vector3 position =
            head.position +
            yawRotation * new Vector3(0.36f, -0.45f, 0.08f);

        simulatorRightHandAnchor.SetPositionAndRotation(position, yawRotation);
        return true;
    }

    private bool HasNetworkOwnedCarryController()
    {
        AvatarHandCarryController[] controllers = FindObjectsByType<AvatarHandCarryController>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        foreach (AvatarHandCarryController controller in controllers)
        {
            if (controller == null || controller == fallbackController || controller.IsFallbackController)
            {
                continue;
            }

            if (controller.CanProcessLocalInputNow)
            {
                return true;
            }
        }

        return false;
    }

    private static Transform FindFallbackRightHandTarget()
    {
        VRNetworkFollow[] avatars = FindObjectsByType<VRNetworkFollow>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);

        foreach (VRNetworkFollow avatar in avatars)
        {
            if (avatar == null || !avatar.IsLocalOwnerAvatar)
            {
                continue;
            }

            Transform rightHand = avatar.RightHandTransform;

            if (rightHand != null)
            {
                return rightHand;
            }
        }

        if (TryFindVisibleSceneRightHandTarget(out Transform sceneRightHand))
        {
            return sceneRightHand;
        }

        return null;
    }

    private static bool TryFindVisibleSceneRightHandTarget(out Transform rightHandTarget)
    {
        rightHandTarget = null;
        Transform[] sceneTransforms = FindObjectsByType<Transform>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        int bestScore = int.MinValue;

        foreach (Transform sceneTransform in sceneTransforms)
        {
            if (sceneTransform == null ||
                !sceneTransform.gameObject.scene.IsValid() ||
                IsControllerLikeTransform(sceneTransform))
            {
                continue;
            }

            Transform candidateRightHand = GetRightHandTargetFromSceneTransform(sceneTransform);

            if (candidateRightHand == null ||
                !HasRightHandMeshRenderer(candidateRightHand))
            {
                continue;
            }

            int score = GetRightHandTargetScore(candidateRightHand);

            if (score == int.MinValue)
            {
                continue;
            }

            if (score > bestScore)
            {
                bestScore = score;
                rightHandTarget = candidateRightHand;
            }
        }

        return rightHandTarget != null;
    }

    private static Transform GetRightHandTargetFromSceneTransform(Transform sceneTransform)
    {
        if (sceneTransform == null)
        {
            return null;
        }

        string objectName = sceneTransform.name.Trim();

        if (objectName == "RightHand")
        {
            return sceneTransform;
        }

        if (objectName == "RightHandMesh")
        {
            return sceneTransform.parent != null && sceneTransform.parent.name.Trim() == "RightHand"
                ? sceneTransform.parent
                : sceneTransform;
        }

        return null;
    }

    private static bool HasRightHandMeshRenderer(Transform candidateRightHand)
    {
        if (candidateRightHand == null)
        {
            return false;
        }

        Renderer[] renderers = candidateRightHand.GetComponentsInChildren<Renderer>(true);

        foreach (Renderer renderer in renderers)
        {
            if (renderer != null && renderer.name.Trim() == "RightHandMesh")
            {
                return true;
            }
        }

        return false;
    }

    private static int GetRightHandTargetScore(Transform candidateRightHand)
    {
        int score = 0;
        NetworkObject networkObject = candidateRightHand.GetComponentInParent<NetworkObject>();

        if (networkObject != null)
        {
            if (networkObject.IsSpawned && !networkObject.IsOwner)
            {
                return int.MinValue;
            }

            score += networkObject.IsSpawned ? 1000 : 100;
        }

        if (candidateRightHand.gameObject.activeInHierarchy)
        {
            score += 20;
        }

        if (candidateRightHand.name.Trim() == "RightHand")
        {
            score += 10;
        }

        return score;
    }

    private static bool IsControllerLikeTransform(Transform candidate)
    {
        if (candidate == null)
        {
            return false;
        }

        string objectName = candidate.name.ToLowerInvariant();
        return objectName.Contains("controller") || objectName.Contains("camera");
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
            if (sceneTransform == null ||
                !sceneTransform.gameObject.scene.IsValid() ||
                sceneTransform.name != objectName)
            {
                continue;
            }

            return sceneTransform;
        }

        return null;
    }
}
