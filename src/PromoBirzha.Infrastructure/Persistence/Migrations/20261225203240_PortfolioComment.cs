using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PortfolioComment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Caption",
                table: "portfolio_items",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(150)",
                oldMaxLength: 150);

            // Прежняя подпись по умолчанию у работ из сделок — не комментарий блогера (ADR 0046).
            migrationBuilder.Sql("""UPDATE portfolio_items SET "Caption" = '' WHERE "Caption" = 'Реклама через сайт' AND "OrderId" IS NOT NULL;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""UPDATE portfolio_items SET "Caption" = left("Caption", 150) WHERE length("Caption") > 150;""");

            migrationBuilder.AlterColumn<string>(
                name: "Caption",
                table: "portfolio_items",
                type: "character varying(150)",
                maxLength: 150,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);
        }
    }
}
