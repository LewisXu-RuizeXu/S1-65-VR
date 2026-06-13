using Unity.Netcode;
using UnityEngine;

public class NetworkPlayerMovement : NetworkBehaviour
{
    public float moveSpeed = 3f;

    private NetworkVariable<Vector3> networkPosition = new NetworkVariable<Vector3>(
        readPerm: NetworkVariableReadPermission.Everyone,
        writePerm: NetworkVariableWritePermission.Owner);

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        if (IsOwner)
        {
            networkPosition.Value = transform.position;
        }
    }

    private void Update()
    {
        // Only owner processes input and updates position
        if (!IsOwner) return;

        float x = Input.GetAxis("Horizontal");
        float z = Input.GetAxis("Vertical");

        Vector3 move = new Vector3(x, 0f, z);
        Vector3 newPosition = transform.position + move * moveSpeed * Time.deltaTime;
        
        networkPosition.Value = newPosition;
    }

    private void LateUpdate()
    {
        // All clients apply the networked position
        transform.position = networkPosition.Value;
    }
}