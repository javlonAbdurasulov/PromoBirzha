using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class UserConsentConfiguration : IEntityTypeConfiguration<UserConsent>
{
    public void Configure(EntityTypeBuilder<UserConsent> builder)
    {
        builder.ToTable("user_consents");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.Document).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(c => c.Version).HasMaxLength(UserConsent.VersionMaxLength).IsRequired();
        builder.Property(c => c.IpAddress).HasMaxLength(Session.IpAddressMaxLength);

        // Согласия — юридический след: при удалении пользователя их нельзя потерять молча.
        builder.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.UserId);
    }
}
