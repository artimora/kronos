using System.Net;
using System.Text;
using CopperDevs.Celesium;

namespace Artimora.Kronos;

// ReSharper disable once ClassCannotBeInstantiated : we got a constructor in the main Server.cs file 
public partial class Server
{
    private int port = 3001;

    private readonly CancellationTokenSource shutdown = new();

    public void Shutdown() => shutdown.Cancel();

    public Task Listen() => Listen(port);
    public Task Listen(CancellationToken cancellationToken) => Listen(port, cancellationToken);
    public Task Listen(int targetPort) => Listen(targetPort, CancellationToken.None);

    public Task Listen(int targetPort, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled(cancellationToken);

        port = targetPort;
        return Listen([$"http://127.0.0.1:{targetPort}/", $"http://localhost:{targetPort}/"], cancellationToken);
    }

    public Task Listen(params string[] baseUris) => Listen(baseUris, CancellationToken.None);

    public async Task Listen(string[] baseUris, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (shutdown.IsCancellationRequested)
            return;

        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token, cancellationToken);
        using var listener = new HttpListener();

        foreach (var uri in baseUris)
            listener.Prefixes.Add(uri);

        listener.Start();

        Log.Network(baseUris.AddFirstItem("Listening for connections in the following places:"), "Kronos");
        Console.WriteLine();

        await HandleIncomingConnections(listener, stopping.Token);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task HandleIncomingConnections(HttpListener listener, CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            // Stop interrupts a pending accept, but also aborts active responses.
            // Unregister it before handing the request to user code.
            var pending = listener.GetContextAsync();
            HttpListenerContext ctx;
            using (stopping.Register(listener.Stop))
            {
                try
                {
                    ctx = await pending;
                }
                catch (Exception e) when (stopping.IsCancellationRequested &&
                                          e is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }
            }

            if (stopping.IsCancellationRequested)
                return;

            var req = ctx.Request;
            var resp = ctx.Response;

            try
            {
                var handled = HandleRequest(req);

                if (handled is null)
                {
                    resp.StatusCode = (int)HttpStatusCode.NotFound;
                    resp.Close();
                    continue;
                }
                
                

                var data = handled.Value.Data;

                if (handled.Value.Type is not null)
                    resp.ContentType = handled.Value.Type;
                resp.ContentEncoding = Encoding.UTF8;
                resp.ContentLength64 = data.LongLength;
                resp.StatusCode = handled.Value.StatusCode;

                resp.AddHeader("X-Content-Type-Options", "nosniff");

                foreach (var (key, value) in handled.Value.Headers)
                    resp.Headers[key] = value;

                await resp.OutputStream.WriteAsync(data);
                resp.Close();
            }
            catch (Exception e)
            {
                Log.Exception(e, "Kronos");

                resp.StatusCode = (int)HttpStatusCode.InternalServerError;
                resp.Close();
            }
        }
    }

    private RequestReturnData? HandleRequest(HttpListenerRequest request)
    {
        var method = request.HttpMethod;
        var path = request.Url!.LocalPath;

        Log.Network($"Request: {method.ToUpper()} {path}", "Kronos");
        var forcedStatusCode = -1;

        var handlerRequests404 = false;

        if (!requestHandlers.TryGetValue(method, out var methodHandlers))
        {
            Log.Error($"No request handlers registered for method '{method.ToUpper()}'. Attempting /404 redirect.", "Kronos");
            handlerRequests404 = true;
        }

        var skipMethodHandlerMatching = false;
        UserRequestMethod handler = null!;

        if (handlerRequests404)
        {
            if (!Attempt404Redirect())
            {
                Console.WriteLine();
                return null!;
            }

            skipMethodHandlerMatching = true;
        }

        if (Util.FindMatchingTemplate(methodHandlers!.Keys, path, out var urlValues) is { } handlerMatch && !skipMethodHandlerMatching)
        {
            Log.Debug($"Match: {handlerMatch}", "Kronos");
            foreach (var kv in urlValues)
                Log.Debug($"  {kv.Key} = {kv.Value}", "Kronos");

            handler = methodHandlers[handlerMatch];
        }
        else if (skipMethodHandlerMatching && methodHandlers!.TryGetValue(path, out var foundHandler))
        {
            handler = foundHandler;
        }
        else
        {
            Log.Error($"No request handler found for path '{method.ToUpper()}' with method '{path}'. Attempting /404 redirect.", "Kronos");

            if (!Attempt404Redirect())
            {
                Console.WriteLine();
                return null!;
            }
        }

        Log.Info($"Request handler found: {method.ToUpper()} {path}", "Kronos");

        var (formData, rawBody) = Util.GetRequestBodyContents(request);

        var requestData = new RequestData
        (
            request.UserAgent!,
            formData,
            request.Cookies,
            request.Headers,
            request.Url,
            request.RawUrl,
            rawBody,
            urlValues ?? [],
            request.Url.Query
        );

        var data = handler(requestData);

        if (forcedStatusCode != -1)
            data = new RequestReturnData(data.Data, data.Type, forcedStatusCode, data.Headers);

        Log.Success($"Handled: {method.ToUpper()} {path}", "Kronos");

        Console.WriteLine();
        return data;

        bool Attempt404Redirect()
        {
            if (!requestHandlers.TryGetValue("GET", out var getHandlers) || !getHandlers.TryGetValue("/404", out var routeHandler))
            {
                Log.Error("Unable to retrieve /404 route handler", "Kronos");
                return false;
            }

            Log.Success("Redirected to 404 handler", "Kronos");
            handler = routeHandler;
            forcedStatusCode = 404;

            return true;
        }
    }
}