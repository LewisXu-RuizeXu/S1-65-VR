using Unity.Netcode;
using UnityEngine;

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