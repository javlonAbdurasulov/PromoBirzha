using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Profiles;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

/// <summary>
/// Аудитория аккаунта (ADR 0030) — одним jsonb: доли, возрасты и города читаются и пишутся только вместе,
/// искать по ним не нужно. Замена значения целиком — EF видит изменение по новому экземпляру.
/// </summary>
internal static class AudienceJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static PropertyBuilder<ChannelAudience?> AsAudienceJson(this PropertyBuilder<ChannelAudience?> property) =>
        property
            .HasConversion(
                audience => Serialize(audience!),
                json => Deserialize(json))
            .HasColumnType("jsonb");

    private static string Serialize(ChannelAudience audience) => JsonSerializer.Serialize(audience, Options);

    private static ChannelAudience? Deserialize(string json) => JsonSerializer.Deserialize<ChannelAudience>(json, Options);
}
