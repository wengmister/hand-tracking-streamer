using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

// A single worker owns the socket. Producers never wait on network I/O.
// A pending slot is distinct from the buffer currently being written.
internal sealed class TelemetrySender : IDisposable
{
    internal enum Source { Left, Right, Head, Body }

    private sealed class Slot
    {
        public byte[] Buffer = Array.Empty<byte>();
        public int Length;
        public long QueuedAt;
    }

    private readonly object _gate = new object();
    private readonly Slot[] _pending = { new Slot(), new Slot(), new Slot(), new Slot() };
    private readonly IPEndPoint _destination;
    private readonly bool _tcp;
    private volatile bool _stopping;
    private int _next;
    private byte[] _sending = Array.Empty<byte>();
    public volatile bool Connected;
    public volatile string Error;

    public TelemetrySender(IPAddress address, int port, bool tcp)
    {
        _destination = new IPEndPoint(address, port);
        _tcp = tcp;
        new Thread(Run) { IsBackground = true, Name = "HTS telemetry" }.Start();
    }

    public void Offer(Source source, byte[] packet)
    {
        if (packet.Length == 0) return;
        lock (_gate)
        {
            if (_stopping) return;
            Slot slot = _pending[(int)source];
            if (slot.Buffer.Length < packet.Length)
                slot.Buffer = new byte[Math.Max(1024, packet.Length)];
            Buffer.BlockCopy(packet, 0, slot.Buffer, 0, packet.Length);
            slot.Length = packet.Length;
            slot.QueuedAt = Stopwatch.GetTimestamp();
            Monitor.Pulse(_gate);
        }
    }

    private int Take()
    {
        lock (_gate)
        {
            while (!_stopping)
            {
                for (int i = 0; i < _pending.Length; ++i)
                {
                    Slot slot = _pending[_next];
                    _next = (_next + 1) % _pending.Length;
                    int length = slot.Length;
                    slot.Length = 0;
                    // Never replay a pose queued before a long stall.
                    if (length == 0 || Stopwatch.GetTimestamp() - slot.QueuedAt > Stopwatch.Frequency / 4)
                        continue;
                    byte[] swap = _sending;
                    _sending = slot.Buffer;
                    slot.Buffer = swap;
                    return length;
                }
                Monitor.Wait(_gate);
            }
            return 0;
        }
    }

    private void Run()
    {
        int retryMs = 250;
        while (!_stopping)
        {
            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork,
                    _tcp ? SocketType.Stream : SocketType.Dgram,
                    _tcp ? ProtocolType.Tcp : ProtocolType.Udp))
                {
                    socket.SendTimeout = 1000;
                    if (_tcp)
                    {
                        socket.NoDelay = true;
                        var result = socket.BeginConnect(_destination, null, null);
                        using (var wait = result.AsyncWaitHandle)
                        {
                            if (!wait.WaitOne(1500)) throw new TimeoutException("Connect timed out");
                            socket.EndConnect(result);
                        }
                    }
                    else socket.EnableBroadcast = true;

                    Error = null;
                    Connected = true;
                    while (!_stopping)
                    {
                        int length = Take();
                        if (_stopping || length == 0) break;
                        if (_tcp)
                        {
                            int sent = 0;
                            while (sent < length)
                            {
                                int n = socket.Send(_sending, sent, length - sent, SocketFlags.None);
                                if (n == 0) throw new SocketException((int)SocketError.ConnectionReset);
                                sent += n;
                            }
                        }
                        else socket.SendTo(_sending, length, SocketFlags.None, _destination);
                        retryMs = 250;
                    }
                }
            }
            catch (Exception ex)
            {
                Connected = false;
                if (_stopping) break;
                Error = ex.Message;
                // Offers must not short-circuit backoff.
                long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency * retryMs / 1000;
                lock (_gate)
                {
                    while (!_stopping)
                    {
                        long remaining = until - Stopwatch.GetTimestamp();
                        if (remaining <= 0) break;
                        Monitor.Wait(_gate, Math.Max(1, (int)(remaining * 1000 / Stopwatch.Frequency)));
                    }
                }
                retryMs = Math.Min(4000, retryMs * 2);
            }
        }
        Connected = false;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stopping = true;
            Monitor.Pulse(_gate);
        }
    }
}
