using UnityEngine;
using Unity.Netcode;
using Unity.XR.CoreUtils;

/// <summary>
/// Client-side component that captures local VR tracking data
/// and periodically sends pose updates to the server.
/// </summary>
public class LocalVRDataReporter : NetworkBehaviour
{
    // References to local XR tracking objects.
    [Header("XR References")]
    public XROrigin xrOrigin;
    public Transform head;
    public Transform leftHand;
    public Transform rightHand;

    // Pose transmission frequency.
    [Header("Send Settings")]
    public float sendInterval = 1f / 60f;

    private float timer;

    /// <summary>
    /// Automatically locates XR tracking objects when references
    /// have not been assigned manually.
    /// </summary>
    private void Start()
    {
        if (xrOrigin == null)
            xrOrigin = FindFirstObjectByType<XROrigin>();

        if (head == null && xrOrigin != null)
            head = xrOrigin.Camera.transform;

        if (xrOrigin != null)
        {
            Transform[] children = xrOrigin.GetComponentsInChildren<Transform>(true);

            // Locate controller transforms by name within the XR hierarchy.
            foreach (Transform t in children)
            {
                string lower = t.name.ToLower();

                if (leftHand == null && lower.Contains("left controller"))
                    leftHand = t;

                if (rightHand == null && lower.Contains("right controller"))
                    rightHand = t;
            }
        }
    }

    /// <summary>
    /// Sends the latest headset and controller poses
    /// to the server at a fixed interval.
    /// </summary>
    private void Update()
    {
        if (NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsClient ||
            !NetworkManager.Singleton.IsListening ||
            !IsSpawned)
            return;

        if (head == null || leftHand == null || rightHand == null)
            return;

        timer += Time.deltaTime;

        if (timer >= sendInterval)
        {
            timer = 0f;

            double serverTimestamp = NetworkManager.Singleton.ServerTime.Time;

            SendVRDataServerRpc(
                NetworkManager.Singleton.LocalClientId,
                serverTimestamp,
                head.position,
                head.rotation,
                leftHand.position,
                leftHand.rotation,
                rightHand.position,
                rightHand.rotation
            );
        }
    }

    [ServerRpc(RequireOwnership = false)]
    private void SendVRDataServerRpc(
        ulong clientId,
        double serverTimestamp,
        Vector3 headPos,
        Quaternion headRot,
        Vector3 leftPos,
        Quaternion leftRot,
        Vector3 rightPos,
        Quaternion rightRot)
    {
        if (HostDataManager.Instance == null)
            return;

        HostDataManager.Instance.ReceiveVRData(
            clientId,
            serverTimestamp,
            headPos,
            headRot,
            leftPos,
            leftRot,
            rightPos,
            rightRot
        );
    }
}
