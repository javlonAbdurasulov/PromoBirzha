using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Свободные даты у каждой площадки свои (ADR 0033). Миграция модели (столбец <c>ChannelId</c>) создаётся командой
    /// <c>dotnet ef migrations add ChannelFreeDays</c>; у старых периодов там <c>ChannelId</c> — пустой Guid. Здесь они
    /// копируются на каждую площадку профиля, а пустые удаляются: блогер ничего не теряет, даты были «для всех площадок».
    /// Написана вручную и модель не меняет — поэтому без Designer-файла. Дата в имени — после миграции модели.
    /// На пустой базе (тесты) ничего не делает.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261231120000_ChannelFreeDaysCopy")]
    public partial class ChannelFreeDaysCopy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO availability_intervals ("Id", "ProfileId", "ChannelId", "From", "To")
                SELECT gen_random_uuid(), a."ProfileId", c."Id", a."From", a."To"
                  FROM availability_intervals a
                  JOIN blogger_channels c ON c."ProfileId" = a."ProfileId"
                 WHERE a."ChannelId" = '00000000-0000-0000-0000-000000000000';

                DELETE FROM availability_intervals WHERE "ChannelId" = '00000000-0000-0000-0000-000000000000';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Обратно не склеиваем: даты площадок остаются как есть, откат миграции модели уберёт столбец.
        }
    }
}
