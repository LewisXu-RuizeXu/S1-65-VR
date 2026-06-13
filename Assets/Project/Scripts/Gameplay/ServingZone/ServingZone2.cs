using System.Collections;
using UnityEngine;
using TMPro;

/// <summary>
/// ServingZone2 — Shaohong | Sprint 3 | Modified Version
///
/// Attach this script to a GameObject that has a Trigger Collider.
/// That GameObject acts as the serving counter / food outlet area.
///
/// Modified behaviour:
///   1. Accepts objects tagged as CookedBurger or CookedTomatoSoup.
///   2. If a valid cooked food object enters the trigger zone, it disappears.
///   3. If an invalid object enters the trigger zone, it is teleported directly above
///      the GameObject named "Sushi Wood Table".
///   4. After teleporting, the invalid object keeps gravity enabled and continues falling.
///   5. When a valid cooked food object is served, the serving zone flashes green,
///      then automatically returns to its original colour.
/// </summary>
public class ServingZone2 : MonoBehaviour
{
    [Header("Detection Settings")]
    [Tooltip("Tag assigned to cooked burger GameObjects.")]
    public string cookedBurgerTag = "CookedBurger";

    [Tooltip("Tag assigned to cooked tomato soup GameObjects.")]
    public string cookedTomatoSoupTag = "CookedTomatoSoup";

    [Header("Invalid Object Teleport Settings")]
    [Tooltip("Invalid objects will be teleported directly above this GameObject.")]
    public string teleportTargetName = "Sushi Wood Table";

    [Tooltip("How high above the Sushi Wood Table the invalid object will be teleported.")]
    public float teleportHeightOffset = 1.0f;

    [Header("Visual Feedback")]
    [Tooltip("The Renderer of the serving counter — flashes green on a successful serve.")]
    public Renderer zoneRenderer;

    public Color idleColor = new Color(1f, 1f, 1f, 0.3f);
    public Color successColor = new Color(0f, 1f, 0.3f, 0.6f);
    public float flashDuration = 0.8f;

    [Header("UI Feedback (optional)")]
    [Tooltip("Assign a TextMeshPro UI element to show a 'Dish Served!' message. Leave empty to skip.")]
    public TextMeshProUGUI feedbackText;
    public float textDisplayDuration = 1.5f;

    [Header("Audio Feedback (optional)")]
    [Tooltip("Assign an AudioClip to play when a dish is served. Leave empty to skip.")]
    public AudioClip serveSound;

    private AudioSource audioSource;
    private Coroutine flashCoroutine;
    private Coroutine textCoroutine;

    private GameObject teleportTarget;
    private Color originalZoneColor;
    private bool hasOriginalZoneColor = false;

    private void Start()
    {
        if (zoneRenderer == null)
            zoneRenderer = GetComponent<Renderer>();

        if (zoneRenderer != null && zoneRenderer.material != null)
        {
            originalZoneColor = zoneRenderer.material.color;
            hasOriginalZoneColor = true;
        }
        else
        {
            originalZoneColor = idleColor;
        }

        teleportTarget = GameObject.Find(teleportTargetName);

        if (serveSound != null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.clip = serveSound;
        }

        if (feedbackText != null)
            feedbackText.gameObject.SetActive(false);
    }

    private void OnTriggerEnter(Collider other)
    {
        Rigidbody enteredRigidbody = other.attachedRigidbody;
        GameObject enteredObject = enteredRigidbody != null ? enteredRigidbody.gameObject : other.gameObject;

        if (IsValidCookedFood(enteredObject) || IsValidCookedFood(other.gameObject))
        {
            ServeDish(enteredObject);
        }
        else
        {
            TeleportInvalidObject(enteredObject, enteredRigidbody);
        }
    }

    private bool IsValidCookedFood(GameObject obj)
    {
        if (obj == null)
            return false;

        return obj.tag == cookedBurgerTag || obj.tag == cookedTomatoSoupTag;
    }

