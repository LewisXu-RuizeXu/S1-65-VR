using UnityEngine;

public interface IItemReceiver
{
    bool CanReceive(GameObject item);
    void Receive(GameObject item, Rigidbody itemRb);
}