using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Server-side data collection manager responsible for:
/// - Multi-user VR pose recording
/// - Gameplay event logging
/// - Player performance analytics
/// </summary>

public class HostDataManager : MonoBehaviour
{
    public static HostDataManager Instance { get; private set; }

    [Header("Wide Pose Recording")]
    public float recordInterval = 1f / 60f;
    public int maxClients = 4;
    public float flushInterval = 1f;

    private StreamWriter poseWriter;
    private StreamWriter eventWriter;

    private string poseFilePath;
    private string eventFilePath;
    private string sessionId;
    private bool isRecording;

    private float recordTimer;
    private float flushTimer;

    private readonly Dictionary<ulong, VRPoseSample> latestSamples = new Dictionary<ulong, VRPoseSample>();

    private readonly Dictionary<ulong, PlayerAnalyticsData>
    playerStats
    = new Dictionary<ulong, PlayerAnalyticsData>();

    private PlayerAnalyticsData GetPlayerStats(ulong clientId)

    {
        if (!playerStats.ContainsKey(clientId))
        {
            playerStats[clientId] =
                new PlayerAnalyticsData()
                {
                    clientId = clientId,

                    sessionId = sessionId,

                    isHost =
                        clientId ==
                        NetworkManager.ServerClientId,

                    joinTime = Time.time
                };
        }

        return playerStats[clientId];
    }

    public void RecordPickup(ulong clientId)
    {
        GetPlayerStats(clientId).pickupCount++;
    }

    public void RecordChop(ulong clientId)
    {
        GetPlayerStats(clientId).chopCount++;
    }

    public void RecordCook(ulong clientId)
    {
        GetPlayerStats(clientId).cookCount++;
    }

    public void RecordServe(ulong clientId)
    {
        GetPlayerStats(clientId).serveCount++;
    }

    public void RecordCompletedOrder(ulong clientId)
    {
        GetPlayerStats(clientId).completedOrders++;
    }

    public void RecordFailedOrder(ulong clientId)
    {
        GetPlayerStats(clientId).failedOrders++;
    }

    public void RecordError(ulong clientId)
    {
        GetPlayerStats(clientId).errorCount++;
    }

    private struct VRPoseSample
    {
        public double sourceTimestamp;

        public Vector3 headPos;
        public Quaternion headRot;

        public Vector3 leftPos;
        public Quaternion leftRot;

        public Vector3 rightPos;
        public Quaternion rightRot;

        public bool hasData;
    }

    private void Awake()
    {
        Instance = this;
    }

    private void OnEnable()
    {
        TryRegisterNetworkEvents();
    }

    private void Start()
    {
        TryRegisterNetworkEvents();

        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
        {
            StartRecording();
        }
    }

    private void Update()
    {
        if (!isRecording || poseWriter == null)
        {
            return;
        }

        recordTimer += Time.deltaTime;
        flushTimer += Time.deltaTime;

        while (recordTimer >= recordInterval)
        {
            recordTimer -= recordInterval;
            WriteWidePoseRow();
        }

        if (flushTimer >= flushInterval)
        {
            flushTimer = 0f;
            poseWriter.Flush();
            eventWriter?.Flush();
        }
    }

