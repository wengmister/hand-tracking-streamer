using Oculus.Interaction.Body.Input;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

// Optional: assign a configured Meta Interaction SDK Body component in the inspector.
// No body provider or permission request is added to the default scene.
public sealed class BodyPoseStreamer : MonoBehaviour
{
    [SerializeField] private MonoBehaviour bodySource;
    private IBody _body;
    private readonly Vector3[] _points = new Vector3[BinaryTelemetry.BodyCount];
    private readonly byte[] _buffer = new byte[BinaryTelemetry.BodyBytes];
    private uint _sequence;
    private float _nextSample;

    private void OnEnable()
    {
        _body = bodySource as IBody;
        if (_body != null) _body.WhenBodyUpdated += Capture;
        else Debug.LogWarning("BodyPoseStreamer requires a Meta IBody source.");
    }

    private void OnDisable()
    {
        if (_body != null) _body.WhenBodyUpdated -= Capture;
    }

    private void Capture()
    {
        var app = AppManager.Instance;
        if (app == null || !app.isStreaming || !app.UseBinaryTelemetry || Time.unscaledTime < _nextSample)
            return;

        ulong timestamp = (ulong)(Stopwatch.GetTimestamp() * (1_000_000_000.0 / Stopwatch.Frequency));
        _nextSample = Time.unscaledTime + 1f / 30f;
        uint valid = 0;
        for (int i = 0; i < _points.Length; i++)
        {
            // Meta BodyJointId 0..17: root, torso, head and arms.
            if (_body.IsTrackedDataValid && _body.GetJointPose((BodyJointId)i, out Pose joint))
            {
                _points[i] = joint.position;
                valid |= 1u << i;
            }
            else _points[i] = Vector3.zero;
        }
        BinaryTelemetry.WriteBody(_buffer, ++_sequence, timestamp, _body.IsHighConfidence, valid, _points);
        app.SendTelemetry(TelemetrySender.Source.Body, _buffer);
    }
}
