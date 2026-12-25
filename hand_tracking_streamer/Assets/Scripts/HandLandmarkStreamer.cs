using UnityEngine;
using Oculus.Interaction.Input;
using System.Text;
using System;
using System.Diagnostics;

public class HandLandmarkStreamer : MonoBehaviour
{
    public enum HandSide { Left, Right }

    [Header("Configuration")]
    [Tooltip("Which hand data to track and stream")]
    [SerializeField] private HandSide _handSide;
    
    [Header("Logging")]
    [SerializeField] private bool _logToHUD = true;
    
    [Tooltip("The Log Source name to push text to (e.g., 'Right' to see everything on the right hand panel)")]
    [SerializeField] private string _hudLogSource = "Right"; // Default to Right as requested
    
    [SerializeField] private float _frequency = 0.01f; // 100Hz

    private IHand _hand;
    private float _timer;

    // Public Accessors
    public IHand Hand => _hand; 
    public HandSide Side => _handSide;
    
    // Optimization: Cache StringBuilders
    private StringBuilder _sbPacket = new StringBuilder(2048);
    private StringBuilder _sbLog = new StringBuilder(2048);

    // Capture timing and sequence are scoped to this hand.
    private uint _frameId = 0;
    private static readonly double _ticksToNs = 1_000_000_000.0 / Stopwatch.Frequency;
    
    // Indices for the 21 standard landmarks (Sending)
    private readonly int[] _streamedJoints = {
        1, 2, 3, 4, 5,       // Wrist, Thumb
        7, 8, 9, 10,         // Index
        12, 13, 14, 15,      // Middle
        17, 18, 19, 20,      // Ring
        22, 23, 24, 25       // Pinky
    };

    // Indices for the HUD Display (Wrist + Tips only)
    private readonly int[] _displayJoints = { 
        5,  // Thumb Tip
        10, // Index Tip
        15, // Middle Tip
        20, // Ring Tip
        25  // Pinky Tip
    };

    private void Start()
    {
        _hand = GetComponent<IHand>();
        if (_hand == null)
        {
            LogHUD("Error: No IHand component found!");
            enabled = false;
            return;
        }
        _hand.WhenHandUpdated += OnHandUpdated;
    }

    private void OnDestroy()
    {
        if (_hand != null) _hand.WhenHandUpdated -= OnHandUpdated;
    }

    private bool Selected()
    {
        var app = AppManager.Instance;
        if (app == null || !app.isStreaming) return false;
        int mode = app.SelectedHandMode;
        return mode == 0 || (mode == 1 && _handSide == HandSide.Left) ||
            (mode == 2 && _handSide == HandSide.Right);
    }

    private readonly byte[] _lostPacket = new byte[BinaryTelemetry.HeaderBytes];
    private float _lastComplete;
    private float _nextLoss;
    private bool _tracked;

    private void Update()
    {
        // Some providers stop firing WhenHandUpdated when the hand disappears.
        if (!Selected())
        {
            _tracked = false;
            _lastComplete = Time.unscaledTime;
            _nextLoss = 0;
            return;
        }
        if (!AppManager.Instance.UseBinaryTelemetry && !AppManager.Instance.UseCsvLoss) return;
        if (Time.unscaledTime - _lastComplete >= 0.25f) ReportLost(GetMonotonicTimestampNs());
    }

    private void ReportLost(ulong timestamp)
    {
        if (!_tracked && Time.unscaledTime < _nextLoss) return;
        _tracked = false;
        _nextLoss = Time.unscaledTime + 0.25f;
        if (AppManager.Instance.UseCsvLoss)
        {
            SendData(CsvTelemetry.TrackingLost(_handSide == HandSide.Right, ++_frameId, timestamp));
            return;
        }
        BinaryTelemetry.WriteLost(_lostPacket, _handSide == HandSide.Right, ++_frameId, timestamp);
        SendData(_lostPacket);
    }

    private void OnHandUpdated()
    {
        if (!Selected()) return;
        _timer += Time.deltaTime;
        if (_timer >= _frequency)
        {
            _timer = 0f;
            ProcessHandData();
        }
    }

    private readonly byte[] _binaryPacket = new byte[BinaryTelemetry.HandBytes];
    private readonly Vector3[] _binaryJoints = new Vector3[BinaryTelemetry.JointCount];

