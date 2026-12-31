using System.Net;
using System.Text;
using Microsoft.Extensions.Options;

namespace MawMedia.UploadProcessor.Tests;

public class AccessTokenHandlerTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ATokenIsKeptForAsLongAsItIsGood()
    {
        var tokens = 0;
        var status = HttpStatusCode.OK;
        var form = "";
        var clock = new Clock();

        using var api = new FakeApi((request, body) =>
        {
            if (request.RequestUri!.Host == "login.test")
            {
                form = Encoding.UTF8.GetString(body);

                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"access_token":"t{{++tokens}}","expires_in":3600}""", Encoding.UTF8, "application/json") };
            }

            Assert.Equal($"Bearer t{tokens}", request.Headers.Authorization!.ToString());

            return new HttpResponseMessage(status);
        });

        using var http = new HttpClient(new AccessTokenHandler(Options.Create(FakeApi.Config), clock) { InnerHandler = api });

        await Ask(1);
        Assert.Equal("grant_type=client_credentials&client_id=id&client_secret=secret&audience=https%3A%2F%2Fapi.test", form);

        // not up to the last second
        clock.Now += TimeSpan.FromMinutes(58);
        await Ask(1);
        clock.Now += TimeSpan.FromMinutes(1.5);
        await Ask(2);

        // whatever it was said to be good for
        status = HttpStatusCode.Unauthorized;
        await Ask(2);
        status = HttpStatusCode.OK;
        await Ask(3);

        async Task Ask(int expected)
        {
            using var response = await http.GetAsync(new Uri("https://api.test/x"), Token);

            Assert.Equal((status, expected), (response.StatusCode, tokens));
        }
    }

    [Fact]
    public async Task ASecretThatIsNotTakenIsSaidSo()
    {
        using var api = new FakeApi((_, _) => new HttpResponseMessage(HttpStatusCode.Forbidden));
        using var http = new HttpClient(new AccessTokenHandler(Options.Create(FakeApi.Config), TimeProvider.System) { InnerHandler = api });

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(new Uri("https://api.test/x"), Token));

        Assert.Contains("Could not sign in", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", ex.Message, StringComparison.Ordinal);
    }

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
