using UnityEngine;

/// <summary>
/// Utility methods for calculating world-space bounds
/// from renderers or colliders within a GameObject hierarchy.
/// </summary>
public static class BoundsUtility
{
    /// <summary>
    /// Attempts to compute the combined world-space bounds
    /// of a GameObject and all of its children.
    /// </summary>
    public static bool TryGetWorldBounds(GameObject root, out Bounds bounds)
    {
        bounds = default;

        if (root == null)
        {
            return false;
        }

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        bool hasBounds = false;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
            {
                continue;
            }

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        if (hasBounds)
        {
            return true;
        }

        Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider collider = colliders[i];
            if (collider == null)
            {
                continue;
            }

            if (!hasBounds)
            {
                bounds = collider.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(collider.bounds);
            }
        }

        return hasBounds;
    }
}