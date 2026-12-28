using System.Collections.Concurrent;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Platform;

public class MinioObjectStorageService : IObjectStorageService
{
    private readonly IAmazonS3 _client;
    private readonly ObjectStorageOptions _options;
    private readonly ConcurrentDictionary<string, bool> _ensuredBuckets = new(StringComparer.Ordinal);

    public MinioObjectStorageService(IAmazonS3 client, IOptions<ObjectStorageOptions>? options = null)
    {
        _client = client;
        _options = options?.Value ?? new ObjectStorageOptions();
    }

    public async Task<string> UploadAsync(string bucket, string key, byte[] content, string contentType, CancellationToken ct)
    {
        await EnsureBucketExistsAsync(bucket, ct);

        using var stream = new MemoryStream(content);
        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = stream,
            ContentType = contentType
        }, ct);

        return $"{bucket}/{key}";
    }

    public async Task<StoredObject?> GetAsync(string bucket, string key, CancellationToken ct)
    {
        try
        {
            var response = await _client.GetObjectAsync(new GetObjectRequest
            {
                BucketName = bucket,
                Key = key
            }, ct);

            using var memoryStream = new MemoryStream();
            await response.ResponseStream.CopyToAsync(memoryStream, ct);
            return new StoredObject(memoryStream.ToArray(), response.Headers.ContentType);
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchKey" or "NotFound" || ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string bucket, string key, CancellationToken ct)
    {
        try
        {
            await _client.DeleteObjectAsync(new DeleteObjectRequest
            {
                BucketName = bucket,
                Key = key
            }, ct);
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchKey" or "NotFound" || ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // Already absent; safe for compensating cleanup.
        }
    }

    public async Task EnsureBucketsAsync(CancellationToken ct = default)
    {
        string[] buckets =
        [
            _options.MediaBucket,
            _options.BackupsBucket,
            _options.DocumentsBucket
        ];

        foreach (var bucket in buckets.Where(b => !string.IsNullOrWhiteSpace(b)).Distinct(StringComparer.Ordinal))
        {
            await EnsureBucketExistsAsync(bucket, ct);
        }
    }

    private async Task EnsureBucketExistsAsync(string bucket, CancellationToken ct)
    {
        if (_ensuredBuckets.ContainsKey(bucket))
        {
            return;
        }

        try
        {
            await _client.PutBucketAsync(new PutBucketRequest { BucketName = bucket }, ct);
            _ensuredBuckets[bucket] = true;
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
        {
            _ensuredBuckets[bucket] = true;
        }
    }
}
