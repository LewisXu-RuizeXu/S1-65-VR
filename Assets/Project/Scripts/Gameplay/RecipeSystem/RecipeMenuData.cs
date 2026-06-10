using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Represents a single ingredient entry inside a recipe.
/// Each entry defines:
/// - the ingredient name
/// - required quantity
/// - processing requirements (chop / cook)
/// - cooking duration (if applicable)
/// </summary>
[System.Serializable] // Allows this class to be visible and editable in Unity Inspector
public class IngredientEntry
{
    /// <summary>
    /// Name of the ingredient (e.g., Tomato, Meat, Bread)
    /// </summary>
    public string ingredientName;

    /// <summary>
    /// Number of this ingredient required in the recipe
    /// </summary>
    public int ingredientCount;

    /// <summary>
    /// Indicates whether this ingredient must be chopped before use
    /// </summary>
    public bool needsChop;

    /// <summary>
    /// Indicates whether this ingredient must be cooked
    /// </summary>
    public bool needsCook;

    /// <summary>
    /// Time required to cook this ingredient (in seconds)
    /// Only relevant if needsCook is true
    /// </summary>
    public float cookTime;
}

/// <summary>
/// ScriptableObject that defines a recipe menu.
/// This acts as a data container that can be created as an asset in Unity.
/// A recipe includes:
/// - recipe name
/// - a list of required ingredients
/// - order time limit
/// </summary>
[CreateAssetMenu(fileName = "NewRecipeMenu", menuName = "Recipe System/Recipe Menu Data")]
public class RecipeMenuData : ScriptableObject
{
    [Header("Basic Info")]

    /// <summary>
    /// Display name of the recipe (e.g., "Burger", "Tomato Soup")
    /// </summary>
    public string recipeName;

    [Header("Ingredient List")]

    /// <summary>
    /// List of all ingredients required for this recipe.
    /// Each element represents one type of ingredient.
    /// </summary>
    public List<IngredientEntry> ingredients = new List<IngredientEntry>();

    [Header("Recipe Rules")]

    /// <summary>
    /// Time limit (in seconds) for completing this order
    /// </summary>
    public float orderTimeLimit;
}