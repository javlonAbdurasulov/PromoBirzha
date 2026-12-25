using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Application.Auth;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();

        builder.Property(u => u.Email).HasMaxLength(AuthValidation.EmailMaxLength).IsRequired();
        builder.HasIndex(u => u.Email).IsUnique();

        // Строки, созданные до входа через Google, — все с паролем.
        builder.Property(u => u.HasPassword).HasDefaultValue(true).HasSentinel(true);
        builder.Property(u => u.GoogleSubject).HasMaxLength(255);
        builder.HasIndex(u => u.GoogleSubject).IsUnique();

        builder.Property(u => u.PasswordHash).HasMaxLength(512).IsRequired();
        builder.Property(u => u.Role).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(u => u.TwoFactorSecret).HasMaxLength(1024);
        builder.Property(u => u.PendingTwoFactorSecret).HasMaxLength(1024);
        builder.Property(u => u.RecoveryCodeHashes).IsRequired();

        builder.Ignore(u => u.IsEmailConfirmed);
        builder.Ignore(u => u.IsStaff);
    }
}
