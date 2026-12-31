using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MawMedia.Processing.Work;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MawMedia.UploadProcessor.Tests;

// answers for the api, a request at a time
sealed class FakeApi(Func<HttpRequestMessage, byte[], HttpResponseMessage> answer)
    : HttpMessageHandler
{
    public static readonly UploadProcessorConfig Config = new()
    {
        Name = "test",
        ApiUrl = new Uri("https://api.test/api/v1/"),
        TokenUrl = new Uri("https://login.test/oauth/token"),
        Audience = "https://api.test",
        ClientId = "id",
        ClientSecret = "secret",
        Stages = "preview, view",
        ScratchDirectory = Path.GetTempPath()
    };

    // as the first path after the claim, and what follows it
    public List<string> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);

        lock (Requests)
        {
            Requests.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");

            var response = answer(request, body);
            response.RequestMessage = request;

            return response;
        }
    }

    public ProcessingClient Client() =>
        new(new HttpClient(this), Options.Create(Config), NullLogger<ProcessingClient>.Instance)
        {
            Pause = (_, _) => Task.CompletedTask
        };

    public static ProcessingClaim Claim(ProcessingStage stage = ProcessingStage.Preview, long bytes = 0, int lease = 300) =>
        new(Guid.CreateVersion7(), stage, null, bytes, lease);

    public static HttpResponseMessage Received(long bytes, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(new ProcessedFileProgress(bytes)) };

    public static HttpResponseMessage Part(byte[] content, long from) =>
        new(HttpStatusCode.PartialContent)
        {
            Content = new ByteArrayContent(content[(int)from..]) { Headers = { ContentRange = new ContentRangeHeaderValue(from, content.Length - 1, content.Length) } }
        };
}
