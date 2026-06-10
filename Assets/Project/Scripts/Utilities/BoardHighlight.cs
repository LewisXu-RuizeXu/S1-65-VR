using UnityEngine;

/// <summary>
/// Provides visual feedback by toggling
/// a highlight color on the object's material.
/// </summary>
public class BoardHighlight : MonoBehaviour
{
    public Color highlightColor = new Color(0.8f, 0.8f, 0.8f);

    private Color originalColor;
    private MeshRenderer meshRenderer;

    private void Awake()
    {
        meshRenderer = GetComponentInChildren<MeshRenderer>();

        if (meshRenderer != null)
        {
            originalColor = meshRenderer.material.GetColor("_BaseColor");
        }
    }

    /// <summary>
    /// Enables or disables the highlight state.
    /// </summary>
    public void ToggleHighlight(bool isOn)
    {
        if (meshRenderer != null)
        {
            meshRenderer.material.SetColor("_BaseColor",
                isOn ? highlightColor : originalColor);
        }
    }
}