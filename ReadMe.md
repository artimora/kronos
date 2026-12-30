# Kronos

## Documentation

> very terrible and quick docs but it better than nothing?

### Basic Example

This is the bare minimum for a server with a default response message

```csharp
await new Server.Builder
    {
        ["/"] =
        {
            [RequestMethod.Get] = d => d.Text("Hello, World!")
        }
    }
    .Build()
    .Listen();
```

These two methods are the same because `RequestMethod.Get` maps to `GET` internally. When you visit `/` it displays
`Hello, World! (twice?)`

```csharp
await new Server.Builder
    {
        ["/"] =
        {
            [RequestMethod.Get] = d => d.Text("Hello, World!"),
            ["GET"] = d => d.Text("Hello, World! (twice?)"),
        }
    }
    .Build()
    .Listen();
```

### Stopping the server

Pass a `CancellationToken` to stop listening even when no requests are arriving.
For example, to serve on port 3001 for one minute:

```csharp
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
var server = new Server.Builder
{
    ["/"] = { [RequestMethod.Get] = d => d.Text("Hello, World!") }
}.Build();

try
{
    await server.Listen(3001, timeout.Token);
}
catch (OperationCanceledException) when (timeout.IsCancellationRequested)
{
    // The listener has released the port.
}
```

You can also use `server.Listen(token)` for the default port or
`server.Listen(["http://localhost:3001/"], token)` for custom prefixes.
Cancellation ends that call to `Listen` with the supplied token. Calling
`server.Shutdown()` stops the server and lets `Listen` return normally.
In either case, a request already being handled can finish its response.

### URL Params

Visiting `http://localhost:3000/test` will return `id: test`

```csharp
await new Server.Builder
    {
        ["/:id"] =
        {
            [RequestMethod.Get] = d =>
            {
                var id = d.GetParam("id");

                return d.Text($"{nameof(id)}: {id}");
            }
        },
    }
    .Build()
    .Listen();
```

### Body

#### JSON

Visiting `http://localhost:3000/json` will return:

```json
{
  "Hello": "World!"
}
```

```csharp
await new Server.Builder
    {
        ["/json"] =
        {
            [RequestMethod.Get] = d => d.Json(new Dictionary<string, string>()
            {
                ["Hello"] = "World!"
            })
        },
    }
    .Build()
    .Listen();
```

#### HTML

```csharp
await new Server.Builder
    {
        ["/html"] =
        {
            [RequestMethod.Get] = d => // dont worry about the weird formatting :3
                d.Html("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n    <meta charset=\"UTF-8\">\n    <title>Title</title>\n</head>\n<body>\n    <h1>Hello, World!</h1>\n</body>\n</html>")
        },
    }
    .Build()
    .Listen();
```

### Groups

```csharp
var apiV1 = new Server.Builder
{
    ["/ping"] =
    {
        [RequestMethod.Get] = d => d.Text("pong")
    }
};
        
var apiV2 = new Server.Builder
{
    ["/debug/ping"] =
    {
        [RequestMethod.Get] = d => d.Text("pong")
    }
};

await new Server.Builder()
    .AddGroup("/api/v1/", apiV1)
    .AddGroup("/api/v2/", apiV2)
    .Build()
    .Listen();

// resulting paths: 
// /api/v1/ping
// /api/v1/debug/ping
```