    private void ServeDish(GameObject dish)
    {
        Debug.Log($"[ServingZone2] Dish served: {dish.name}");

        Destroy(dish);

        if (audioSource != null && serveSound != null)
            audioSource.Play();

        if (flashCoroutine != null)
            StopCoroutine(flashCoroutine);

        flashCoroutine = StartCoroutine(FlashZone());

        if (feedbackText != null)
        {
            if (textCoroutine != null)
                StopCoroutine(textCoroutine);

            textCoroutine = StartCoroutine(ShowFeedbackText("Dish Served!"));
        }
    }

    private void TeleportInvalidObject(GameObject invalidObject, Rigidbody invalidRigidbody)
    {
        if (invalidObject == null)
            return;

        if (teleportTarget == null)
            teleportTarget = GameObject.Find(teleportTargetName);

        if (teleportTarget == null)
        {
            Debug.LogWarning($"[ServingZone2] Cannot find teleport target GameObject named '{teleportTargetName}'.");
            return;
        }

        Vector3 teleportPosition = GetPositionAboveTarget(teleportTarget);

        if (invalidRigidbody == null)
            invalidRigidbody = invalidObject.GetComponent<Rigidbody>();

        if (invalidRigidbody != null)
        {
            invalidRigidbody.useGravity = true;
            invalidRigidbody.isKinematic = false;

            invalidRigidbody.position = teleportPosition;

            invalidRigidbody.linearVelocity = Vector3.down * 0.1f;
            invalidRigidbody.angularVelocity = Vector3.zero;

            invalidRigidbody.WakeUp();
        }
        else
        {
            invalidObject.transform.position = teleportPosition;

            Debug.LogWarning($"[ServingZone2] '{invalidObject.name}' was teleported, but it has no Rigidbody. Add a Rigidbody with Use Gravity enabled if you want it to fall naturally.");
        }

        Debug.Log($"[ServingZone2] Invalid object teleported above {teleportTargetName}: {invalidObject.name}");
    }

    private Vector3 GetPositionAboveTarget(GameObject target)
    {
        Bounds targetBounds;

        if (TryGetObjectBounds(target, out targetBounds))
        {
            return new Vector3(
                targetBounds.center.x,
                targetBounds.max.y + teleportHeightOffset,
                targetBounds.center.z
            );
        }

        return target.transform.position + Vector3.up * teleportHeightOffset;
    }

    private bool TryGetObjectBounds(GameObject target, out Bounds bounds)
    {
        Collider[] colliders = target.GetComponentsInChildren<Collider>();

        if (colliders.Length > 0)
        {
            bounds = colliders[0].bounds;

            for (int i = 1; i < colliders.Length; i++)
            {
                bounds.Encapsulate(colliders[i].bounds);
            }

            return true;
        }

        Renderer[] renderers = target.GetComponentsInChildren<Renderer>();

        if (renderers.Length > 0)
        {
            bounds = renderers[0].bounds;

            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            return true;
        }

        bounds = new Bounds(target.transform.position, Vector3.zero);
        return false;
    }

    private IEnumerator FlashZone()
    {
        Color returnColor = hasOriginalZoneColor ? originalZoneColor : idleColor;

        SetZoneColor(successColor);

        float elapsed = 0f;

        while (elapsed < flashDuration)
        {
            elapsed += Time.deltaTime;

            float t = flashDuration <= 0f ? 1f : Mathf.Clamp01(elapsed / flashDuration);
            SetZoneColor(Color.Lerp(successColor, returnColor, t));

            yield return null;
        }

        SetZoneColor(returnColor);
        flashCoroutine = null;
    }

    private IEnumerator ShowFeedbackText(string message)
    {
        feedbackText.text = message;
        feedbackText.gameObject.SetActive(true);

        yield return new WaitForSeconds(textDisplayDuration);

        feedbackText.gameObject.SetActive(false);
        textCoroutine = null;
    }

    private void SetZoneColor(Color color)
    {
        if (zoneRenderer != null && zoneRenderer.material != null)
            zoneRenderer.material.color = color;
    }
}
