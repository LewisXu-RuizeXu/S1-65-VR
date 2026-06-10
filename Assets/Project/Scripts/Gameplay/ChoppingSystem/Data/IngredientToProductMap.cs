using UnityEngine;

[System.Serializable]

/// <summary>
/// Defines a recipe mapping between an ingredient tag
/// and the prefab produced after processing.
/// </summary>
public class IngredientToProductMap
{
    public string ingredientTag;
    public GameObject outputPrefab;
}