#:project ../src/Kronos/Kronos.csproj
#:property PublishAot=false

// Run with: dotnet run --file tests/ListenCancellation.cs
using System.Net;
using System.Net.Sockets;
using Artimora.Kronos;

var timeout = TimeSpan.FromSeconds(5);
var port = GetLoopbackPort();
var prefix = $"http://127.0.0.1:{port}/";
var server = new Server.Builder().Build();

// A pre-cancelled call should not try to bind a prefix.
using var cancelled = new CancellationTokenSource();
cancelled.Cancel();
await ExpectCancellation(server.Listen(cancelled.Token), cancelled.Token);
await ExpectCancellation(server.Listen(["invalid"], cancelled.Token), cancelled.Token);

// Neither form of idle shutdown should require a final request. Reusing
// the prefix also checks that cancellation released the listener.
using var idle = new CancellationTokenSource();
var listening = server.Listen([prefix], idle.Token);
idle.Cancel();
await ExpectCancellation(listening, idle.Token);

listening = server.Listen(prefix);
if (listening.IsCompletedSuccessfully)
    throw new InvalidOperationException("Cancelling one listen stopped the entire server.");
server.Shutdown();
await listening.WaitAsync(timeout);

// A handler can request cancellation without losing its own response.
using var active = new CancellationTokenSource();
var responding = new Server.Builder
{
    ["/"] =
    {
        [RequestMethod.Get] = request =>
        {
            active.Cancel();
            return request.Text("finished");
        }
    }
}.Build();

using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = timeout };
listening = responding.Listen(port, active.Token);
if (await client.GetStringAsync(prefix) != "finished")
    throw new InvalidOperationException("The response was interrupted.");
await ExpectCancellation(listening, active.Token);

async Task ExpectCancellation(Task task, CancellationToken token)
{
    try
    {
        await task.WaitAsync(timeout);
    }
    catch (OperationCanceledException e) when (task.IsCanceled && e.CancellationToken == token)
    {
        return;
    }

    throw new InvalidOperationException("Listen did not propagate cancellation.");
}

static int GetLoopbackPort()
{
    using var socket = new TcpListener(IPAddress.Loopback, 0);
    socket.Start();
    return ((IPEndPoint)socket.LocalEndpoint).Port;
}
