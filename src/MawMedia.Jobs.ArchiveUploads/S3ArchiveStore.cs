using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using Microsoft.Extensions.Options;

namespace MawMedia.Jobs.ArchiveUploads;

// every write says it is only for a name that is not taken (If-None-Match), which the bucket insists on: see
// deploy/README.md.  so whoever had the key could not replace what is there.
//
// https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-writes.html
internal sealed class S3ArchiveStore
    : IArchiveStore
{
    const string NOT_TAKEN = "*";
    const long MB = 1024 * 1024;

    // from here on in parts, each tried again by itself.  one request can have 5 GB at most
    const long LARGE_BYTES = 100 * MB;
    const long PART_BYTES = 64 * MB;

    readonly IAmazonS3 _client;
    readonly string _bucket;
    readonly S3StorageClass _storageClass;
    readonly long _largeBytes;

    public S3ArchiveStore(IAmazonS3 client, IOptions<ArchiveConfig> config)
        : this(client, config, LARGE_BYTES)
    {

    }

    internal S3ArchiveStore(IAmazonS3 client, IOptions<ArchiveConfig> config, long largeBytes)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(config);

        _client = client;
        _bucket = config.Value.Bucket;
        _storageClass = new S3StorageClass(config.Value.StorageClass);
        _largeBytes = largeBytes;
    }

    public Task Add(string key, FileInfo file, byte[] sha256, CancellationToken token) => UnlessThere(async () =>
    {
        if (file.Length < _largeBytes)
        {
            await _client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _bucket,
                Key = key,
                FilePath = file.FullName,
                // or it is guessed from a name that somebody chose
                ContentType = "application/octet-stream",
                StorageClass = _storageClass,
                // aws refuses it if this is not what arrived
                ChecksumSHA256 = Convert.ToBase64String(sha256),
                IfNoneMatch = NOT_TAKEN
            }, token);

            return;
        }

        // these have a checksum for each part instead, which the library sees to.  two at a time, as others
        // are using the line.  should it fail, it clears away the parts there are
        using var transfer = new TransferUtility(_client, new TransferUtilityConfig
        {
            ConcurrentServiceRequests = 2,
            MinSizeBeforePartUpload = _largeBytes
        });

        await transfer.UploadAsync(new TransferUtilityUploadRequest
        {
            BucketName = _bucket,
            Key = key,
            FilePath = file.FullName,
            ContentType = "application/octet-stream",
            StorageClass = _storageClass,
            PartSize = Math.Min(PART_BYTES, _largeBytes),
            IfNoneMatch = NOT_TAKEN
        }, token);
    });

    public Task Add(string key, byte[] content, CancellationToken token) => UnlessThere(async () =>
    {
        using var stream = new MemoryStream(content);

        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            InputStream = stream,
            ContentType = "application/json",
            // not as the file beside it, so that it can be read without waiting for two days
            IfNoneMatch = NOT_TAKEN
        }, token);
    });

    static async Task UnlessThere(Func<Task> add)
    {
        try
        {
            await add();
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            // what has this name is the same file, as the id of the upload is part of it
        }
    }
}
