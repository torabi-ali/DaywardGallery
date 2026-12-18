namespace DaywardGallery.Tests.Infrastructure;

/// <summary>
/// Routes HTTP requests to an asynchronous test callback.
/// </summary>
internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    /// <summary>
    /// Adapts a synchronous response factory for use with HttpClient.
    /// </summary>
    public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        : this((request, _) => Task.FromResult(respond(request)))
    { }

    /// <summary>
    /// Forwards the request and cancellation token to the test callback.
    /// </summary>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken) => respond(request, cancellationToken);
}
