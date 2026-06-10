using System;
using System.Collections;
using UnityEngine;
using UnityEngine.XR;
using Unity.Netcode;
using Unity.Collections;

/// <summary>
/// Handles LAN voice chat communication, including microphone capture,
/// push-to-talk input, voice packet transmission, reception,
/// playback, and network message synchronization.
/// </summary>
public class LanVoiceChatManager : MonoBehaviour
{
    private const string VoiceToServer = "VOICE_TO_SERVER";
    private const string VoiceToClient = "VOICE_TO_CLIENT";

    [Header("Voice Settings")]
    public KeyCode pushToTalkKey = KeyCode.M;
    public XRNode controllerHand = XRNode.LeftHand;
    public int sampleRate = 16000;
    public int packetSamples = 1024;

    [Header("Microphone")]
    public bool useDefaultSystemMic = true;
    public string preferredMicNameContains = "";

    [Header("Debug")]
    public bool enableDebugLogs = true;
    public bool logInputLevel = true;
    public bool localLoopbackTest = false; // turn on to hear yourself for mic test
    public int maxIncomingBytes = 8192;

    private AudioClip micClip;
    private string micDevice;
    private int lastMicPosition;
    private AudioSource speaker;

    private bool messagesRegistered = false;
    private bool lastPushToTalkState = false;
    private float nextLevelLogTime = 0f;
    private float nextNetworkWarningTime = 0f;

    private void Start()
    {
        speaker = gameObject.AddComponent<AudioSource>();
        speaker.playOnAwake = false;
        speaker.loop = false;
        speaker.spatialBlend = 0f;
        speaker.volume = 1f;

        StartCoroutine(StartMicrophoneRoutine());
    }

    private void Update()
    {
        bool pushToTalk = IsPushToTalkPressed();

        if (pushToTalk != lastPushToTalkState)
        {
            Log(pushToTalk ? "Push-to-talk pressed." : "Push-to-talk released.");
            lastPushToTalkState = pushToTalk;
        }

        bool networkReady =
            NetworkManager.Singleton != null &&
            NetworkManager.Singleton.IsListening &&
            NetworkManager.Singleton.CustomMessagingManager != null;

        if (networkReady)
        {
            RegisterMessagesIfNeeded();
        }
        else
        {
            if (Time.time > nextNetworkWarningTime)
            {
                Log("Network not ready. Start Host/Client first.");
                nextNetworkWarningTime = Time.time + 3f;
            }
        }

        if (!pushToTalk)
        {
            if (micClip != null)
                lastMicPosition = Microphone.GetPosition(micDevice);

            return;
        }

        if (micClip == null)
        {
            LogWarning("Cannot send voice: microphone is not started.");
            return;
        }

        if (TryGetMicrophonePacket(out byte[] pcmData, out float rms))
        {
            if (logInputLevel && Time.time > nextLevelLogTime)
            {
                Log("Mic input RMS level: " + rms.ToString("F4"));

                if (rms < 0.001f)
                    LogWarning("Mic level is very low. Wrong mic or permission issue possible.");

                nextLevelLogTime = Time.time + 0.5f;
            }

            if (localLoopbackTest)
            {
                Log("Local loopback: playing own mic packet.");
                PlayVoice(pcmData);
            }

            if (!networkReady)
                return;

            ulong senderId = NetworkManager.Singleton.LocalClientId;

            if (NetworkManager.Singleton.IsServer)
            {
                Log("Host sending voice to clients. Bytes: " + pcmData.Length);
                SendVoiceToClients(senderId, pcmData);
            }
            else
            {
                Log("Client sending voice to server. Bytes: " + pcmData.Length);
                SendVoiceToServer(pcmData);
            }
        }
    }

    private bool IsPushToTalkPressed()
    {
        bool keyboardPressed = Input.GetKey(pushToTalkKey);

        bool gripPressed = false;
        InputDevice hand = InputDevices.GetDeviceAtXRNode(controllerHand);

        if (hand.isValid)
        {
            if (hand.TryGetFeatureValue(CommonUsages.gripButton, out bool pressed))
                gripPressed = pressed;
        }

        // Important: keyboard fallback still works even if XR device exists
        return keyboardPressed || gripPressed;
    }

