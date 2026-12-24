using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Orders;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class AdReportConfiguration : IEntityTypeConfiguration<AdReport>
{
    public void Configure(EntityTypeBuilder<AdReport> builder)
    {
        builder.ToTable("ad_reports");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Period).HasConversion<string>().HasMaxLength(8).IsRequired();
        builder.HasOne<Order>().WithMany().HasForeignKey(r => r.OrderId).OnDelete(DeleteBehavior.Cascade);

        // Одна цифра на срок; по этому же индексу два экземпляра API не напомнят дважды.
        builder.HasIndex(r => new { r.OrderId, r.Period }).IsUnique();
    }
}
