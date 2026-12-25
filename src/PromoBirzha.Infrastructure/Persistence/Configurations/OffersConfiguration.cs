using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Offers;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class OfferConfiguration : IEntityTypeConfiguration<Offer>
{
    public void Configure(EntityTypeBuilder<Offer> builder)
    {
        builder.ToTable("offers");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Kind).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(o => o.Title).HasMaxLength(Offer.TitleMaxLength).IsRequired();
        builder.Property(o => o.Text).HasMaxLength(Offer.TextMaxLength).IsRequired();
        builder.Property(o => o.Currency).HasMaxLength(3);
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(o => o.DeclineReason).HasMaxLength(Offer.ReasonMaxLength);
        builder.Property(o => o.Version).IsRowVersion();
        builder.Ignore(o => o.Budget);

        builder.HasOne<User>().WithMany().HasForeignKey(o => o.CompanyUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(o => o.BloggerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CompanyProfile>().WithMany().HasForeignKey(o => o.CompanyProfileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BloggerProfile>().WithMany().HasForeignKey(o => o.BloggerProfileId).OnDelete(DeleteBehavior.Restrict);

        // Повтор того же запроса возвращает то же предложение.
        builder.HasIndex(o => new { o.CompanyUserId, o.RequestId }).IsUnique();

        // Списки обеих сторон и лимит в день.
        builder.HasIndex(o => new { o.CompanyUserId, o.CreatedAt });
        builder.HasIndex(o => new { o.BloggerUserId, o.CreatedAt });
    }
}

internal sealed class OfferMessageConfiguration : IEntityTypeConfiguration<OfferMessage>
{
    public void Configure(EntityTypeBuilder<OfferMessage> builder)
    {
        builder.ToTable("offer_messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Text).HasMaxLength(OfferMessage.MaxLength).IsRequired();
        builder.HasOne<Offer>().WithMany().HasForeignKey(m => m.OfferId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(m => m.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(m => new { m.OfferId, m.CreatedAt });
        builder.HasIndex(m => new { m.AuthorUserId, m.ClientId }).IsUnique();
    }
}

internal sealed class PitchConfiguration : IEntityTypeConfiguration<Pitch>
{
    public void Configure(EntityTypeBuilder<Pitch> builder)
    {
        builder.ToTable("pitches");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Platform).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.Handle).HasMaxLength(64).IsRequired();
        builder.Property(p => p.Format).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.Title).HasMaxLength(Pitch.TitleMaxLength).IsRequired();
        builder.Property(p => p.Text).HasMaxLength(Pitch.TextMaxLength).IsRequired();
        builder.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        builder.Property(p => p.NamedBy).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.ClosedBy).HasConversion<string>().HasMaxLength(16);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.DeclineReason).HasMaxLength(Pitch.MessageMaxLength);
        builder.Property(p => p.Version).IsRowVersion();
        builder.Ignore(p => p.Price);

        builder.HasOne<User>().WithMany().HasForeignKey(p => p.CompanyUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.BloggerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CompanyProfile>().WithMany().HasForeignKey(p => p.CompanyProfileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BloggerProfile>().WithMany().HasForeignKey(p => p.BloggerProfileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Offer>().WithMany().HasForeignKey(p => p.OfferId).OnDelete(DeleteBehavior.Restrict);

        builder.OwnsMany(p => p.History, terms =>
        {
            terms.ToTable("pitch_terms");
            terms.WithOwner().HasForeignKey(t => t.PitchId);
            terms.HasKey(t => new { t.PitchId, t.Round });
            terms.Property(t => t.Round).ValueGeneratedNever();
            terms.Property(t => t.Side).HasConversion<string>().HasMaxLength(16).IsRequired();
            terms.Property(t => t.Message).HasMaxLength(Pitch.MessageMaxLength);
        });
        builder.Navigation(p => p.History).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Повтор того же запроса возвращает то же предложение.
        builder.HasIndex(p => new { p.BloggerUserId, p.RequestId }).IsUnique();
        builder.HasIndex(p => new { p.BloggerUserId, p.CreatedAt });
        builder.HasIndex(p => new { p.CompanyUserId, p.CreatedAt });
    }
}
