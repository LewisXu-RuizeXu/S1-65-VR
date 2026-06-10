using System.Text;
using System;
using System.IO;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Provides centralized development logging utilities for debugging gameplay,
/// networking, object state changes, and interaction flow. Supports structured
/// console output, detailed object inspection, and optional log file generation
/// for troubleshooting and runtime analysis.
/// </summary>
public static class DevFlowLog
{
    public static bool Enabled = true;
    public static bool WriteToFile = true;

    private static int sequence = 0;
    private static bool hasPrintedLogPath = false;
    private static bool fileWriteFailed = false;
    private static readonly string logFilePath = Path.Combine(
        Application.dataPath,
        "Scripts",
        "Debug",
        "Logs",
        $"dev-flow-{DateTime.Now:yyyyMMdd-HHmmss}.log");

    public static string LogFilePath => logFilePath;

    public static void Log(
        string category,
        string node,
        GameObject target,
        string detail = null,
        string lockState = null,
        string extra = null)
    {
        if (!Enabled)
        {
            return;
        }

        sequence++;

        StringBuilder builder = new StringBuilder();
        builder.AppendLine($"[DEV_FLOW][{category}][{node}] seq={sequence} frame={Time.frameCount} time={Time.time:F3}");

        if (!string.IsNullOrEmpty(detail))
        {
            builder.AppendLine($"  Detail: {detail}");
        }

        if (!string.IsNullOrEmpty(lockState))
        {
            builder.AppendLine($"  Lock: {lockState}");
        }

        AppendObjectInfo(builder, target);

        if (!string.IsNullOrEmpty(extra))
        {
            builder.AppendLine($"  Extra: {extra}");
        }

        string message = builder.ToString();

        Debug.Log(message);
        WriteMessageToFile(message);
    }

    public static string FormatClientId(ulong clientId)
    {
        return clientId == ulong.MaxValue ? "None" : clientId.ToString();
    }

    private static void AppendObjectInfo(StringBuilder builder, GameObject target)
    {
        if (target == null)
        {
            builder.AppendLine("  Object: null");
            return;
        }

        builder.AppendLine(
            $"  Object: name='{target.name}' instance={target.GetInstanceID()} tag='{target.tag}' active={target.activeInHierarchy} layer={LayerMask.LayerToName(target.layer)}({target.layer})");
        builder.AppendLine($"  Transform: position={target.transform.position.ToString("F3")} path='{GetHierarchyPath(target.transform)}'");

        NetworkObject networkObject = target.GetComponent<NetworkObject>();
        if (networkObject != null)
        {
            string netId = networkObject.IsSpawned ? networkObject.NetworkObjectId.ToString() : "not-spawned";
            string owner = networkObject.IsSpawned ? networkObject.OwnerClientId.ToString() : "none";
            builder.AppendLine($"  Network: spawned={networkObject.IsSpawned} netId={netId} owner={owner}");
        }
        else
        {
            builder.AppendLine("  Network: NetworkObject=null");
        }

        XRGrabInteractable grabInteractable = target.GetComponent<XRGrabInteractable>();
        if (grabInteractable != null)
        {
            builder.AppendLine(
                $"  Grab: enabled={grabInteractable.enabled} selected={grabInteractable.isSelected} movementType={grabInteractable.movementType} colliders={grabInteractable.colliders.Count}");
        }
        else
        {
            builder.AppendLine("  Grab: XRGrabInteractable=null");
        }

        Rigidbody rb = target.GetComponent<Rigidbody>();
        if (rb != null)
        {
            builder.AppendLine(
                $"  Rigidbody: kinematic={rb.isKinematic} gravity={rb.useGravity} velocity={rb.linearVelocity.ToString("F3")} angularVelocity={rb.angularVelocity.ToString("F3")}");
        }
        else
        {
            builder.AppendLine("  Rigidbody: null");
        }
    }

    private static string GetHierarchyPath(Transform transform)
    {
        if (transform == null)
        {
            return "null";
        }

        StringBuilder builder = new StringBuilder(transform.name);
        Transform current = transform.parent;

        while (current != null)
        {
            builder.Insert(0, current.name + "/");
            current = current.parent;
        }

        return builder.ToString();
    }

    private static void WriteMessageToFile(string message)
    {
        if (!WriteToFile || fileWriteFailed)
        {
            return;
        }

        try
        {
            string directory = Path.GetDirectoryName(logFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (!hasPrintedLogPath)
            {
                hasPrintedLogPath = true;
                string header = $"[DEV_FLOW][LOG_FILE] path={logFilePath}";
                Debug.Log(header);
                File.AppendAllText(logFilePath, header + Environment.NewLine);
            }

            File.AppendAllText(logFilePath, message + Environment.NewLine);
        }
        catch (Exception exception)
        {
            fileWriteFailed = true;
            Debug.LogWarning($"[DEV_FLOW][LOG_FILE_WRITE_FAILED] path={logFilePath}, error={exception.Message}");
        }
    }
}
