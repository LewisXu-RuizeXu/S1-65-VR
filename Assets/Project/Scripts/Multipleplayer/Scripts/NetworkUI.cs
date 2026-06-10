using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using System.Net;
using System.Net.Sockets;

/// <summary>
/// Simple in-game networking interface used to start
/// host or client sessions and configure connection settings.
///
/// Provides basic connection management for Netcode for
/// GameObjects, including IP address, port selection,
/// and application shutdown handling.
/// </summary>
public class NetworkUI : MonoBehaviour
{
    private string ipAddress = "127.0.0.1";
    private string portText = "7788";
    private ushort port = 7788;
    private string connectionStatus = "";

    private void Update()
    {
        // Press ESC to exit
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            ExitApplication();
        }
    }

    private void ExitApplication()
    {
        Debug.Log("Exiting application...");

        if (NetworkManager.Singleton != null && (NetworkManager.Singleton.IsClient || NetworkManager.Singleton.IsServer))
        {
            NetworkManager.Singleton.Shutdown();
            Debug.Log("Network shutdown complete");
        }

#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
    }

    private void OnGUI()
    {
        GUILayout.BeginArea(new Rect(10, 10, 500, 400));

        GUILayout.Label("=== Netcode Connection ===", GUI.skin.box);

        if (NetworkManager.Singleton == null)
        {
            GUILayout.Label("Error: NetworkManager not found!", GUI.skin.box);
            GUILayout.EndArea();
            return;
        }

        if (!NetworkManager.Singleton.IsClient && !NetworkManager.Singleton.IsServer)
        {
            GUILayout.Label("Server IP Address:", GUI.skin.label);
            ipAddress = GUILayout.TextField(ipAddress, 30);

            GUILayout.Label("Port:", GUI.skin.label);
            portText = GUILayout.TextField(portText, 5);

            if (GUILayout.Button("Start Host", GUILayout.Height(40)))
            {
                try
                {
                    if (!TryReadPort())
                    {
                        return;
                    }

                    if (!ApplyHostConnectionData())
                    {
                        return;
                    }

                    if (!NetworkManager.Singleton.StartHost())
                    {
                        connectionStatus = $"Host failed to start. Port {port} may already be in use.";
                        Debug.LogError(connectionStatus);
                        NetworkManager.Singleton.Shutdown();
                        return;
                    }

                    connectionStatus = "Host started at " + ipAddress + ":" + port;
                    Debug.Log(connectionStatus);
                }
                catch (System.Exception e)
                {
                    connectionStatus = "Host error: " + e.Message;
                    Debug.LogError(connectionStatus);
                }
            }

            if (GUILayout.Button("Start Client", GUILayout.Height(40)))
            {
                try
                {
                    Debug.Log("Start Client button clicked");

                    if (!TryReadPort())
                    {
                        return;
                    }

                    string targetAddress = ipAddress.Trim();
                    if (string.IsNullOrEmpty(targetAddress))
                    {
                        connectionStatus = "Error: Please enter a server IP address!";
                        Debug.LogWarning(connectionStatus);
                        return;
                    }

                    var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
                    if (transport == null)
                    {
                        connectionStatus = "Error: UnityTransport not found on NetworkManager!";
                        Debug.LogError(connectionStatus);
                        return;
                    }

                    Debug.Log($"Setting connection data to {targetAddress}:{port}");
                    transport.SetConnectionData(targetAddress, port);

                    Debug.Log("Calling StartClient()");
                    if (!NetworkManager.Singleton.StartClient())
                    {
                        connectionStatus = "Client failed to start.";
                        Debug.LogError(connectionStatus);
                        return;
                    }

                    connectionStatus = "Connecting to " + targetAddress + ":" + port;
                    Debug.Log(connectionStatus);
                }
                catch (System.Exception e)
                {
                    connectionStatus = "Client error: " + e.Message;
                    Debug.LogError(connectionStatus);
                    Debug.LogException(e);
                }
            }
        }
        else
        {
            string mode = NetworkManager.Singleton.IsHost ? "Host" : "Client";
            GUILayout.Label($"Mode: {mode}", GUI.skin.box);
            GUILayout.Label($"Connected Clients: {NetworkManager.Singleton.ConnectedClients.Count}", GUI.skin.label);
        }

        GUILayout.Label(connectionStatus, GUI.skin.label);

        GUILayout.Space(20);
        if (GUILayout.Button("Exit (ESC)", GUILayout.Height(40)))
        {
            ExitApplication();
        }

        GUILayout.EndArea();
    }

    private bool TryReadPort()
    {
        if (!ushort.TryParse(portText, out port) || port == 0)
        {
            connectionStatus = "Error: Port must be a number from 1 to 65535.";
            Debug.LogWarning(connectionStatus);
            return false;
        }

        return true;
    }

    private bool ApplyHostConnectionData()
    {
        if (NetworkManager.Singleton == null)
        {
            return false;
        }

        if (!TryReadPort())
        {
            return false;
        }

        var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
        if (transport == null)
        {
            connectionStatus = "Error: UnityTransport not found on NetworkManager!";
            Debug.LogError(connectionStatus);
            return false;
        }

        string hostAddress = ipAddress.Trim();
        if (string.IsNullOrEmpty(hostAddress))
        {
            connectionStatus = "Error: Please enter this host's LAN IP address.";
            Debug.LogWarning(connectionStatus);
            return false;
        }

        if (!IsUdpPortAvailable(port))
        {
            connectionStatus = $"Host failed: UDP port {port} is already in use.";
            Debug.LogError(connectionStatus);
            return false;
        }

        ipAddress = hostAddress;
        transport.SetConnectionData(hostAddress, port, "0.0.0.0");
        return true;
    }

    private bool IsUdpPortAvailable(ushort portToCheck)
    {
        try
        {
            using (UdpClient udpClient = new UdpClient(AddressFamily.InterNetwork))
            {
                udpClient.ExclusiveAddressUse = true;
                udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, portToCheck));
                return true;
            }
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
