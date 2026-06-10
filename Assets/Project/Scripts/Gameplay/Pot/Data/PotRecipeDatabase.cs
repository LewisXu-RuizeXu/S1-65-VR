using System.Collections.Generic;
using UnityEngine;

public class PotRecipeDatabase : MonoBehaviour
{
    public List<PotRecipeData> recipes;

    public bool TryGetRecipe(string tag, out PotRecipeData recipe)
    {
        recipe = null;

        if (recipes == null)
        {
            return false;
        }

        foreach (var r in recipes)
        {
            if (r == null)
            {
                continue;
            }

            if (r.inputTag == tag)
            {
                recipe = r;
                return true;
            }
        }

        return false;
    }
}