    private void OnDisable()
    {
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnServerStarted -= StartRecording;
        }
    }

    private void TryRegisterNetworkEvents()
    {
        if (NetworkManager.Singleton == null)
        {
            return;
        }

        NetworkManager.Singleton.OnServerStarted -= StartRecording;
        NetworkManager.Singleton.OnServerStarted += StartRecording;
    }

    public void StartRecording()
    {
        if (isRecording)
        {
            return;
        }

        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
        {
            return;
        }

        sessionId = DateTime.Now.ToString("yyyyMMdd_HHmmss");

        string folder = Path.GetFullPath(
            Path.Combine(Application.dataPath, "../VR_Recordings")
        );

        Directory.CreateDirectory(folder);

        poseFilePath = Path.Combine(folder, $"VRData_Wide_{sessionId}.csv");
        eventFilePath = Path.Combine(folder, $"EventLog_{sessionId}.csv");

        poseWriter = new StreamWriter(poseFilePath, false, Encoding.UTF8);
        eventWriter = new StreamWriter(eventFilePath, false, Encoding.UTF8);

        poseWriter.WriteLine(BuildWidePoseHeader());

        eventWriter.WriteLine(
            "sessionId,serverTimestamp,clientId,isHost,eventType,objectName,eventDetail"
        );

        poseWriter.Flush();
        eventWriter.Flush();

        isRecording = true;

        Debug.Log($"[HostDataManager] Wide pose recording started: {poseFilePath}");
        Debug.Log($"[HostDataManager] Event recording started: {eventFilePath}");
    }

    public void ReceiveVRData(
        ulong clientId,
        double sourceTimestamp,
        Vector3 headPos,
        Quaternion headRot,
        Vector3 leftPos,
        Quaternion leftRot,
        Vector3 rightPos,
        Quaternion rightRot)
    {
        GetPlayerStats(clientId);
        latestSamples[clientId] = new VRPoseSample
        {
            sourceTimestamp = sourceTimestamp,

            headPos = headPos,
            headRot = headRot,

            leftPos = leftPos,
            leftRot = leftRot,

            rightPos = rightPos,
            rightRot = rightRot,

            hasData = true
        };
    }
    // Generates the column structure for wide-format pose recording.
    private string BuildWidePoseHeader()
    {
        StringBuilder sb = new StringBuilder();

        sb.Append("sessionId,serverTimestamp");

        for (int i = 0; i < maxClients; i++)
        {
            sb.Append($",client{i}_sourceTimestamp");
            sb.Append($",client{i}_hasData");

            AppendPoseHeader(sb, $"client{i}_head");
            AppendPoseHeader(sb, $"client{i}_leftHand");
            AppendPoseHeader(sb, $"client{i}_rightHand");
        }

        return sb.ToString();
    }

    private void AppendPoseHeader(StringBuilder sb, string prefix)
    {
        sb.Append($",{prefix}PosX,{prefix}PosY,{prefix}PosZ");
        sb.Append($",{prefix}RotX,{prefix}RotY,{prefix}RotZ,{prefix}RotW");
    }

    private void WriteWidePoseRow()
    {
        if (NetworkManager.Singleton == null)
        {
            return;
        }

        double serverTimestamp = NetworkManager.Singleton.ServerTime.Time;

        StringBuilder sb = new StringBuilder();

        sb.Append(sessionId);
        sb.Append(",");
        sb.Append(serverTimestamp);

        for (ulong clientId = 0; clientId < (ulong)maxClients; clientId++)
        {
            if (latestSamples.TryGetValue(clientId, out VRPoseSample sample) && sample.hasData)
            {
                sb.Append(",");
                sb.Append(sample.sourceTimestamp);
                sb.Append(",true");

                AppendPoseData(sb, sample.headPos, sample.headRot);
                AppendPoseData(sb, sample.leftPos, sample.leftRot);
                AppendPoseData(sb, sample.rightPos, sample.rightRot);
            }
            else
            {
                AppendEmptyClientData(sb);
            }
        }

        poseWriter.WriteLine(sb.ToString());
    }

    private void AppendPoseData(StringBuilder sb, Vector3 pos, Quaternion rot)
    {
        sb.Append($",{pos.x},{pos.y},{pos.z}");
        sb.Append($",{rot.x},{rot.y},{rot.z},{rot.w}");
    }

    // Preserves CSV structure when no pose data is available for a client.
    private void AppendEmptyClientData(StringBuilder sb)
    {
        sb.Append(",");      // sourceTimestamp
        sb.Append(",false"); // hasData

        int emptyPoseValueCount = 3 * 7;

        for (int i = 0; i < emptyPoseValueCount; i++)
        {
            sb.Append(",");
        }
    }

    /// <summary>
    /// Records gameplay interactions independently from pose data
    /// to support behavioural analysis.
    /// </summary>
    public void WriteEvent(
        ulong clientId,
        double serverTimestamp,
        string eventType,
        string objectName,
        string eventDetail = "")
    {
        if (!isRecording || eventWriter == null)
        {
            return;
        }

        bool isHost = clientId == NetworkManager.ServerClientId;

        eventWriter.WriteLine(
            $"{sessionId},{serverTimestamp},{clientId},{isHost}," +
            $"{EscapeCsv(eventType)},{EscapeCsv(objectName)},{EscapeCsv(eventDetail)}"
        );

        eventWriter.Flush();

        Debug.Log($"[EventLog] {clientId} | {eventType} | {objectName} | {eventDetail}");
    }

    private string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        if (value.Contains(",") || value.Contains("\"") || value.Contains("\n"))
        {
            value = value.Replace("\"", "\"\"");
            return $"\"{value}\"";
        }

        return value;
    }

    public void StopRecording()
    {
        if (!isRecording)
        {
            return;
        }

        poseWriter?.Flush();
        poseWriter?.Close();
        poseWriter = null;

        eventWriter?.Flush();
        eventWriter?.Close();
        eventWriter = null;
        ExportPlayerStatsCSV();
        isRecording = false;

        Debug.Log($"[HostDataManager] Wide pose saved: {poseFilePath}");
        Debug.Log($"[HostDataManager] Event saved: {eventFilePath}");
    }

    /// <summary>
    /// Exports aggregated player performance metrics
    /// collected during the session.
    /// </summary>
    private void ExportPlayerStatsCSV()
    {
        foreach (var p in playerStats.Values)
        {
            p.totalPlayTime =
                Time.time - p.joinTime;
        }

        string statsPath =
            Path.Combine(
                Path.GetDirectoryName(eventFilePath),
                $"PlayerStats_{sessionId}.csv"
            );

        using (StreamWriter writer =
            new StreamWriter(statsPath, false, Encoding.UTF8))
        {
            writer.WriteLine(
                "SessionID," +
                "ClientID," +
                "IsHost," +
                "PickupCount," +
                "ChopCount," +
                "CookCount," +
                "ServeCount," +
                "ErrorCount," +
                "CompletedOrders," +
                "FailedOrders," +
                "TotalPlayTime"
            );

            foreach (var kvp in playerStats)
            {
                PlayerAnalyticsData p = kvp.Value;

                writer.WriteLine(
                    $"{sessionId}," +
                    $"{p.clientId}," +
                    $"{p.isHost}," +
                    $"{p.pickupCount}," +
                    $"{p.chopCount}," +
                    $"{p.cookCount}," +
                    $"{p.serveCount}," +
                    $"{p.errorCount}," +
                    $"{p.completedOrders}," +
                    $"{p.failedOrders}," +
                    $"{p.totalPlayTime}"
                );
            }
        }

        Debug.Log($"PlayerStats saved: {statsPath}");
    }

    // Ensures all pending data is written before application shutdown.
    private void OnApplicationQuit()
    {
        StopRecording();
    }

    // Fallback cleanup in case the manager is destroyed unexpectedly.
    private void OnDestroy()
    {
        StopRecording();
    }
}

