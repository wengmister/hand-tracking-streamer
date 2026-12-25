using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

// This file can also run against the actual Unity types in an isolated editor copy.
public static class ContractCheck
{
    public static void Main(string[] args)
    {
        if (args[0] == "--probe")
        {
            var target = new IPEndPoint(IPAddress.Loopback, int.Parse(args[1]));
            var found = HostDiscovery.FindAsync(target).GetAwaiter().GetResult();
            if (!new IPEndPoint(IPAddress.Loopback, 8123).Equals(found))
                throw new Exception("Discovery response did not match test receiver");
            return;
        }
        string folder = args[0];
        Directory.CreateDirectory(folder);
        foreach (string locale in new[] { "en-US", "de-DE", "fr-FR", "ar-EG" })
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(locale);
            WriteSamples(Path.Combine(folder, locale));
        }
        SenderCheck.Run();
        Console.WriteLine("HTS PASS four locales, UDP, TCP retry and buffer ownership");
    }

    private static void WriteSamples(string folder)
    {
        Directory.CreateDirectory(folder);
        const ulong stamp = 0x0102030405060708;
        var pose = new Pose(new Vector3(-0.18044f, 0.8074f, 0.2123f),
                            new Quaternion(0.1f, -0.2f, 0.3f, 0.92736185f));
        var points = new Vector3[21];
        var text = new StringBuilder("Left wrist:, ");
        CsvTelemetry.AppendVector3(text, pose.position);
        text.Append(", ");
        CsvTelemetry.AppendQuaternion(text, pose.rotation);
        text.Append("\nLeft landmarks:");
        for (int i = 0; i < points.Length; ++i)
        {
            points[i] = new Vector3(i, -i, i / 4f);
            text.Append(", ");
            CsvTelemetry.AppendVector3(text, points[i]);
        }
        File.WriteAllText(Path.Combine(folder, "hand.csv"), text.ToString(), new UTF8Encoding(false));
        if (CsvTelemetry.TrackingLost(false, 11, stamp) != "Left lost:, 11, 72623859790382856")
            throw new Exception("Locale-dependent loss record");
        var hand = new byte[BinaryTelemetry.HandBytes];
        BinaryTelemetry.WriteHand(hand, false, 10, stamp, pose, points, true);
        File.WriteAllBytes(Path.Combine(folder, "left.bin"), hand);
        BinaryTelemetry.WriteHand(hand, true, 10, stamp, pose, points, false);
        File.WriteAllBytes(Path.Combine(folder, "right.bin"), hand);
        var head = new byte[BinaryTelemetry.HeadBytes];
        BinaryTelemetry.WriteHead(head, 10, stamp, pose.position, pose.rotation);
        File.WriteAllBytes(Path.Combine(folder, "head.bin"), head);
        var lost = new byte[BinaryTelemetry.HeaderBytes];
        BinaryTelemetry.WriteLost(lost, false, 11, stamp);
        File.WriteAllBytes(Path.Combine(folder, "lost.bin"), lost);
        var body = new byte[BinaryTelemetry.BodyBytes];
        var torso = new Vector3[BinaryTelemetry.BodyCount];
        torso[5] = points[5];
        BinaryTelemetry.WriteBody(body, 10, stamp, true, 1u << 5, torso);
        File.WriteAllBytes(Path.Combine(folder, "body.bin"), body);
    }
}
