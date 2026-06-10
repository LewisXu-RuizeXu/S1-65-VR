using UnityEngine;
using UnityEngine.InputSystem;
using XRInputDevice = UnityEngine.XR.InputDevice;
using XRInputDevices = UnityEngine.XR.InputDevices;
using XRNode = UnityEngine.XR.XRNode;
using XRCommonUsages = UnityEngine.XR.CommonUsages;

/// <summary>
/// Handles keyboard and VR controller interactions for the
/// recipe board, allowing players to start and stop the
/// recipe timer through networked UI requests.
/// </summary>
public class RecipeBoardInputController : MonoBehaviour
{
    [SerializeField] private RecipeBoardNetworkUI recipeBoard;

    private XRInputDevice rightHand;
    private bool lastAPressed;
    private bool lastBPressed;

    private void Start()
    {
        rightHand = XRInputDevices.GetDeviceAtXRNode(XRNode.RightHand);
    }

    private void Update()
    {
        CheckKeyboardInput();
        CheckVRControllerInput();
    }

    private void CheckKeyboardInput()
    {
        if (Keyboard.current == null) return;

        if (Keyboard.current.digit1Key.wasPressedThisFrame)
        {
            StartRecipeTimer();
        }

        if (Keyboard.current.digit2Key.wasPressedThisFrame)
        {
            StopRecipeTimer();
        }
    }

    private void CheckVRControllerInput()
    {
        if (!rightHand.isValid)
        {
            rightHand = XRInputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            return;
        }

        rightHand.TryGetFeatureValue(XRCommonUsages.primaryButton, out bool aPressed);
        rightHand.TryGetFeatureValue(XRCommonUsages.secondaryButton, out bool bPressed);

        if (aPressed && !lastAPressed)
        {
            StartRecipeTimer();
        }

        if (bPressed && !lastBPressed)
        {
            StopRecipeTimer();
        }

        lastAPressed = aPressed;
        lastBPressed = bPressed;
    }

    public void StartRecipeTimer()
    {
        if (recipeBoard == null) return;

        Debug.Log("START TIMER");
        recipeBoard.RequestStartTimer();
    }

    public void StopRecipeTimer()
    {
        if (recipeBoard == null) return;

        Debug.Log("STOP TIMER");
        recipeBoard.RequestStopTimer();
    }
}