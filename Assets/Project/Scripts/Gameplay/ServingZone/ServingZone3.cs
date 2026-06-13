//using System.Collections.Generic;
//using System.Reflection;
//using TMPro;
//using UnityEngine;

///// <summary>
///// ServingZone3 detects dishes entering the serving zone.
///// 
///// If the entering GameObject has the tag:
///// - "CookedBurger"
///// - "CookedTomatoSoup"
///// it is counted as a Completed dish.
///// 
///// If the entering GameObject does not have either of those tags,
///// it is counted as an Unfinished dish.
///// 
///// The result is displayed in real time on the RecipeBoardInfo text
///// through RecipeBoardUI.
///// 
///// When RecipeBoardUI.timeLeft reaches 0,
///// both counts are immediately reset to zero.
///// </summary>
//public class ServingZone3 : MonoBehaviour
//{
//    [Header("Recipe Board UI Reference")]

//    [Tooltip("Drag the GameObject that has RecipeBoardUI.cs attached here. If left empty, the script will try to find it automatically.")]
//    [SerializeField] private RecipeBoardUI recipeBoardUI;

//    [Tooltip("Optional. If left empty, this script will use recipeBoardUI.recipeText.")]
//    [SerializeField] private TMP_Text recipeBoardInfoText;

//    [Header("Completed Dish Tags")]

//    [SerializeField] private string cookedBurgerTag = "CookedBurger";
//    [SerializeField] private string cookedTomatoSoupTag = "CookedTomatoSoup";

//    [Header("Serving Zone Settings")]

//    [Tooltip("If true, the same object will only be counted once while it remains inside the serving zone.")]
//    [SerializeField] private bool countSameObjectOnlyOnceWhileInside = true;

//    [Tooltip("Optional. Turn this on only if you want the dish to disappear after being detected.")]
//    [SerializeField] private bool destroyDishAfterDetection = false;

//    private int completedDishCount = 0;
//    private int unfinishedDishCount = 0;

//    private readonly HashSet<int> objectsCurrentlyInside = new HashSet<int>();

//    private FieldInfo timeLeftField;
//    private bool hasResetAfterTimerEnded = false;

//    private const string CounterBlockStart = "\n\n--- Serving Zone Result ---";

//    public int CompletedDishCount
//    {
//        get { return completedDishCount; }
//    }

//    public int UnfinishedDishCount
//    {
//        get { return unfinishedDishCount; }
//    }

//    private void Awake()
//    {
//        // Check whether this serving zone has a Collider.
//        Collider zoneCollider = GetComponent<Collider>();

//        if (zoneCollider == null)
//        {
//            Debug.LogWarning("ServingZone3 needs a Collider on the same GameObject. Set the Collider's Is Trigger option to true.");
//        }
//        else if (!zoneCollider.isTrigger)
//        {
//            Debug.LogWarning("ServingZone3 works best when the Collider's Is Trigger option is turned on.");
//        }

//        // Automatically find RecipeBoardUI if it was not assigned in the Inspector.
//        if (recipeBoardUI == null)
//        {
//            recipeBoardUI = FindFirstObjectByType<RecipeBoardUI>();
//        }

//        if (recipeBoardUI == null)
//        {
//            Debug.LogError("ServingZone3 could not find RecipeBoardUI. Please drag the object with RecipeBoardUI.cs into the Recipe Board UI field.");
//            return;
//        }

//        // If no TMP_Text was manually assigned, use the text object controlled by RecipeBoardUI.
//        if (recipeBoardInfoText == null)
//        {
//            recipeBoardInfoText = recipeBoardUI.recipeText;
//        }

//        if (recipeBoardInfoText == null)
//        {
//            Debug.LogError("ServingZone3 could not find RecipeBoardInfo text. Please assign recipeText in RecipeBoardUI or drag the TMP_Text object here.");
//        }

//        // RecipeBoardUI.timeLeft is private, so reflection is used to read it.
//        timeLeftField = typeof(RecipeBoardUI).GetField("timeLeft", BindingFlags.Instance | BindingFlags.NonPublic);

//        if (timeLeftField == null)
//        {
//            Debug.LogError("ServingZone3 could not access RecipeBoardUI.timeLeft. Check that the field name is still 'timeLeft'.");
//        }
//    }

