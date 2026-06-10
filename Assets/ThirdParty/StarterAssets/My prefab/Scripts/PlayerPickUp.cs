using UnityEngine;

public class PlayerPickUp : MonoBehaviour
{
    public Transform holdPoint;
    public float pickUpDistance = 3f;

    [Header("Pickup")]
    public LayerMask pickupRaycastMask = ~0;
    public LayerMask pickupItemLayers;

    private GameObject heldObj;
    private Rigidbody heldObjRb;

    public GameObject GetHeldObject()
    {
        return heldObj;
    }

    void Update()
    {
        Transform cam = Camera.main.transform;

        if (Input.GetKeyDown(KeyCode.E))
        {
            if (heldObj == null)
            {
                TryPickUp(cam);
            }
            else
            {
                TryPlaceOrDrop(cam);
            }
        }
    }

    void TryPickUp(Transform cam)
    {
        if (Physics.Raycast(cam.position, cam.forward, out RaycastHit hit, pickUpDistance, pickupRaycastMask))
        {
            GameObject hitObject = hit.rigidbody != null ? hit.rigidbody.gameObject : hit.collider.gameObject;

            Ingredient ingredient = hitObject.GetComponentInParent<Ingredient>();

            GameObject pickupRoot = null;

            if (ingredient != null)
            {
                pickupRoot = ingredient.gameObject;
            }
            else if ((pickupItemLayers.value & (1 << hitObject.layer)) != 0)
            {
                pickupRoot = hitObject;
            }

            if (pickupRoot != null)
            {
                PickUpObject(pickupRoot);
            }
        }
    }

    void PickUpObject(GameObject obj)
    {
        heldObjRb = obj.GetComponent<Rigidbody>();

        if (heldObjRb == null)
        {
            heldObjRb = obj.GetComponentInParent<Rigidbody>();
        }

        if (heldObjRb == null)
        {
            return;
        }

        heldObj = heldObjRb.gameObject;

        heldObjRb.linearVelocity = Vector3.zero;
        heldObjRb.angularVelocity = Vector3.zero;
        heldObjRb.isKinematic = true;
        heldObjRb.useGravity = false;

        heldObj.transform.SetParent(holdPoint);
        heldObj.transform.localPosition = Vector3.zero;
        heldObj.transform.localRotation = Quaternion.identity;
    }

    void TryPlaceOrDrop(Transform cam)
    {
        if (Physics.Raycast(cam.position, cam.forward, out RaycastHit hit, pickUpDistance))
        {
            IItemReceiver receiver = hit.collider.GetComponentInParent<IItemReceiver>();

            if (receiver != null && receiver.CanReceive(heldObj))
            {
                heldObj.transform.SetParent(null);
                receiver.Receive(heldObj, heldObjRb);

                heldObj = null;
                heldObjRb = null;
                return;
            }
        }

        DropObject();
    }

    void DropObject()
    {
        heldObj.transform.SetParent(null);

        if (heldObjRb != null)
        {
            heldObjRb.isKinematic = false;
            heldObjRb.useGravity = true;
        }

        heldObj = null;
        heldObjRb = null;
    }
}