using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Net.Http.Headers;

namespace PromoBirzha.Api.Http;

/// <summary>
/// Публичные ответы — каталог, его фильтры, профиль блогера, отзывы, правила рынка, подборки главной — одинаковы для всех,
/// поэтому их сжимаем (Brotli или gzip) и отдаём «304, не менялось» по ETag (ADR 0027).
/// Ответы кабинета не трогаем: сжатие ответов с личными данными по HTTPS открывает атаки вида BREACH.
/// </summary>
public static class PublicReads
{
    public static IServiceCollection AddPublicReads(this IServiceCollection services)
    {
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ["application/json"];
        });

        // Fastest: JSON всё равно сжимается в разы, а на ответ уходят доли миллисекунды.
        services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
        return services;
    }

    public static IApplicationBuilder UsePublicReads(this IApplicationBuilder app) =>
        app.UseWhen(IsPublicRead, branch =>
        {
            branch.UseResponseCompression();
            branch.UseMiddleware<ETagMiddleware>();
        });

    /// <summary>
    /// Только чтение и только адреса, ответ которых не зависит от того, кто спрашивает.
    /// «/api/bloggers» (публичный профиль) — не то же, что «/api/blogger» (кабинет): сравнение по сегментам.
    /// </summary>
    public static bool IsPublicRead(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        var path = context.Request.Path;
        return path.StartsWithSegments("/api/catalog", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/bloggers", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/market", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/stats", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// ETag по содержимому ответа. Браузер хранит ответ и при следующем запросе присылает If-None-Match;
/// если данные те же — короткий 304 без тела, браузер берёт сохранённое. «no-cache» — не показывать
/// сохранённое без проверки: цены и свободные дни должны быть свежими.
/// ETag слабый (W/): сжатый и несжатый ответ — одни и те же данные.
/// </summary>
internal sealed class ETagMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var original = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = original;
        }

        if (context.Response.StatusCode != StatusCodes.Status200OK || buffer.Length == 0)
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(original, context.RequestAborted);
            return;
        }

        var hash = SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        var etag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(hash.AsSpan(0, 16))}\"", isWeak: true);
        var headers = context.Response.GetTypedHeaders();
        headers.ETag = etag;
        context.Response.Headers.CacheControl = "no-cache";

        var ifNoneMatch = context.Request.GetTypedHeaders().IfNoneMatch;
        if (ifNoneMatch.Any(candidate => candidate.Compare(etag, useStrongComparison: false)))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            context.Response.ContentLength = null;
            context.Response.ContentType = null;
            return;
        }

        context.Response.ContentLength = buffer.Length;
        buffer.Position = 0;
        await buffer.CopyToAsync(original, context.RequestAborted);
    }
}
