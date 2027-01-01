using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using MawMedia.Jobs.ArchiveUploads;
using Microsoft.Extensions.Options;

namespace MawMedia.Services.Tests;

// what is said to aws, by aws's own library to a stand in for it, which insists as the bucket does
// (deploy/README.md) on every write being for a name that is not taken
public sealed class S3ArchiveStoreTests
    : IDisposable
{
    const int MB = 1024 * 1024;

    readonly Bucket _bucket = new();
    readonly string _file = Path.GetTempFileName();

    static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _bucket.Dispose();
        File.Delete(_file);
    }

    // in one request, and in parts of at least 5 MB, which is as small as aws allows
    [Theory]
    [InlineData(1000, 1)]
    [InlineData(12 * MB, 3)]
    public async Task AFileArrivesWholeAndIsNeverReplaced(int size, int parts)
    {
        var content = RandomNumberGenerator.GetBytes(size);
        await File.WriteAllBytesAsync(_file, content, Token);
        using var client = Client();
        var store = Store(client);

        await store.Add("uploads/a/Über raschung+1.jpg", new FileInfo(_file), SHA256.HashData(content), Token);

        Assert.Equal(content, _bucket.Objects["/test/uploads/a/Über raschung+1.jpg"]);
        Assert.Equal(parts, _bucket.Writes);
        Assert.Equal("DEEP_ARCHIVE", _bucket.StorageClass);

        // again, as after a pass that was stopped.  no failure, and nothing changes
        await File.WriteAllBytesAsync(_file, new byte[size], Token);
        await store.Add("uploads/a/Über raschung+1.jpg", new FileInfo(_file), SHA256.HashData(new byte[size]), Token);

        Assert.Equal(content, Assert.Single(_bucket.Objects).Value);
    }

    [Fact]
    public async Task WhatIsWrittenBesideItCanBeReadAtOnce()
    {
        using var client = Client();

        await Store(client).Add("uploads/a/upload.json", "{}"u8.ToArray(), Token);

        Assert.Equal("{}"u8.ToArray(), Assert.Single(_bucket.Objects).Value);
        Assert.Null(_bucket.StorageClass);
    }

    [Fact]
    public async Task BeingRefusedIsAFailure()
    {
        _bucket.IsClosed = true;
        using var client = Client();

        var ex = await Assert.ThrowsAsync<AmazonS3Exception>(() => Store(client).Add("uploads/a/upload.json", "{}"u8.ToArray(), Token));

        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
    }

    static S3ArchiveStore Store(IAmazonS3 client) =>
        new(client, Options.Create(new ArchiveConfig { Bucket = "test" }), 5 * MB);

    AmazonS3Client Client() => new(
        new BasicAWSCredentials("id", "secret"),
        new AmazonS3Config { ServiceURL = _bucket.Url, ForcePathStyle = true, AuthenticationRegion = "us-east-1", MaxErrorRetry = 0 });

    // as much of s3 as this needs
    sealed class Bucket
        : IDisposable
    {
        readonly HttpListener _listener = new();
        readonly ConcurrentDictionary<int, byte[]> _parts = [];

        public ConcurrentDictionary<string, byte[]> Objects { get; } = [];
        public string Url { get; }
        public string? StorageClass { get; private set; }
        public bool IsClosed { get; set; }
        public int Writes => _writes;

        int _writes;

        public Bucket()
        {
            using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                Url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
            }

            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = Listen();
        }

        public void Dispose() => _listener.Close();

        async Task Listen()
        {
            while (_listener.IsListening)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    _ = Task.Run(() => Answer(context));
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }
            }
        }

        async Task Answer(HttpListenerContext context)
        {
            var (request, response) = (context.Request, context.Response);
            var path = Uri.UnescapeDataString(request.RawUrl!.Split('?')[0]);
            var query = request.Url!.Query;
            var body = await Read(request);
            var (status, text) = (200, "");

            if (request.HttpMethod == "POST" && query.Contains("uploads", StringComparison.Ordinal))
            {
                StorageClass = request.Headers["x-amz-storage-class"];
                text = "<InitiateMultipartUploadResult><Bucket>test</Bucket><Key>k</Key><UploadId>u</UploadId></InitiateMultipartUploadResult>";
            }
            else if (request.QueryString["partNumber"] is { } part)
            {
                _parts[int.Parse(part, CultureInfo.InvariantCulture)] = body;
                Interlocked.Increment(ref _writes);
                response.Headers["ETag"] = $"\"{part}\"";
            }
            else if (request.HttpMethod == "DELETE")
            {
                _parts.Clear();
                status = 204;
            }
            else
            {
                // a whole file, or the last word on one in parts
                var whole = request.HttpMethod == "PUT";

                if (IsClosed || request.Headers["If-None-Match"] != "*")
                {
                    (status, text) = (403, "<Error><Code>AccessDenied</Code><Message>Access Denied</Message></Error>");
                }
                else if (!Objects.TryAdd(path, whole ? body : [.. _parts.OrderBy(p => p.Key).SelectMany(p => p.Value)]))
                {
                    (status, text) = (412, "<Error><Code>PreconditionFailed</Code><Message>It is there</Message></Error>");
                }
                else if (whole)
                {
                    StorageClass = request.Headers["x-amz-storage-class"];
                    Interlocked.Increment(ref _writes);
                    response.Headers["ETag"] = "\"1\"";
                }
                else
                {
                    text = "<CompleteMultipartUploadResult><Bucket>test</Bucket><Key>k</Key><ETag>\"1\"</ETag></CompleteMultipartUploadResult>";
                }
            }

            response.StatusCode = status;
            await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text));
            response.Close();
        }

        // what is sent comes in signed pieces: its length in hex and a signature, then the bytes
        static async Task<byte[]> Read(HttpListenerRequest request)
        {
            using var all = new MemoryStream();
            await request.InputStream.CopyToAsync(all);
            var bytes = all.ToArray();

            if (request.Headers["x-amz-decoded-content-length"] == null)
            {
                return bytes;
            }

            using var content = new MemoryStream();
            var at = 0;

            while (true)
            {
                var end = at + bytes.AsSpan(at).IndexOf("\r\n"u8);
                var length = int.Parse(Encoding.ASCII.GetString(bytes, at, end - at).Split(';')[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

                if (length == 0)
                {
                    return content.ToArray();
                }

                content.Write(bytes, end + 2, length);
                at = end + 2 + length + 2;
            }
        }
    }
}
