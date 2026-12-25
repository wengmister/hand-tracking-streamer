using System.Globalization;
using System.Text;
using UnityEngine;

internal static class CsvTelemetry
{
    public static string TrackingLost(bool right, uint sequence, ulong captureNs)
    {
        return string.Format(CultureInfo.InvariantCulture, "{0} lost:, {1}, {2}",
            right ? "Right" : "Left", sequence, captureNs);
    }

    public static void AppendVector3(StringBuilder sb, Vector3 v)
    {
        sb.Append(v.x.ToString("F4", CultureInfo.InvariantCulture)).Append(", ")
          .Append(v.y.ToString("F4", CultureInfo.InvariantCulture)).Append(", ")
          .Append(v.z.ToString("F4", CultureInfo.InvariantCulture));
    }

    public static void AppendQuaternion(StringBuilder sb, Quaternion q)
    {
        sb.Append(q.x.ToString("F3", CultureInfo.InvariantCulture)).Append(", ")
          .Append(q.y.ToString("F3", CultureInfo.InvariantCulture)).Append(", ")
          .Append(q.z.ToString("F3", CultureInfo.InvariantCulture)).Append(", ")
          .Append(q.w.ToString("F3", CultureInfo.InvariantCulture));
    }
}
