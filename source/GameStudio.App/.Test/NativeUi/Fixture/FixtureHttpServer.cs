using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App.NativeUiTests
{
    // Network acquisition tests still need a real remote endpoint. This private
    // fixture has no ASP.NET dependency and is never part of the application.
    /// <summary>Serves controlled responses to exercise real download and redirect handling.</summary>
    internal sealed class FixtureHttpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Func<string, string, FixtureHttpResponseDto> _respond;
        private readonly object _gate = new();
        private readonly List<Task> _clients = new();
        private readonly Task _accepting;
        public Uri Address { get; }

        public FixtureHttpServer(Func<string, string, FixtureHttpResponseDto> respond)
        {
            _respond = respond
                ?? throw new ArgumentNullException(nameof(respond));

            _listener.Start();
            Address = new Uri("http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/");
            _accepting = AcceptAsync();
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (_stop.IsCancellationRequested == false)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    var handling = RespondAsync(client);

                    lock (_gate)
                        _clients.Add(handling);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (SocketException) when (_stop.IsCancellationRequested) { }
        }

        private async Task RespondAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
                    var first = await reader.ReadLineAsync(_stop.Token);
                    if (first == null)
                        return;
                    var parts = first.Split(' ');
                    var cookie = "";
                    var bytes = first.Length;
                    string? line;
                    while (string.IsNullOrEmpty(line = await reader.ReadLineAsync(_stop.Token)) == false)
                    {
                        bytes += line.Length;
                        if (bytes > 65536)
                            throw new InvalidDataException(
                                "Fixture request headers exceeded their limit.");
                        if (line.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
                            cookie = line[7..].Trim();
                    }

                    var response = _respond(parts[1], cookie);

                    var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + response.Status + " Fixture\r\nContent-Type: " + response.Type
                        + "\r\nContent-Length: " + response.Bytes.Length + "\r\nConnection: close\r\n" + response.Headers + "\r\n");

                    await stream.WriteAsync(headers, _stop.Token);

                    if (parts[0] != "HEAD")
                        await stream.WriteAsync(response.Bytes, _stop.Token);
                }
                catch (IOException)
                {
                    // A browser may cancel a response after deciding to use its download path.
                }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            _listener.Stop();

            await _accepting;
            Task[] clients;

            lock (_gate)
                clients = _clients.ToArray();

            await Task.WhenAll(clients);
            _stop.Dispose();
        }
    }
}
