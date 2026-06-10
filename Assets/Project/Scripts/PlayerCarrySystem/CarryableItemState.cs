using UnityEngine;

/// <summary>
/// Tracks whether a carryable item is currently stashed on a player's avatar hand.
/// Used by gameplay systems to prevent hidden/stashed items from being detected,
/// interacted with, submitted, or processed as normal world objects.
/// </summary>
public class CarryableItemState : MonoBehaviour
{
    public bool IsStashedOnAvatarHand { get; private set; }
    public Component CurrentCarrier { get; private set; }

    public void SetStashedOnAvatarHand(bool isStashed, Component carrier)
    {
        IsStashedOnAvatarHand = isStashed;
        CurrentCarrier = isStashed ? carrier : null;
    }

    public static CarryableItemState GetOrAdd(GameObject item)
    {
        if (item == null)
        {
            return null;
        }

        if (!item.TryGetComponent(out CarryableItemState state))
        {
            state = item.AddComponent<CarryableItemState>();
        }

        return state;
    }

    public static bool IsStashed(GameObject item)
    {
        if (item == null)
        {
            return false;
        }

        CarryableItemState state = item.GetComponentInParent<CarryableItemState>();

        if (state == null)
        {
            state = item.GetComponentInChildren<CarryableItemState>(true);
        }

        return state != null && state.IsStashedOnAvatarHand;
    }
}
