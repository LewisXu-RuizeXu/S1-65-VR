using System;
using System.Collections.Generic;
using UnityEngine;

public class ServingZoneRecipeDatabase : MonoBehaviour
{
    [Serializable]
    public class ServingDishMapping
    {
        public string dishTag;
        public bool isCompletedDish = true;
    }

    [SerializeField] private List<ServingDishMapping> dishMappings = new();

    public bool IsCompletedDish(string dishTag)
    {
        foreach (ServingDishMapping mapping in dishMappings)
        {
            if (mapping != null && mapping.dishTag == dishTag)
            {
                return mapping.isCompletedDish;
            }
        }

        return false;
    }

    public bool IsKnownDish(string dishTag)
    {
        foreach (ServingDishMapping mapping in dishMappings)
        {
            if (mapping != null && mapping.dishTag == dishTag)
            {
                return true;
            }
        }

        return false;
    }
}