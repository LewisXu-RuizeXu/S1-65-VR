using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(Collider))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(XRGrabInteractable))]

// Legacy single-player implementation.
// Retained for reference after migration to the networked interaction system.
public class VRItemSubmitter : MonoBehaviour
{
    private XRGrabInteractable grabInteractable;
    private Rigidbody rb;

    private void Awake()
    {
        grabInteractable = GetComponent<XRGrabInteractable>();
        rb = GetComponent<Rigidbody>();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (CarryableItemState.IsStashed(gameObject))
        {
            return;
        }

        IItemReceiver receiver = other.GetComponentInParent<IItemReceiver>();

        if (receiver == null)
        {
            return;
        }

        if (!receiver.CanReceive(gameObject))
        {
            return;
        }

        ForceReleaseFromHand();

        receiver.Receive(gameObject, rb);
    }

    private void ForceReleaseFromHand()
    {
        if (grabInteractable == null)
        {
            return;
        }

        if (!grabInteractable.isSelected)
        {
            return;
        }

        IXRSelectInteractor interactor = grabInteractable.firstInteractorSelecting;

        if (interactor == null)
        {
            return;
        }

        grabInteractable.interactionManager.SelectExit(interactor, grabInteractable);
    }
}
