using UnityEngine;

[System.Serializable]
public class PotRecipeData
{
    public string inputTag;
    public int requiredAmount;
    public float cookTime;
    [Header("Optional")]
    public GameObject outputPrefab; 
}
