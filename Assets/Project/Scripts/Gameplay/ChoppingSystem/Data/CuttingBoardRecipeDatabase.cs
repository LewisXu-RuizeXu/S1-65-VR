using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stores ingredient-to-product recipes used by
/// the cutting board processing system.
/// </summary>
public class CuttingBoardRecipeDatabase : MonoBehaviour
{
    [Header("Ingredient Mapping")]
    [SerializeField] private List<IngredientToProductMap> ingredientMappings = new();

    private Dictionary<string, GameObject> ingredientMapDict;

    private void Awake()
    {
        BuildIngredientMap();
    }

    /// <summary>
    /// Builds a lookup table for converting ingredient tags
    /// into their corresponding output prefabs.
    /// </summary>
    private void BuildIngredientMap()
    {
        ingredientMapDict = new Dictionary<string, GameObject>();

        foreach (IngredientToProductMap map in ingredientMappings)
        {
            if (map == null)
            {
                Debug.LogWarning($"{name}: Found a null ingredient mapping entry.");
                continue;
            }

            if (string.IsNullOrEmpty(map.ingredientTag) || map.ingredientTag.Trim().Length == 0)
            {
                Debug.LogWarning($"{name}: Ingredient Mapping has an empty tag.");
                continue;
            }

            if (map.outputPrefab == null)
            {
                Debug.LogWarning($"{name}: Ingredient Mapping for tag '{map.ingredientTag}' has no output prefab.");
                continue;
            }

            string trimmedTag = map.ingredientTag.Trim();

            if (ingredientMapDict.ContainsKey(trimmedTag))
            {
                Debug.LogWarning($"{name}: Duplicate ingredient tag '{trimmedTag}' found. Later entry ignored.");
                continue;
            }

            ingredientMapDict.Add(trimmedTag, map.outputPrefab);
        }
    }

    /// <summary>
    /// Attempts to retrieve the processed output prefab
    /// associated with the specified ingredient tag.
    /// </summary>
    public bool TryGetOutputPrefab(string ingredientTag, out GameObject outputPrefab)
    {
        outputPrefab = null;

        if (string.IsNullOrEmpty(ingredientTag))
        {
            return false;
        }

        if (ingredientMapDict == null)
        {
            BuildIngredientMap();
        }

        return ingredientMapDict.TryGetValue(ingredientTag.Trim(), out outputPrefab);
    }
}