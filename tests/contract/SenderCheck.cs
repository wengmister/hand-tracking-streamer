using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

public static class SenderCheck
{
#if MONO_TEST
    public static void Main()
    {
        Run();
        Console.WriteLine("Mono sender checks passed");
    }
#endif
    public static void Run()
    {
        CheckShortConnections();
        CheckSender();
    }

    private static void CheckShortConnections()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using (var sender = new TelemetrySender(IPAddress.Loopback, port, true))
            {
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 3; i++)
                {
                    if (!SpinWait.SpinUntil(() => listener.Pending(), 5000))
                        throw new Exception("Missing startup attempt");
                    using (var peer = listener.AcceptTcpClient())
                    {
                        Thread.Sleep(60);
                        if (sender.Connected || peer.Available != 0)
                            throw new Exception("Premature success for short-lived adb connection");
                    }
                }
                if (!SpinWait.SpinUntil(() => sender.StartupFailed, 3000) ||
                    sender.Connected || sender.Error == null || elapsed.ElapsedMilliseconds < 700)
                    throw new Exception("No bounded startup failure or missing backoff");
            }
        }
        finally { listener.Stop(); }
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
                        Thread.Sleep(200);
                        if (sender.Connected) throw new Exception("Skipped stability window");
                        if (!SpinWait.SpinUntil(() => sender.Connected, 3000))
                            throw new Exception("Stable connection not reported");
                        sender.Offer(TelemetrySender.Source.Left, new byte[] { 42 });
                        if (peer.GetStream().ReadByte() != 42) throw new Exception("Stale TCP pose");
                        peer.Client.LingerState = new LingerOption(true, 0);
                    }
                    if (round == 0 && !SpinWait.SpinUntil(() => !sender.Connected, 3000))
                        throw new Exception("Did not notice a closed connection");
                }
            }
        }
        finally { listener.Stop(); }
    }
}
