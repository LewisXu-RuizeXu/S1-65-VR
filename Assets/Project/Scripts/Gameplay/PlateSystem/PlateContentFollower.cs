using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;


/// <summary>
/// Keeps plated food attached to a plate and disables
/// its independent interaction and physics behaviour.
/// </summary>
public class PlateContentFollower : MonoBehaviour
{
    private Plate plate;

    public Plate Plate => plate;

    /// <summary>
    /// Attaches a food object to a plate and converts it
    /// into plate-controlled content.
    /// </summary>
    public static void Attach(GameObject content, Plate targetPlate)
    {
        if (content == null || targetPlate == null)
        {
            return;
        }

        PlateContentFollower follower = content.GetComponent<PlateContentFollower>();
        if (follower == null)
        {
            follower = content.AddComponent<PlateContentFollower>();
        }

        follower.plate = targetPlate;
        follower.ApplyPlatePose();
        follower.DisableIndependentInteraction();
    }

    /// <summary>
    /// Updates the content transform to match the plate's
    /// designated food attachment point.
    /// </summary>
    private void LateUpdate()
    {
        ApplyPlatePose();
    }

    private void ApplyPlatePose()
    {
        if (plate == null)
        {
            return;
        }

        Transform foodPoint = plate.GetFoodPoint();
        transform.SetPositionAndRotation(foodPoint.position, foodPoint.rotation);
    }
    /// <summary>
    /// Disables grabbing, collisions, and physics so the
    /// content behaves as part of the plate rather than
    /// an independent interactable object.
    /// </summary>
    private void DisableIndependentInteraction()
    {
        XRGrabInteractable[] grabInteractables = GetComponentsInChildren<XRGrabInteractable>(true);
        for (int i = 0; i < grabInteractables.Length; i++)
        {
            if (grabInteractables[i] != null)
            {
                grabInteractables[i].enabled = false;
            }
        }

        Collider[] colliders = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null)
            {
                colliders[i].isTrigger = true;
            }
        }

        Rigidbody[] rigidbodies = GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < rigidbodies.Length; i++)
        {
            Rigidbody rb = rigidbodies[i];
            if (rb == null)
            {
                continue;
            }

            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.useGravity = false;
            rb.isKinematic = true;
        }
    }
}
