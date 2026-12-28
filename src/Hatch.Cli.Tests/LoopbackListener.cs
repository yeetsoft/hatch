using System.Net;

namespace Hatch.Cli.Tests;

/// <summary>
/// HA-3817: a stub server must hold its port from the moment it learns it.
/// Opening a socket on port 0, reading the port and closing it leaves a gap
/// before the real listener binds, and another listener or an outgoing
/// connection can be given the number in that gap. Here the bind is the claim.
/// </summary>
internal static class LoopbackListener
{
    private const int First = 49152;
    private const int Last = 65535;
    private const int Attempts = 20;

    /// <summary>
    /// Starts a listener on a random loopback port in the dynamic range,
    /// trying another where one is taken, and returns it with its base URL
    /// (no trailing slash). Each attempt is a new listener: one whose Start
    /// failed is disposed and cannot be tried again.
    /// </summary>
    public static (HttpListener Listener, string Url) Start()
    {
        for (var attempt = 1; ; attempt++)
        {
            var port = Random.Shared.Next(First, Last + 1);
            var url = $"http://127.0.0.1:{port}";
            var listener = new HttpListener();
            listener.Prefixes.Add(url + "/");
            try
            {
                listener.Start();
                return (listener, url);
            }
            catch (HttpListenerException) when (attempt < Attempts)
            {
                listener.Close();
            }
        }
    }
}
