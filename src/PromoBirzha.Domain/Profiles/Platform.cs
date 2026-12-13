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
    public static string? NormalizeHandle(Platform platform, string? input) => ParseHandle(platform, input).Handle;

    /// <summary>
    /// Что именно не так с адресом аккаунта — человеческим текстом для поля формы.
    /// Тот же разбор, что в <see cref="NormalizeHandle"/>; для верного адреса — <c>null</c>.
    /// </summary>
    public static string? DescribeHandleProblem(Platform platform, string? input)
    {
        var (handle, problem) = ParseHandle(platform, input);
        if (handle is not null)
        {
            return null;
        }

        var name = PlatformName(platform);
        return problem switch
        {
            HandleProblem.Empty => $"Вставьте ссылку на аккаунт {name} или его имя.",
            HandleProblem.ForeignHost => $"Это ссылка не на {name}. Выберите другую площадку или вставьте ссылку на аккаунт {name}.",
            HandleProblem.YouTubeChannelId => "Нужна ссылка с именем канала: youtube.com/@имя. Её видно на странице канала под названием.",
            HandleProblem.Spaces => "В имени аккаунта не бывает пробелов. Проверьте, не исправил ли телефон текст сам.",
            _ => platform switch
            {
                Platform.Telegram => "Имя канала Telegram — от 5 до 32 знаков: латинские буквы, цифры и _. Например: t.me/tashkent_food.",
                Platform.YouTube => "Имя канала YouTube — от 3 до 30 знаков: латинские буквы, цифры, точка, _ и -. Например: youtube.com/@tashkent_food.",
                _ => $"Имя аккаунта {name} — от 2 до 30 знаков: латинские буквы, цифры, точка и _. Например: @tashkent_food.",
            },
        };
    }

    private enum HandleProblem
    {
        None,
        Empty,
        ForeignHost,
        YouTubeChannelId,
        Spaces,
        Pattern,
    }

    private static string PlatformName(Platform platform) => platform switch
    {
        Platform.Instagram => "Instagram",
        Platform.TikTok => "TikTok",
        Platform.YouTube => "YouTube",
        Platform.Telegram => "Telegram",
        _ => "площадки",
    };

    private static (string? Handle, HandleProblem Problem) ParseHandle(Platform platform, string? input)
    {
        // Невидимые знаки приходят при копировании из приложений (Telegram, Instagram): их не видно, но имя не совпадает.
        var value = Invisible().Replace(input ?? string.Empty, string.Empty).Trim();
        if (value.Length == 0)
        {
            return (null, HandleProblem.Empty);
        }

        var url = UrlPrefix().Match(value);
        if (url.Success)
        {
            var host = url.Groups["host"].Value.ToLowerInvariant();
            if (!HostMatches(platform, host))
            {
                return (null, HandleProblem.ForeignHost);
            }

            var segments = value[url.Length..].Split(['?', '#'], 2)[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
            value = segments.FirstOrDefault() ?? string.Empty;

            // t.me/s/name — веб-просмотр канала; youtube.com/c/name и /user/name — старые адреса с именем.
            if ((platform == Platform.Telegram && value == "s") || (platform == Platform.YouTube && value is "c" or "user"))
            {
                value = segments.ElementAtOrDefault(1) ?? string.Empty;
            }
            else if (platform == Platform.YouTube && value == "channel")
            {
                // youtube.com/channel/UC… — служебный номер канала, а не имя.
                return (null, HandleProblem.YouTubeChannelId);
            }
        }

        value = value.TrimStart('@').ToLowerInvariant();
        if (value.Any(char.IsWhiteSpace))
        {
            return (null, HandleProblem.Spaces);
        }

        var pattern = platform switch
        {
            Platform.Telegram => TelegramHandle(),
            Platform.YouTube => YouTubeHandle(),
            _ => GenericHandle(),
        };

        return pattern.IsMatch(value) ? (value, HandleProblem.None) : (null, HandleProblem.Pattern);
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

    /// <summary>Площадка, на которой лежит публикация по этой ссылке; null — не ссылка на пост одной из площадок.</summary>
    public static Platform? PlatformOfPublication(string? value) =>
        Enum.GetValues<Platform>().Cast<Platform?>().FirstOrDefault(platform => IsPublicationUrl(platform!.Value, value));

    private static bool HostMatches(Platform platform, string host) => platform switch
    {
        Platform.Instagram => host is "instagram.com" or "www.instagram.com",
        // vm. и vt. — короткие ссылки «Поделиться» из приложения TikTok.
        Platform.TikTok => host is "tiktok.com" or "www.tiktok.com" or "m.tiktok.com" or "vm.tiktok.com" or "vt.tiktok.com",
        Platform.YouTube => host is "youtube.com" or "www.youtube.com" or "m.youtube.com",
        Platform.Telegram => host is "t.me" or "telegram.me",
        _ => false,
    };

    [GeneratedRegex("[\u00AD\u200B-\u200F\u202A-\u202E\u2060\uFEFF]", RegexOptions.CultureInvariant)]
    private static partial Regex Invisible();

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
