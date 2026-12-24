using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class SavedBloggerConfiguration : IEntityTypeConfiguration<SavedBlogger>
{
    public void Configure(EntityTypeBuilder<SavedBlogger> builder)
    {
        builder.ToTable("saved_bloggers");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<BloggerProfile>().WithMany().HasForeignKey(s => s.BloggerProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.UserId, s.BloggerProfileId }).IsUnique();
    }
}
