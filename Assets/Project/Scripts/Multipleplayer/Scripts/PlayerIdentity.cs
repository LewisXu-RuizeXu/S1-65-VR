using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Assigns and synchronizes a unique player identifier
/// based on the client's network ownership.
/// </summary>
public class PlayerIdentity : NetworkBehaviour
{
    public NetworkVariable<int> playerId = new NetworkVariable<int>();

    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            playerId.Value = (int)OwnerClientId;
        }

        Debug.Log("Player ID: " + playerId.Value);
    }
}