using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Leonix.HookShield.DbRelay.Tests;

/// <summary>A local HTTP receiver for webhook sender tests. It listens on 127.0.0.1 and a free port.</summary>
internal sealed class WebhookReceiver : IAsyncDisposable
{
    private readonly WebApplication _app;

    private WebhookReceiver(WebApplication app)
    {
        _app = app;
    }

    /// <summary>The URL to send webhooks to.</summary>
    public string Url { get; private set; } = string.Empty;

    /// <summary>The last request the receiver got.</summary>
    public CapturedRequest? LastRequest { get; private set; }

    /// <summary>An optional responder. When it is null, the receiver returns 200.</summary>
    public Func<HttpContext, Task>? Respond { get; set; }

    /// <summary>Starts the receiver.</summary>
    public static async Task<WebhookReceiver> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var receiver = new WebhookReceiver(app);
        app.MapPost("/hook", receiver.HandleAsync);
        await app.StartAsync();
        receiver.Url = app.Urls.First() + "/hook";
        return receiver;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private async Task HandleAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        var headers = context.Request.Headers.ToDictionary(
            header => header.Key,
            header => header.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);
        LastRequest = new CapturedRequest(body, headers);

        if (Respond is not null)
        {
            await Respond(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
    }

    /// <summary>One captured webhook request.</summary>
    internal sealed record CapturedRequest(string Body, IReadOnlyDictionary<string, string> Headers);
}
