using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Automatically loads the multiplayer room scene
/// once the host/server becomes available.
/// </summary>
public class NetworkRoomSceneLoader : MonoBehaviour
{
    [SerializeField] private string roomSceneName = "multiple_scene_kitchen";

    private bool sceneLoadRequested;

    private void OnEnable()
    {
        RegisterNetworkEvents();
    }

    private void Start()
    {
        RegisterNetworkEvents();
        TryLoadRoomScene();
    }

    private void OnDisable()
    {
        if (NetworkManager.Singleton == null)
        {
            return;
        }

        NetworkManager.Singleton.OnServerStarted -= TryLoadRoomScene;
    }

    private void RegisterNetworkEvents()
    {
        if (NetworkManager.Singleton == null)
        {
            return;
        }

        NetworkManager.Singleton.OnServerStarted -= TryLoadRoomScene;
        NetworkManager.Singleton.OnServerStarted += TryLoadRoomScene;
    }

    private void TryLoadRoomScene()
    {
        if (sceneLoadRequested ||
            NetworkManager.Singleton == null ||
            !NetworkManager.Singleton.IsServer ||
            string.IsNullOrEmpty(roomSceneName))
        {
            return;
        }

        if (SceneManager.GetActiveScene().name == roomSceneName)
        {
            return;
        }

        if (NetworkManager.Singleton.SceneManager == null)
        {
            Debug.LogError("[NetworkRoomSceneLoader] Network scene management is not available.");
            return;
        }

        sceneLoadRequested = true;
        NetworkManager.Singleton.SceneManager.LoadScene(roomSceneName, LoadSceneMode.Single);
    }
}
