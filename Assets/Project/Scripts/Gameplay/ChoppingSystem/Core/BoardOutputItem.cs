using UnityEngine;
using Unity.Netcode;

/// <summary>
/// Attached to a spawned chopped output item while it is considered "on the board".
/// The component monitors distance from the board center and notifies the board when
/// the output has been removed.
/// </summary>
public class BoardOutputItem : MonoBehaviour
{
    private CuttingBoardController board;
    private bool hasLeftBoard = false;
    private float startCheckTime = 0f;
    private NetworkObject networkObject;

    [SerializeField] private float leaveDistance = 0.4f;
    [SerializeField] private float checkDelaySeconds = 0.15f;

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

    public void SetBoard(CuttingBoardController cuttingBoard)
    {
        board = cuttingBoard;
        hasLeftBoard = false;
        startCheckTime = Time.time;
        networkObject = GetComponent<NetworkObject>();
    }

    private void Update()
    {
        if (board == null || hasLeftBoard)
        {
            return;
        }

        if (Time.time - startCheckTime < checkDelaySeconds)
        {
            return;
        }

        if (networkObject != null &&
            networkObject.IsSpawned &&
            NetworkManager.Singleton != null &&
            NetworkManager.Singleton.IsServer &&
            networkObject.OwnerClientId != NetworkManager.ServerClientId)
        {
            MarkOutputRemoved();
            return;
        }

        Vector3 boardCenter = board.GetBoardCenterPosition();
        Vector3 referencePoint = transform.position;

        if (BoundsUtility.TryGetWorldBounds(gameObject, out Bounds outputBounds))
        {
            referencePoint = ClosestPointOnBounds(outputBounds, boardCenter);
        }

        Vector2 itemXZ = new Vector2(referencePoint.x, referencePoint.z);
        Vector2 boardXZ = new Vector2(boardCenter.x, boardCenter.z);

        float distance = Vector2.Distance(itemXZ, boardXZ);

        if (distance > leaveDistance)
        {
            MarkOutputRemoved();
        }
    }

    private void MarkOutputRemoved()
    {
        hasLeftBoard = true;
        board.NotifyOutputRemoved(gameObject);
    }
}
