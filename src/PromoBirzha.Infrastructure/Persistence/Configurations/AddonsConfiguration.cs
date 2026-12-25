using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PromoBirzha.Domain.Orders;
using PromoBirzha.Domain.Profiles;
using PromoBirzha.Domain.Users;

namespace PromoBirzha.Infrastructure.Persistence.Configurations;

internal sealed class OrderAddonConfiguration : IEntityTypeConfiguration<OrderAddon>
{
    public void Configure(EntityTypeBuilder<OrderAddon> builder)
    {
        builder.ToTable("order_addons", t => t.HasCheckConstraint("ck_order_addons_amount", "\"AmountMinor\" > 0"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Side).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(a => a.Text).HasMaxLength(OrderAddon.TextMaxLength).IsRequired();
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(a => a.Version).IsRowVersion();
        builder.HasOne<Order>().WithMany().HasForeignKey(a => a.OrderId).OnDelete(DeleteBehavior.Cascade);

        // Повтор того же запроса не создаёт второй доп.
        builder.HasIndex(a => new { a.OrderId, a.Side, a.RequestId }).IsUnique();
    }
}

internal sealed class PersonalPriceConfiguration : IEntityTypeConfiguration<PersonalPrice>
{
    public void Configure(EntityTypeBuilder<PersonalPrice> builder)
    {
        builder.ToTable("personal_prices", t => t.HasCheckConstraint("ck_personal_prices_amount", "\"AmountMinor\" > 0"));
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Format).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(p => p.CurrencyCode).HasMaxLength(3).IsRequired();
        builder.Ignore(p => p.Price);
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.BloggerUserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(p => p.CustomerUserId).OnDelete(DeleteBehavior.Cascade);

        // Площадку удалили — цен на неё больше нет.
        builder.HasOne<BloggerChannel>().WithMany().HasForeignKey(p => p.ChannelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.CustomerUserId, p.ChannelId, p.Format }).IsUnique();
        builder.HasIndex(p => p.BloggerUserId);
    }
}