    private void RegisterMessagesIfNeeded()
    {
        if (messagesRegistered) return;

        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
            VoiceToServer,
            OnVoiceToServer
        );

        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
            VoiceToClient,
            OnVoiceToClient
        );

        messagesRegistered = true;
        Log("Voice message handlers registered.");
    }

    private IEnumerator StartMicrophoneRoutine()
    {
        Log("Checking microphones...");

        if (Microphone.devices.Length == 0)
        {
            LogWarning("No microphone found.");
            yield break;
        }

        foreach (string device in Microphone.devices)
            Log("Available microphone: " + device);

        if (useDefaultSystemMic)
        {
            micDevice = null;
            Log("Using default system microphone.");
        }
        else
        {
            micDevice = Microphone.devices[0];

            if (!string.IsNullOrWhiteSpace(preferredMicNameContains))
            {
                foreach (string device in Microphone.devices)
                {
                    if (device.ToLower().Contains(preferredMicNameContains.ToLower()))
                    {
                        micDevice = device;
                        break;
                    }
                }
            }

            Log("Selected microphone: " + micDevice);
        }

        micClip = Microphone.Start(micDevice, true, 1, sampleRate);

        float timeout = Time.time + 2f;

        while (Microphone.GetPosition(micDevice) <= 0 && Time.time < timeout)
            yield return null;

        int pos = Microphone.GetPosition(micDevice);

        if (pos <= 0)
        {
            LogWarning("Microphone did not start properly. Check Windows mic permission.");
            yield break;
        }

        lastMicPosition = pos;
        Log("Microphone started successfully. Position: " + pos);
    }

    private bool TryGetMicrophonePacket(out byte[] pcmData, out float rms)
    {
        pcmData = null;
        rms = 0f;

        int currentPosition = Microphone.GetPosition(micDevice);

        if (currentPosition < 0 || currentPosition == lastMicPosition)
            return false;

        int samplesAvailable = currentPosition - lastMicPosition;

        if (samplesAvailable < 0)
            samplesAvailable += micClip.samples;

        if (samplesAvailable < packetSamples)
            return false;

        float[] samples = new float[packetSamples];

        if (lastMicPosition + packetSamples <= micClip.samples)
        {
            micClip.GetData(samples, lastMicPosition);
        }
        else
        {
            int firstPart = micClip.samples - lastMicPosition;
            int secondPart = packetSamples - firstPart;

            float[] temp1 = new float[firstPart];
            float[] temp2 = new float[secondPart];

            micClip.GetData(temp1, lastMicPosition);
            micClip.GetData(temp2, 0);

            temp1.CopyTo(samples, 0);
            temp2.CopyTo(samples, firstPart);
        }

        lastMicPosition = (lastMicPosition + packetSamples) % micClip.samples;

        float sum = 0f;
        for (int i = 0; i < samples.Length; i++)
            sum += samples[i] * samples[i];

        rms = Mathf.Sqrt(sum / samples.Length);

        pcmData = FloatToPCM16(samples);
        return true;
    }

    private void SendVoiceToServer(byte[] pcmData)
    {
        try
        {
            using (FastBufferWriter writer = new FastBufferWriter(
                sizeof(int) + pcmData.Length + 16,
                Allocator.Temp))
            {
                writer.WriteValueSafe(pcmData.Length);
                writer.WriteBytesSafe(pcmData, pcmData.Length);

                NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
                    VoiceToServer,
                    NetworkManager.ServerClientId,
                    writer,
                    NetworkDelivery.UnreliableSequenced
                );
            }
        }
        catch (Exception e)
        {
            LogWarning("Failed to send voice to server: " + e.Message);
        }
    }

    private void SendVoiceToClients(ulong senderId, byte[] pcmData)
    {
        foreach (ulong clientId in NetworkManager.Singleton.ConnectedClientsIds)
        {
            if (clientId == senderId)
                continue;

            try
            {
                using (FastBufferWriter writer = new FastBufferWriter(
                    sizeof(ulong) + sizeof(int) + pcmData.Length + 16,
                    Allocator.Temp))
                {
                    writer.WriteValueSafe(senderId);
                    writer.WriteValueSafe(pcmData.Length);
                    writer.WriteBytesSafe(pcmData, pcmData.Length);

                    NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
                        VoiceToClient,
                        clientId,
                        writer,
                        NetworkDelivery.UnreliableSequenced
                    );
                }

                Log("Voice sent to client: " + clientId);
            }
            catch (Exception e)
            {
                LogWarning("Failed to send voice to client " + clientId + ": " + e.Message);
            }
        }
    }

    private void OnVoiceToServer(ulong senderClientId, FastBufferReader reader)
    {
        if (!NetworkManager.Singleton.IsServer)
            return;

        try
        {
            reader.ReadValueSafe(out int length);

            if (length <= 0 || length > maxIncomingBytes)
            {
                LogWarning("Invalid server voice packet length: " + length);
                return;
            }

            byte[] pcmData = new byte[length];
            reader.ReadBytesSafe(ref pcmData, length);

            Log("Server received voice from client: " + senderClientId);

            if (senderClientId != NetworkManager.Singleton.LocalClientId)
                PlayVoice(pcmData);

            SendVoiceToClients(senderClientId, pcmData);
        }
        catch (Exception e)
        {
            LogWarning("Failed to read voice on server: " + e.Message);
        }
    }

    private void OnVoiceToClient(ulong senderClientId, FastBufferReader reader)
    {
        try
        {
            reader.ReadValueSafe(out ulong originalSpeakerId);
            reader.ReadValueSafe(out int length);

            if (length <= 0 || length > maxIncomingBytes)
            {
                LogWarning("Invalid client voice packet length: " + length);
                return;
            }

            byte[] pcmData = new byte[length];
            reader.ReadBytesSafe(ref pcmData, length);

            if (originalSpeakerId == NetworkManager.Singleton.LocalClientId)
                return;

            Log("Client received voice from player: " + originalSpeakerId);
            PlayVoice(pcmData);
        }
        catch (Exception e)
        {
            LogWarning("Failed to read voice on client: " + e.Message);
        }
    }

    private void PlayVoice(byte[] pcmData)
    {
        if (pcmData == null || pcmData.Length == 0)
        {
            LogWarning("Cannot play empty voice packet.");
            return;
        }

        float[] samples = PCM16ToFloat(pcmData);

        AudioClip clip = AudioClip.Create(
            "RemoteVoice",
            samples.Length,
            1,
            sampleRate,
            false
        );

        clip.SetData(samples, 0);
        speaker.PlayOneShot(clip);

        Log("Playing received voice. Samples: " + samples.Length);
    }

    private byte[] FloatToPCM16(float[] samples)
    {
        byte[] data = new byte[samples.Length * 2];

        for (int i = 0; i < samples.Length; i++)
        {
            short value = (short)Mathf.Clamp(
                samples[i] * short.MaxValue,
                short.MinValue,
                short.MaxValue
            );

            data[i * 2] = (byte)(value & 0xff);
            data[i * 2 + 1] = (byte)((value >> 8) & 0xff);
        }

        return data;
    }

    private float[] PCM16ToFloat(byte[] data)
    {
        int sampleCount = data.Length / 2;
        float[] samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            short value = (short)(data[i * 2] | (data[i * 2 + 1] << 8));
            samples[i] = value / 32768f;
        }

        return samples;
    }

    private void OnDestroy()
    {
        if (micClip != null)
            Microphone.End(micDevice);

        if (NetworkManager.Singleton != null &&
            NetworkManager.Singleton.CustomMessagingManager != null &&
            messagesRegistered)
        {
            NetworkManager.Singleton.CustomMessagingManager.UnregisterNamedMessageHandler(VoiceToServer);
            NetworkManager.Singleton.CustomMessagingManager.UnregisterNamedMessageHandler(VoiceToClient);
        }
    }

    private void Log(string message)
    {
        if (enableDebugLogs)
            Debug.Log("[LanVoiceChat] " + message);
    }

    private void LogWarning(string message)
    {
        Debug.LogWarning("[LanVoiceChat] " + message);
    }
}