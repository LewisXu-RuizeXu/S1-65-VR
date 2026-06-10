using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
/// <summary>
/// Reports pickup interactions for ingredient objects
/// when they are grabbed by a player.
/// </summary>
public class Ingredient : MonoBehaviour
{
    private IngredientSpawner spawner;

    private void Awake()
    {
        XRGrabInteractable grab = GetComponent<XRGrabInteractable>();
        if (grab != null)
            grab.selectEntered.AddListener(OnGrabbed);
    }

    private void OnGrabbed(SelectEnterEventArgs args)
    {
        if (NetworkEventReporter.Instance != null)
            NetworkEventReporter.Instance.ReportPickup();
    }
}
