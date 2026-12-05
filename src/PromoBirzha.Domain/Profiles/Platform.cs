using System.Text.RegularExpressions;

namespace PromoBirzha.Domain.Profiles;

/// <summary>Площадки. Хранятся строкой; разрешена ли на них реклама — настройка рынка (Market:BlockedPlatforms).</summary>
public enum Platform
{
    Instagram = 1,
    TikTok = 2,
    YouTube = 3,
    Telegram = 4,
}

/// <summary>Рекламные форматы. Какие доступны на площадке — <see cref="PlatformRules.FormatsFor"/>.</summary>
public enum AdFormat
{
    /// <summary>Пост в ленте или в канале.</summary>
    Post = 1,

    /// <summary>Сторис (исчезает через сутки).</summary>
    Story = 2,

    /// <summary>Видео: Reels, ролик TikTok, интеграция в видео YouTube.</summary>
    Video = 3,
}

/// <summary>Что умеет каждая площадка и как выглядит адрес аккаунта на ней.</summary>
public static partial class PlatformRules
{
    private static readonly Dictionary<Platform, AdFormat[]> Formats = new()
    {
        [Platform.Instagram] = [AdFormat.Post, AdFormat.Story, AdFormat.Video],
        [Platform.TikTok] = [AdFormat.Video],
        [Platform.YouTube] = [AdFormat.Video],
        [Platform.Telegram] = [AdFormat.Post],
    };

    public static IReadOnlyList<AdFormat> FormatsFor(Platform platform) =>
        Formats.TryGetValue(platform, out var formats) ? formats : [];

    public static bool Supports(Platform platform, AdFormat format) => FormatsFor(platform).Contains(format);

    /// <summary>
    /// Имя аккаунта из того, что вставил человек: <c>@name</c>, <c>name</c> или ссылка
    /// (<c>https://t.me/name</c>, <c>instagram.com/name/</c>, <c>tiktok.com/@name</c>, <c>youtube.com/@name</c>).
    /// Возвращает имя в нижнем регистре или <c>null</c>, если это не похоже на аккаунт этой площадки.
    /// </summary>
    public static string? NormalizeHandle(Platform platform, string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var value = input.Trim();
        var url = UrlPrefix().Match(value);
        if (url.Success)
        {
            var host = url.Groups["host"].Value.ToLowerInvariant();
            if (!HostMatches(platform, host))
            {
                return null;
            }

            value = value[url.Length..];
            var cut = value.IndexOfAny(['/', '?', '#']);
            if (cut >= 0)
            {
                value = value[..cut];
            }
        }

        value = value.TrimStart('@').ToLowerInvariant();
        var pattern = platform switch
        {
            Platform.Telegram => TelegramHandle(),
            Platform.YouTube => YouTubeHandle(),
            _ => GenericHandle(),
        };

        return pattern.IsMatch(value) ? value : null;
    }

    public static string ProfileUrl(Platform platform, string handle) => platform switch
    {
        Platform.Instagram => $"https://www.instagram.com/{handle}/",
        Platform.TikTok => $"https://www.tiktok.com/@{handle}",
        Platform.YouTube => $"https://www.youtube.com/@{handle}",
        Platform.Telegram => $"https://t.me/{handle}",
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, null),
    };

    /// <summary>Ссылка на публикацию на этой площадке: https и домен площадки (для YouTube — и youtu.be).</summary>
    public static bool IsPublicationUrl(Platform platform, string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        return HostMatches(platform, host) || (platform == Platform.YouTube && host == "youtu.be");
    }

    private static bool HostMatches(Platform platform, string host) => platform switch
    {
        Platform.Instagram => host is "instagram.com" or "www.instagram.com",
        Platform.TikTok => host is "tiktok.com" or "www.tiktok.com" or "m.tiktok.com",
        Platform.YouTube => host is "youtube.com" or "www.youtube.com" or "m.youtube.com",
        Platform.Telegram => host is "t.me" or "telegram.me",
        _ => false,
    };

    [GeneratedRegex(@"^(?:https?://)?(?<host>[a-z0-9.-]+\.[a-z]{2,})/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlPrefix();

    // Telegram: 5–32 символа, латиница, цифры и подчёркивание.
    [GeneratedRegex("^[a-z][a-z0-9_]{4,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex TelegramHandle();

    [GeneratedRegex(@"^[a-z0-9_.\-]{3,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex YouTubeHandle();

    [GeneratedRegex(@"^[a-z0-9_.]{2,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex GenericHandle();
}
