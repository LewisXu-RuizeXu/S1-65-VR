using UnityEngine;

public class Plate : MonoBehaviour
{
    public Transform foodPoint;

    private void Awake()
    {
        if (foodPoint == null)
        {
            Transform point = transform.Find("FoodPoint");
            if (point != null)
            {
                foodPoint = point;
            }
        }
    }

    public Transform GetFoodPoint()
    {
        return foodPoint != null ? foodPoint : transform;
    }
}
