using System.Net;
using System.Text.Json;
using MawMedia.Models;
using MawMedia.Services.Abstractions;

namespace MawMedia.Services;

// english wikipedia's page summary api - the overview a reader opens from a
// landmark.  fetched by the api rather than the browser, so the client's csp
// keeps wikipedia out of connect-src; the route caches each answer for a week.
// see docs/landmarks.md, "Api".
//
// only ever called with a title from media.landmark (media.get_landmark_title),
// never one from a request.
public sealed class WikipediaSummaryClient
    : IWikipediaSummaryClient
{
    const string SUMMARY_API = "https://en.wikipedia.org/api/rest_v1/page/summary/";

    readonly HttpClient _client;

    public WikipediaSummaryClient(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);

        _client = client;
    }

    public async Task<LandmarkSummary?> GetSummary(string title, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        // wikipedia's own url form: underscores for spaces, everything else escaped
        var url = SUMMARY_API + Uri.EscapeDataString(title.Replace(' ', '_'));

        using var response = await _client.GetAsync(url, token);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);

        var root = doc.RootElement;

        return new LandmarkSummary(
            Text(root, "title") ?? title,
            Text(root, "description"),
            Text(root, "extract"),
            root.TryGetProperty("thumbnail", out var thumbnail) ? Text(thumbnail, "source") : null,
            root.TryGetProperty("content_urls", out var urls) &&
            urls.TryGetProperty("desktop", out var desktop) &&
            Text(desktop, "page") is { } page
                ? page
                : $"https://en.wikipedia.org/wiki/{Uri.EscapeDataString(title.Replace(' ', '_'))}"
        );
    }

    static string? Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
