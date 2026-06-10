using System;

[Serializable]
public class PlayerAnalyticsData
{
    // Player Info
    public ulong clientId;
    public bool isHost;
    public string sessionId;

    // Action Metrics
    public int pickupCount;
    public int chopCount;
    public int cookCount;
    public int serveCount;
    public int errorCount;

    // Order Metrics
    public int completedOrders;
    public int failedOrders;

    // Session Metrics
    public float joinTime;
    public float totalPlayTime;
}