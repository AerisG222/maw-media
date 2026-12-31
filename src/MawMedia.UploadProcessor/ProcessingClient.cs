using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MawMedia.Processing.Scale;
using MawMedia.Processing.Work;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawMedia.UploadProcessor;

// the api's /processing routes: docs/content-management.md, section 5.2
sealed class ProcessingClient(HttpClient http, IOptions<UploadProcessorConfig> config, ILogger<ProcessingClient> log)
{
    // the api takes up to 8 MB at once, but the gateway in front of it only lets this much through unless told otherwise
    const int CHUNK_BYTES = 1024 * 1024;

    static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    // for what is likely over soon: the api being deployed, a line that drops
    static readonly TimeSpan[] _pauses = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)];

    readonly UploadProcessorConfig _config = config.Value;
    readonly IReadOnlyList<ProcessingStage> _stages = config.Value.GetStages();

    // so that tests need not wait
    internal Func<TimeSpan, CancellationToken, Task> Pause { get; set; } = Task.Delay;

    // null when there is nothing to do.  not tried again here, as whoever asks does so all the time
    public async Task<ProcessingClaim?> Claim(CancellationToken token)
    {
        using var response = await http.PostAsJsonAsync(
            Url("claims"),
            new ProcessingRequest(_config.Name, _stages, ScalePlan.SETTINGS_VERSION),
            _json,
            token);

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return null;
        }

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            throw new SettingsVersionException(await GetProblem(response, token));
        }

        await ThrowIfFailed(response, token);

        return await response.Content.ReadFromJsonAsync<ProcessingClaim>(_json, token);
    }

    // carries on where it was when the line drops, as these can be 20 GB
    public async Task Download(ProcessingClaim claim, FileInfo dst, CancellationToken token)
    {
        await using var file = new FileStream(dst.FullName, FileMode.Create, FileAccess.Write);

        await Retry(async () =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Url($"claims/{claim.Id}/source"));

            if (file.Position > 0)
            {
                request.Headers.Range = new RangeHeaderValue(file.Position, null);
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);

            await ThrowIfFailed(response, token);

            if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                file.SetLength(0);
            }

            await response.Content.CopyToAsync(file, token);

            return true;
        }, token);

        if (file.Position != claim.SourceBytes)
        {
            throw new IOException($"The source should be {claim.SourceBytes} bytes, and {file.Position} came");
        }
    }

    public async Task Send(ProcessingClaim claim, ScaledFile file, CancellationToken token)
    {
        await using var src = file.File.OpenRead();

        var poster = file.Scale.IsPoster ? "&poster=true" : "";
        var buffer = new byte[CHUNK_BYTES];
        var offset = 0L;

        while (offset < src.Length)
        {
            src.Position = offset;

            var length = await src.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, token);
            var at = offset;

            var received = await Retry(async () =>
            {
                using var content = new ByteArrayContent(buffer, 0, length);

                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

                using var response = await http.PutAsync(Url($"claims/{claim.Id}/files/{file.Scale.Code}?offset={at}{poster}"), content, token);

                // the answer to one that did arrive was lost, and this says how much there is
                if (response.StatusCode != HttpStatusCode.Conflict)
                {
                    await ThrowIfFailed(response, token);
                }

                return (await response.Content.ReadFromJsonAsync<ProcessedFileProgress>(_json, token))!.ReceivedBytes;
            }, token);

            // anything else is not a file of this one's making, and would go around for ever
            if (received != at + length)
            {
                throw new IOException($"The api has {received} bytes of {file.Scale.Code}, where {at + length} were sent");
            }

            offset = received;
        }
    }

    // false when the claim is over
    public async Task<bool> Renew(ProcessingClaim claim, CancellationToken token)
    {
        using var response = await http.PostAsync(Url($"claims/{claim.Id}/renew"), null, token);

        if (response.StatusCode == HttpStatusCode.Gone)
        {
            return false;
        }

        await ThrowIfFailed(response, token);

        return true;
    }

    public Task Complete(ProcessingClaim claim, ProcessingResult result, CancellationToken token) =>
        Post(claim, "complete", result, token);

    public Task Fail(ProcessingClaim claim, ProcessingFailure failure, CancellationToken token) =>
        Post(claim, "fail", failure, token);

    Task Post<T>(ProcessingClaim claim, string action, T body, CancellationToken token) =>
        Retry(async () =>
        {
            using var response = await http.PostAsJsonAsync(Url($"claims/{claim.Id}/{action}"), body, _json, token);

            await ThrowIfFailed(response, token);

            return true;
        }, token);

    Uri Url(string path) => new(_config.ApiUrl!, $"processing/{path}");

    async Task<T> Retry<T>(Func<Task<T>> action, CancellationToken token)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                return await action();
            }
            catch (Exception ex) when (i < _pauses.Length && !token.IsCancellationRequested && IsPassing(ex))
            {
                log.LogWarning("Trying again in {PAUSE}: {ERROR}", _pauses[i], ex.Message);

                await Pause(_pauses[i], token);
            }
        }
    }

    // a cancellation nobody asked for is HttpClient's timeout
    static bool IsPassing(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } status } => (int)status >= 500 || status is HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized,
        HttpRequestException or IOException or OperationCanceledException => true,
        _ => false
    };

    // GET /api/v1/processing/...: 400 and what the api said about it
    static async Task ThrowIfFailed(HttpResponseMessage response, CancellationToken token)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        if (response.StatusCode == HttpStatusCode.Gone)
        {
            throw new ClaimOverException();
        }

        throw new HttpRequestException(await GetProblem(response, token), null, response.StatusCode);
    }

    static async Task<string> GetProblem(HttpResponseMessage response, CancellationToken token)
    {
        var body = await response.Content.ReadAsStringAsync(token);

        return $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.AbsolutePath}: {(int)response.StatusCode} {body[..Math.Min(body.Length, 500)]}".TrimEnd();
    }
}
