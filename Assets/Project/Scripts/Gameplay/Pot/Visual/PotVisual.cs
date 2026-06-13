using UnityEngine;

public class PotVisual : MonoBehaviour
{
    [Header("Pot Body")]
    [SerializeField] private Renderer potRenderer;
    [SerializeField] private Color idlePotColor = Color.white;

    [Header("Soup")]
    [SerializeField] private GameObject soupVisual;
    [SerializeField] private Renderer soupRenderer;
    [SerializeField] private Color cookingSoupColor = Color.yellow;
    [SerializeField] private Color cookedSoupColor = Color.green;

    private void Awake()
    {
        UpdateVisual(PotState.Idle);
    }

    public void UpdateVisual(PotState state)
    {
        if (potRenderer != null)
        {
            potRenderer.material.color = idlePotColor;
        }

        switch (state)
        {
            case PotState.Idle:
                SetSoupVisible(false);
                break;

            case PotState.Cooking:
                SetSoupVisible(true);
                SetSoupColor(cookingSoupColor);
                break;

            case PotState.Cooked:
                SetSoupVisible(true);
                SetSoupColor(cookedSoupColor);
                break;
        }
    }

    private void SetSoupVisible(bool visible)
    {
        if (soupVisual != null)
        {
            soupVisual.SetActive(visible);
        }
    }

    private void SetSoupColor(Color color)
    {
        if (soupRenderer != null)
        {
            soupRenderer.material.color = color;
        }
    }
}