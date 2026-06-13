using UnityEngine;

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

    public void ToggleHighlight(bool isOn)
    {
        if (meshRenderer != null)
        {
            meshRenderer.material.SetColor("_BaseColor",
                isOn ? highlightColor : originalColor);
        }
    }
}