using System.Net;
using System.Net.Sockets;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>Free ports of this machine, never those of the app the developer runs or of Azurite.</summary>
internal static class SuitePorts
{
    private static readonly HashSet<int> Reserved = [7071, 5180, 7180, 10000, 10001, 10002];

    /// <summary>A port that nothing listens on.</summary>
    public static int Free() => Free(Candidate);

    /// <summary>The first candidate that is not reserved.</summary>
    internal static int Free(Func<int> candidate)
    {
        int port;
        do
        {
            port = candidate();
        }
        while (Reserved.Contains(port));

        return port;
    }

    /// <summary>Whether something answers on the port.</summary>
    public static async Task<bool> AnswersAsync(int port, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static int Candidate()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
