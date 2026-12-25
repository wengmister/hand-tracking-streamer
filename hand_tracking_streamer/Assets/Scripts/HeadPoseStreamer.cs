using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEngine;

public class HeadPoseStreamer : MonoBehaviour
{
    [Header("Configuration")]
    [SerializeField] private Transform centerEyeAnchor;
    [SerializeField] private float frequencySeconds = 1f / 30f;

    [Header("Logging")]
    [SerializeField] private bool logToHUD = true;
    [SerializeField] private string hudLogSource = "Right";

    private float _timer;

    private readonly StringBuilder _sbPacket = new StringBuilder(256);
    private readonly StringBuilder _sbLog = new StringBuilder(256);
    private uint _frameId;

    private static readonly double TicksToNs = 1_000_000_000.0 / Stopwatch.Frequency;

    private void Update()
    {
        if (AppManager.Instance == null || !AppManager.Instance.isStreaming || !AppManager.Instance.TrackHeadPose)
        {
            return;
        }

        Transform source = ResolveHeadSource();
        if (source == null)
        {
            return;
        }

        _timer += Time.deltaTime;
        if (_timer < frequencySeconds)
        {
            return;
        }
        _timer = 0f;

        ulong captureNs = GetMonotonicTimestampNs();
        BuildAndSendPacket(source.position, source.rotation, captureNs);
    }

    private Transform ResolveHeadSource()
    {
        if (centerEyeAnchor != null)
        {
            return centerEyeAnchor;
        }
        if (Camera.main != null)
        {
            return Camera.main.transform;
        }
        return null;
    }

    private readonly byte[] _binaryPacket = new byte[BinaryTelemetry.HeadBytes];

    private void BuildAndSendPacket(Vector3 position, Quaternion rotation, ulong captureNs)
    {
        _sbPacket.Clear();


        bool binary = AppManager.Instance.UseBinaryTelemetry;
        if (binary)
        {
            BinaryTelemetry.WriteHead(_binaryPacket, ++_frameId, captureNs, position, rotation);
        }
        else
        {
            bool addDebugHeaderMeta = AppManager.Instance != null && AppManager.Instance.ShowDebugInfo;
            if (addDebugHeaderMeta)
            {
                _frameId++;
                AppendHeaderWithMeta(_sbPacket, "pose", _frameId, captureNs);
                _sbPacket.Append(", ");
            }
            else
            {
                _sbPacket.Append("Head pose:, ");
            }

            CsvTelemetry.AppendVector3(_sbPacket, position);
            _sbPacket.Append(", ");
            CsvTelemetry.AppendQuaternion(_sbPacket, rotation);
        }

        if (logToHUD && AppManager.Instance.ShowDebugInfo)
        {
            _sbLog.Clear();
            _sbLog.AppendLine("=== [Head] Pose ===");
            _sbLog.Append("Pos: ").AppendLine(FormatVector3Tuple(position));
            _sbLog.Append("Rot: ").AppendLine(FormatQuaternionTuple(rotation));
            LogHUD(_sbLog.ToString());
        }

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
        AppManager.Instance.SendTelemetry(TelemetrySender.Source.Head, data);
    }

    private static ulong GetMonotonicTimestampNs()
    {
        return (ulong)(Stopwatch.GetTimestamp() * TicksToNs);
    }

    private static void AppendHeaderWithMeta(
        StringBuilder sb,
        string section,
        uint frameId,
        ulong sendTimestampNs
    )
    {
        sb.Append("Head ")
          .Append(section)
          .Append(" | f = ")
          .Append(frameId)
          .Append(" | t = ")
          .Append(sendTimestampNs)
          .Append(":");
    }

    private static string FormatVector3Tuple(Vector3 vec)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3})", vec.x, vec.y, vec.z);
    }

    private static string FormatQuaternionTuple(Quaternion q)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3}, {3:F3})", q.x, q.y, q.z, q.w);
    }

    private void LogHUD(string msg)
    {
        if (logToHUD && LogManager.Instance != null)
        {
            LogManager.Instance.Log(hudLogSource, msg);
        }
    }
}
