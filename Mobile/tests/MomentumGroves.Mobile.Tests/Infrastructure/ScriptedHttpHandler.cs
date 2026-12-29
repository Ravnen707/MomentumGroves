using System.Net;
using System.Text;

namespace MomentumGroves.Mobile.Tests.Infrastructure;

internal sealed class ScriptedHttpHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] steps)
    : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _steps = new(steps);
    public int Remaining => _steps.Count;

    public List<string> RpcBodies { get; } = [];
    public List<string> FoodImports { get; } = [];

    /// <summary>Captures synthetic RPC and PC food import payloads and delivers the next scripted response.</summary>
    /// <param name="request">Outgoing SDK request.</param>
    /// <param name="cancellationToken">Signals a cancelled request.</param>
    /// <returns>The next synthetic response.</returns>
    /// <exception cref="InvalidOperationException">No scripted response remains.</exception>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (!_steps.TryDequeue(out var reply))
        {
            throw new InvalidOperationException("Unexpected HTTP request.");
        }

        if (request.RequestUri!.AbsolutePath.StartsWith("/rest/v1/rpc/", StringComparison.Ordinal) && request.Content != null)
        {
            RpcBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        }

        if (request.RequestUri.AbsolutePath == "/api/mobile/foods/import" && request.Content is not null)
        {
            FoodImports.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        }

        return reply(request);
    }

    public static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };
}