//    private void OnTriggerEnter(Collider other)
//    {
//        // If the round has already ended, do not count new dishes.
//        if (IsCurrentRoundFinished())
//        {
//            ResetDishCounts();
//            RefreshRecipeBoardInfo();
//            return;
//        }

//        GameObject detectedObject = GetMainDetectedObject(other);

//        if (detectedObject == null)
//        {
//            return;
//        }

//        int objectId = detectedObject.GetInstanceID();

//        // Prevent double counting if the same object has multiple colliders
//        // or stays inside the serving zone.
//        if (countSameObjectOnlyOnceWhileInside && objectsCurrentlyInside.Contains(objectId))
//        {
//            return;
//        }

//        objectsCurrentlyInside.Add(objectId);

//        if (IsCompletedDish(detectedObject))
//        {
//            completedDishCount++;
//            Debug.Log("Completed dish detected: " + detectedObject.name);
//        }
//        else
//        {
//            unfinishedDishCount++;
//            Debug.Log("Unfinished dish detected: " + detectedObject.name);
//        }

//        RefreshRecipeBoardInfo();

//        if (destroyDishAfterDetection)
//        {
//            Destroy(detectedObject);
//        }
//    }

//    private void OnTriggerExit(Collider other)
//    {
//        GameObject detectedObject = GetMainDetectedObject(other);

//        if (detectedObject == null)
//        {
//            return;
//        }

//        int objectId = detectedObject.GetInstanceID();

//        if (objectsCurrentlyInside.Contains(objectId))
//        {
//            objectsCurrentlyInside.Remove(objectId);
//        }
//    }

//    private void LateUpdate()
//    {
//        // RecipeBoardUI rewrites recipeText every frame.
//        // LateUpdate runs after Update, so this script appends the counts
//        // after RecipeBoardUI has refreshed the recipe board.
//        if (IsCurrentRoundFinished())
//        {
//            if (!hasResetAfterTimerEnded || completedDishCount != 0 || unfinishedDishCount != 0)
//            {
//                ResetDishCounts();
//                hasResetAfterTimerEnded = true;
//            }
//        }
//        else
//        {
//            hasResetAfterTimerEnded = false;
//        }

//        RefreshRecipeBoardInfo();
//    }

//    private GameObject GetMainDetectedObject(Collider other)
//    {
//        // If the entering collider belongs to a Rigidbody object,
//        // use the Rigidbody GameObject as the main dish object.
//        if (other.attachedRigidbody != null)
//        {
//            return other.attachedRigidbody.gameObject;
//        }

//        // Otherwise, use the collider's own GameObject.
//        return other.gameObject;
//    }

//    private bool IsCompletedDish(GameObject detectedObject)
//    {
//        // Use string comparison instead of CompareTag,
//        // because CompareTag can throw an error if the tag has not been created in Unity.
//        return detectedObject.tag == cookedBurgerTag || detectedObject.tag == cookedTomatoSoupTag;
//    }

//    private bool IsCurrentRoundFinished()
//    {
//        if (recipeBoardUI == null || timeLeftField == null)
//        {
//            return false;
//        }

//        object value = timeLeftField.GetValue(recipeBoardUI);

//        if (value is float currentTimeLeft)
//        {
//            return currentTimeLeft <= 0f;
//        }

//        return false;
//    }

//    private void ResetDishCounts()
//    {
//        completedDishCount = 0;
//        unfinishedDishCount = 0;
//        objectsCurrentlyInside.Clear();
//    }

//    private void RefreshRecipeBoardInfo()
//    {
//        if (recipeBoardInfoText == null)
//        {
//            return;
//        }

//        string originalBoardText = RemoveOldCounterBlock(recipeBoardInfoText.text);

//        recipeBoardInfoText.text =
//            originalBoardText +
//            CounterBlockStart + "\n" +
//            "Unfinished dish: " + unfinishedDishCount + "\n" +
//            "Completed dish: " + completedDishCount;
//    }

//    private string RemoveOldCounterBlock(string text)
//    {
//        if (string.IsNullOrEmpty(text))
//        {
//            return "";
//        }

//        int counterStartIndex = text.IndexOf(CounterBlockStart);

//        if (counterStartIndex >= 0)
//        {
//            return text.Substring(0, counterStartIndex);
//        }

//        return text;
//    }
//}
