using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ad_reports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    Period = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Views = table.Column<int>(type: "integer", nullable: true),
                    RemindedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CorrectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ad_reports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ad_reports_orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_orders_PublishedAt",
                table: "orders",
                column: "PublishedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ad_reports_OrderId_Period",
                table: "ad_reports",
                columns: new[] { "OrderId", "Period" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ad_reports");

            migrationBuilder.DropIndex(
                name: "IX_orders_PublishedAt",
                table: "orders");
        }
    }
}
