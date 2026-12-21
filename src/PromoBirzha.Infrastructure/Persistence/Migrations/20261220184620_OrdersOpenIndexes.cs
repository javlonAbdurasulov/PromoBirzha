using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrdersOpenIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_orders_open_blogger",
                table: "orders",
                column: "BloggerUserId",
                filter: "\"Status\" IN ('AwaitingBlogger', 'AwaitingPayment', 'Accepted', 'Published', 'Disputed')");

            migrationBuilder.CreateIndex(
                name: "ix_orders_open_company",
                table: "orders",
                column: "CompanyUserId",
                filter: "\"Status\" IN ('AwaitingBlogger', 'AwaitingPayment', 'Accepted', 'Published', 'Disputed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_orders_open_blogger",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ix_orders_open_company",
                table: "orders");
        }
    }
}
