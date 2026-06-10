using System.Text;
using TMPro;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Manages the network-synchronized recipe board UI, including recipe display,
/// shared timer control, countdown synchronization, and round state updates
/// across all connected clients.
/// </summary>
public class RecipeBoardNetworkUI : NetworkBehaviour
{
    [Header("UI Reference")]
    [SerializeField] private TMP_Text recipeText;

    public TMP_Text RecipeText => recipeText;

    [Header("Recipe Data")]
    [SerializeField] private RecipeMenuData currentRecipe;

    private NetworkVariable<bool> timerRunning = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    private NetworkVariable<double> serverEndTime = new NetworkVariable<double>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public bool IsTimerRunning => timerRunning.Value;
    public bool IsRoundFinished => GetTimeLeft() <= 0f;

    public override void OnNetworkSpawn()
    {
        timerRunning.OnValueChanged += OnTimerStateChanged;
        serverEndTime.OnValueChanged += OnTimerTimeChanged;

        RefreshUI();
    }

    public override void OnNetworkDespawn()
    {
        timerRunning.OnValueChanged -= OnTimerStateChanged;
        serverEndTime.OnValueChanged -= OnTimerTimeChanged;
    }

    private void Update()
    {
        if (!IsSpawned) return;

        RefreshUI();

        if (IsServer && timerRunning.Value && GetTimeLeft() <= 0)
        {
            StopTimerServerSide();
            Debug.Log("Recipe timer finished.");
        }
    }

    public void RequestStartTimer()
    {
        if (!CanUseNetworkTimer())
        {
            return;
        }

        if (currentRecipe == null)
        {
            Debug.LogWarning("No recipe assigned.");
            return;
        }

        if (IsServer)
        {
            StartTimerServerSide();
        }
        else
        {
            RequestStartTimerServerRpc();
        }
    }

    public void RequestStopTimer()
    {
        if (!CanUseNetworkTimer())
        {
            return;
        }

        if (IsServer)
        {
            StopTimerServerSide();
        }
        else
        {
            RequestStopTimerServerRpc();
        }
    }

    [ServerRpc(RequireOwnership = false)]
    private void RequestStartTimerServerRpc()
    {
        StartTimerServerSide();
    }

    [ServerRpc(RequireOwnership = false)]
    private void RequestStopTimerServerRpc()
    {
        StopTimerServerSide();
    }

    private void StartTimerServerSide()
    {
        if (currentRecipe == null || NetworkManager.Singleton == null) return;

        double now = NetworkManager.Singleton.ServerTime.Time;

        serverEndTime.Value = now + currentRecipe.orderTimeLimit;
        timerRunning.Value = true;
    }

    private void StopTimerServerSide()
    {
        if (NetworkManager.Singleton == null) return;

        timerRunning.Value = false;
        serverEndTime.Value = NetworkManager.Singleton.ServerTime.Time;
    }

    private float GetTimeLeft()
    {
        if (!timerRunning.Value) return 0f;
        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening) return 0f;

        double now = NetworkManager.Singleton.ServerTime.Time;
        return Mathf.Max(0f, (float)(serverEndTime.Value - now));
    }

    private bool CanUseNetworkTimer()
    {
        return IsSpawned &&
               NetworkManager.Singleton != null &&
               NetworkManager.Singleton.IsListening;
    }

    private void RefreshUI()
    {
        if (recipeText == null) return;

        if (currentRecipe == null)
        {
            recipeText.text = "NO RECIPE";
            return;
        }

        StringBuilder builder = new StringBuilder();

        builder.AppendLine(currentRecipe.recipeName.ToUpper());
        builder.AppendLine();

        if (currentRecipe.ingredients != null && currentRecipe.ingredients.Count > 0)
        {
            foreach (IngredientEntry ingredient in currentRecipe.ingredients)
            {
                builder.Append(ingredient.ingredientName);
                builder.Append(" x");
                builder.Append(ingredient.ingredientCount);

                if (ingredient.needsChop && ingredient.needsCook)
                    builder.Append(" (Chop, Cook)");
                else if (ingredient.needsChop)
                    builder.Append(" (Chop)");
                else if (ingredient.needsCook)
                    builder.Append(" (Cook)");

                builder.AppendLine();
            }
        }
        else
        {
            builder.AppendLine("No ingredients");
        }

        builder.AppendLine();

        if (timerRunning.Value)
        {
            builder.Append("Time Left: ");
            builder.Append(Mathf.CeilToInt(GetTimeLeft()));
            builder.Append("s");
        }
        else
        {
            builder.Append("Timer Ready");
        }

        recipeText.text = builder.ToString();
    }

    private void OnTimerStateChanged(bool oldValue, bool newValue)
    {
        RefreshUI();
    }

    private void OnTimerTimeChanged(double oldValue, double newValue)
    {
        RefreshUI();
    }
}
