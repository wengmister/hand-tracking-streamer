using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

internal static class HostDiscovery
{
    // Only a local hint. Never start a stream or accept a destination IP from the payload.
    public static Task<IPEndPoint> FindAsync(IPEndPoint destination = null)
    {
        destination = destination ?? new IPEndPoint(IPAddress.Broadcast, 39090);
        return Task.Run(() =>
        {
            string token = Guid.NewGuid().ToString("N");
            byte[] query = Encoding.ASCII.GetBytes("HTS-FIND/1 " + token);
            string prefix = "HTS-HOST/1 " + token + " ";
            try
            {
                using (var socket = new UdpClient(AddressFamily.InterNetwork))
                {
                    socket.EnableBroadcast = true;
                    socket.Client.ReceiveTimeout = 1000;
                    socket.Send(query, query.Length, destination);
                    var source = new IPEndPoint(IPAddress.Any, 0);
                    byte[] reply = socket.Receive(ref source);
                    if (reply.Length > 64 || source.Port != destination.Port) return null;
                    string value = Encoding.ASCII.GetString(reply);
                    if (value.StartsWith(prefix, StringComparison.Ordinal) &&
                        int.TryParse(value.Substring(prefix.Length), out int port) &&
                        port > 0 && port <= 65535)
                        return new IPEndPoint(source.Address, port);
                }
            }
            catch (SocketException) { }
            return null;
        });
    }
}
