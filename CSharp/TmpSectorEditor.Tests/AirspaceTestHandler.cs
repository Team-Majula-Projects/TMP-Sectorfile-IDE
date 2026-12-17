internal sealed class AirspaceTestHandler(string json) : HttpMessageHandler
{
    public int Requests { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); Requests++;
        if (request.RequestUri!.Host != "storage.openaip.net" || !request.RequestUri.AbsolutePath.EndsWith("/ru_asp.geojson")) throw new Exception("Unexpected airspace URL");
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/geo+json") });
    }
}
