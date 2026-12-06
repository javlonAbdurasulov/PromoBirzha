using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Util;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PromoBirzha.Infrastructure.Files;

/// <summary>Хранилище объектов. Файлы ходят мимо API: браузер кладёт и забирает их по коротким подписанным ссылкам.</summary>
public interface IObjectStorage
{
    Task<Uri> UploadUrlAsync(string key, string contentType, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<Uri> DownloadUrlAsync(string key, string contentType, string fileName, bool asAttachment, TimeSpan lifetime, CancellationToken cancellationToken);

    /// <summary>Размер объекта или null, если его нет.</summary>
    Task<long?> SizeAsync(string key, CancellationToken cancellationToken);

    Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken);

    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);

    Task EnsureBucketAsync(CancellationToken cancellationToken);
}

/// <summary>
/// S3 через AWS SDK (работает с MinIO и S3-совместимыми хранилищами провайдеров).
/// Два клиента: внутренний — для чтения и записи из API, публичный — только чтобы подписывать ссылки
/// на адрес, который видит браузер (подпись считается локально, сеть не нужна).
/// </summary>
internal sealed class S3ObjectStorage : IObjectStorage, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly AmazonS3Client _signer;
    private readonly string _bucket;
    private readonly Protocol _publicProtocol;

    public S3ObjectStorage(IOptions<StorageOptions> storage, IOptions<InfrastructureOptions> infrastructure)
    {
        var options = storage.Value;
        var internalUrl = infrastructure.Value.MinioEndpoint;
        var publicUrl = string.IsNullOrWhiteSpace(options.PublicUrl) ? internalUrl : options.PublicUrl;
        var credentials = new BasicAWSCredentials(options.AccessKey, options.SecretKey);
        _client = new AmazonS3Client(credentials, Config(internalUrl, options.Region));
        _signer = new AmazonS3Client(credentials, Config(publicUrl, options.Region));
        _bucket = options.Bucket;
        _publicProtocol = publicUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? Protocol.HTTP : Protocol.HTTPS;
    }

    public async Task<Uri> UploadUrlAsync(string key, string contentType, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var url = await _signer.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = _bucket,
            Key = key,
            Verb = HttpVerb.PUT,
            ContentType = contentType,
            Expires = DateTime.UtcNow.Add(lifetime),
            Protocol = _publicProtocol,
        });
        return new Uri(url);
    }

    public async Task<Uri> DownloadUrlAsync(string key, string contentType, string fileName, bool asAttachment, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(lifetime),
            Protocol = _publicProtocol,
        };
        request.ResponseHeaderOverrides = new ResponseHeaderOverrides
        {
            ContentType = contentType,
            ContentDisposition = ContentDisposition(fileName, asAttachment),
        };
        return new Uri(await _signer.GetPreSignedURLAsync(request));
    }

    public async Task<long?> SizeAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var metadata = await _client.GetObjectMetadataAsync(_bucket, key, cancellationToken);
            return metadata.ContentLength;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        var response = await _client.GetObjectAsync(_bucket, key, cancellationToken);
        return response.ResponseStream;
    }

    public Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken) =>
        _client.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = _bucket,
                Key = key,
                InputStream = content,
                ContentType = contentType,
                AutoCloseStream = false,
            },
            cancellationToken);

    public Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        _client.DeleteObjectAsync(_bucket, key, cancellationToken);

    public async Task EnsureBucketAsync(CancellationToken cancellationToken)
    {
        if (!await AmazonS3Util.DoesS3BucketExistV2Async(_client, _bucket))
        {
            await _client.PutBucketAsync(new PutBucketRequest { BucketName = _bucket }, cancellationToken);
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _signer.Dispose();
    }

    /// <summary>Имя файла для скачивания: ASCII-запасное и UTF-8 (RFC 6266), без кавычек и переводов строк.</summary>
    internal static string ContentDisposition(string fileName, bool asAttachment)
    {
        var ascii = new string(fileName.Select(c => c is >= ' ' and < (char)127 && c is not ('"' or '\\' or ';') ? c : '_').ToArray());
        return $"{(asAttachment ? "attachment" : "inline")}; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";
    }

    private static AmazonS3Config Config(string serviceUrl, string region) => new()
    {
        ServiceURL = serviceUrl,
        ForcePathStyle = true,
        AuthenticationRegion = region,
        // MinIO и S3-совместимые хранилища провайдеров не всегда понимают новые контрольные суммы SDK v4.
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        Timeout = TimeSpan.FromMinutes(5),
    };
}

/// <summary>
/// Создаёт бакет при старте — в фоне, не задерживая запуск API. Хранилище недоступно — пишем предупреждение;
/// загрузки начнут работать, когда оно появится и бакет создадут (следующий старт или вручную).
/// </summary>
internal sealed class StorageBootstrap(IObjectStorage storage, ILogger<StorageBootstrap> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await storage.EnsureBucketAsync(stoppingToken);
        }
        catch (Exception exception)
        {
            // Ошибка здесь не должна останавливать хост: ни при старте, ни когда хост уже гасят
            // (проверка бакета в SDK не принимает токен отмены и может завершиться после остановки).
            if (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Хранилище файлов недоступно при старте: бакет не проверен");
            }
        }
    }
}
