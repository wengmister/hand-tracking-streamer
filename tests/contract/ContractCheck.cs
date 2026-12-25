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
        CheckSender();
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

    private static void CheckSender()
    {
        var local = IPAddress.Loopback;
        using (var receiver = new UdpClient(new IPEndPoint(local, 0)))
        using (var sender = new TelemetrySender(local, ((IPEndPoint)receiver.Client.LocalEndPoint).Port, false))
        {
            receiver.Client.ReceiveTimeout = 3000;
            var data = new byte[] { 42 };
            sender.Offer(TelemetrySender.Source.Head, data);
            data[0] = 7;
            IPEndPoint remote = null;
            if (receiver.Receive(ref remote)[0] != 42) throw new Exception("UDP buffer aliased");
        }
        var listener = new TcpListener(local, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        listener = new TcpListener(local, port);
        try
        {
            using (var sender = new TelemetrySender(local, port, true))
            {
                if (!SpinWait.SpinUntil(() => sender.Error != null, 5000))
                    throw new Exception("Refused connection not reported");
                for (int i = 0; i < 200; ++i)
                    sender.Offer(TelemetrySender.Source.Left, new byte[] { 0 });
                Thread.Sleep(300);
                listener.Start();
                for (int round = 0; round < 2; round++)
                {
                    if (!SpinWait.SpinUntil(() => listener.Pending(), 6000))
                        throw new Exception("No TCP retry");
                    using (var peer = listener.AcceptTcpClient())
                    {
                        peer.ReceiveTimeout = 3000;
                        sender.Offer(TelemetrySender.Source.Left, new byte[] { 42 });
                        if (peer.GetStream().ReadByte() != 42) throw new Exception("Stale TCP pose");
                        peer.Client.LingerState = new LingerOption(true, 0);
                    }
                    if (round == 0 && !SpinWait.SpinUntil(() =>
                    {
                        sender.Offer(TelemetrySender.Source.Left, new byte[] { 42 });
                        Thread.Sleep(10);
                        return !sender.Connected || listener.Pending();
                    }, 3000)) throw new Exception("Did not notice a closed connection");
                }
            }
        }
        finally { listener.Stop(); }
    }
}