    private void ProcessHandData()
    {
        ulong captureNs = GetMonotonicTimestampNs();
        bool binary = AppManager.Instance.UseBinaryTelemetry;
        bool reportLoss = binary || AppManager.Instance.UseCsvLoss;
        bool addDebugHeaderMeta = AppManager.Instance.ShowDebugInfo || AppManager.Instance.UseCsvLoss;
        bool display = _logToHUD && AppManager.Instance.ShowDebugInfo;
        if (!_hand.IsTrackedDataValid)
        {
            if (reportLoss) ReportLost(captureNs);
            return;
        }
        _sbPacket.Clear();
        if (display) _sbLog.Clear();
        uint frameId = !binary && addDebugHeaderMeta ? _frameId + 1 : 0;

        // --- 1. PROCESS WRIST ---
        bool hasWrist = _hand.GetRootPose(out Pose rootPose);
        if (reportLoss && !hasWrist) { ReportLost(captureNs); return; }
        if (hasWrist)
        {
            if (!binary)
            {
                // Prepare Network Packet
                if (addDebugHeaderMeta)
                {
                    AppendHeaderWithMeta(_sbPacket, "wrist", frameId, captureNs);
                    _sbPacket.Append(", ");
                }
                else
                {
                    _sbPacket.Append(_handSide).Append(" wrist:, ");
                }

                CsvTelemetry.AppendVector3(_sbPacket, rootPose.position);
                _sbPacket.Append(", ");
                CsvTelemetry.AppendQuaternion(_sbPacket, rootPose.rotation);
            }

            // Prepare HUD Log
            if (display)
            {
                _sbLog.AppendLine($"=== [{_handSide}] Wrist ==="); 
                _sbLog.AppendLine($"Pos: {rootPose.position.ToString("F3")}");
                // _sbLog.AppendLine($"Rot: {rootPose.rotation.eulerAngles.ToString("F0")}");
            }
        }

        // --- 2. PROCESS LANDMARKS ---
        if (_hand.GetJointPosesFromWrist(out ReadOnlyHandJointPoses joints))
        {
            if (reportLoss && joints.Count <= _streamedJoints[_streamedJoints.Length - 1])
            {
                ReportLost(captureNs);
                return;
            }
            if (binary)
            {
                // A partial sample must never reuse joints from the previous frame.
                for (int i = 0; i < _streamedJoints.Length; ++i)
                {
                    int index = _streamedJoints[i];
                    _binaryJoints[i] = joints[index].position;
                }
                BinaryTelemetry.WriteHand(_binaryPacket, _handSide == HandSide.Right,
                    ++_frameId, captureNs, rootPose, _binaryJoints, _hand.IsHighConfidence);
            }
            else
            {
                // Network Packet
                _sbPacket.Append("\n");
                if (addDebugHeaderMeta)
                {
                    AppendHeaderWithMeta(_sbPacket, "landmarks", frameId, captureNs);
                }
                else
                {
                    _sbPacket.Append(_handSide).Append(" landmarks:");
                }

                foreach (int index in _streamedJoints)
                {
                    if (index < joints.Count)
                    {
                        _sbPacket.Append(", ");
                        CsvTelemetry.AppendVector3(_sbPacket, joints[index].position);
                    }
                    else
                    {
                        _sbPacket.Append(", 0, 0, 0");
                    }
                }
            }

            // HUD Log
            if (display)
            {
                _sbLog.AppendLine($"=== [{_handSide}] Landmarks ===");
                for (int i = 0; i < _displayJoints.Length; i++)
                {
                    int jointIndex = _displayJoints[i];
                    if (jointIndex < joints.Count)
                    {
                        string name = GetRenumberedJointName(i);
                        Vector3 pos = joints[jointIndex].position;
                        _sbLog.AppendLine($"{name}: {pos.ToString("F3")}");
                    }
                }
                
                LogHUD(_sbLog.ToString());
            }
        }
        else if (reportLoss) { ReportLost(captureNs); return; }

        if (!binary && addDebugHeaderMeta) _frameId = frameId;
        _tracked = true;
        _lastComplete = Time.unscaledTime;

        if (binary) SendData(_binaryPacket);
        else SendData(_sbPacket.ToString());
    }

    private void SendData(string message)
    {
        if (AppManager.Instance.SelectedProtocol != 0) message += "\n";
        SendData(Encoding.UTF8.GetBytes(message));
    }

    private void SendData(byte[] data)
    {
        var source = _handSide == HandSide.Right ? TelemetrySender.Source.Right : TelemetrySender.Source.Left;
        AppManager.Instance.SendTelemetry(source, data);
    }

    private static ulong GetMonotonicTimestampNs()
    {
        return (ulong)(Stopwatch.GetTimestamp() * _ticksToNs);
    }

    private void AppendHeaderWithMeta(StringBuilder sb, string section, uint frameId, ulong sendTimestampNs)
    {
        // Matches normal message capitalization style ("Left wrist", "Right landmarks")
        // Example:
        // Left wrist | f = 123 | t = 123456789012345:
        sb.Append(_handSide)
          .Append(" ")
          .Append(section)
          .Append(" | f = ")
          .Append(frameId)
          .Append(" | t = ")
          .Append(sendTimestampNs)
          .Append(":");
    }

    private string GetRenumberedJointName(int index)
    {
        switch (index)
        {
            case 0: return "Thumb";
            case 1: return "Index";
            case 2: return "Mid";
            case 3: return "Ring";
            case 4: return "Pinky";
            default: return "J";
        }
    }

    private void LogHUD(string msg)
    {
        if (_logToHUD && LogManager.Instance != null)
        {
            LogManager.Instance.Log(_hudLogSource, msg);
        }
    }
}