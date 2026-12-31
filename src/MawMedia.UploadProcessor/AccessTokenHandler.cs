using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace MawMedia.UploadProcessor;

// signs in as a program, and keeps the token for as long as it is good: they are counted, and not many are free
sealed class AccessTokenHandler(IOptions<UploadProcessorConfig> config, TimeProvider clock)
    : DelegatingHandler
{
    static readonly TimeSpan _margin = TimeSpan.FromMinutes(1);

    readonly UploadProcessorConfig _config = config.Value;
    readonly SemaphoreSlim _lock = new(1, 1);

    string? _accessToken;
    DateTimeOffset _expires;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var accessToken = await GetToken(cancellationToken);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var response = await base.SendAsync(request, cancellationToken);

        // no longer good, whatever it said.  whoever asked tries again, with another
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            Interlocked.CompareExchange(ref _accessToken, null, accessToken);
        }

        return response;
    }

    // one at a time, as claims are renewed while files are sent
    async Task<string> GetToken(CancellationToken token)
    {
        await _lock.WaitAsync(token);

        try
        {
            if (_accessToken is { } current && clock.GetUtcNow() < _expires)
            {
                return current;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, _config.TokenUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = _config.ClientId,
                    ["client_secret"] = _config.ClientSecret,
                    ["audience"] = _config.Audience
                })
            };

            using var response = await base.SendAsync(request, token);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Could not sign in at {_config.TokenUrl}: {(int)response.StatusCode}", null, response.StatusCode);
            }

            var answer = await response.Content.ReadFromJsonAsync<TokenResponse>(token);

            if (string.IsNullOrEmpty(answer?.AccessToken))
            {
                throw new HttpRequestException($"There was no token in the answer from {_config.TokenUrl}");
            }

            _expires = clock.GetUtcNow() + TimeSpan.FromSeconds(answer.ExpiresIn) - _margin;
            _accessToken = answer.AccessToken;

            return answer.AccessToken;
        }
        finally
        {
            _lock.Release();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _lock.Dispose();
        }

        base.Dispose(disposing);
    }

    sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn
    );
}
