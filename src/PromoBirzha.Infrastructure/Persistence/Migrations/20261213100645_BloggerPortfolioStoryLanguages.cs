using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BloggerPortfolioStoryLanguages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Audience",
                table: "blogger_profiles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Brands",
                table: "blogger_profiles",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "Languages",
                table: "blogger_profiles",
                type: "character varying(16)[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "NotAdvertising",
                table: "blogger_profiles",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkStyle",
                table: "blogger_profiles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "portfolio_items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Platform = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Caption = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Views = table.Column<long>(type: "bigint", nullable: true),
                    CoverFileId = table.Column<Guid>(type: "uuid", nullable: true),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    DealOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_portfolio_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_portfolio_items_blogger_profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "blogger_profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_portfolio_items_orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_portfolio_items_stored_files_CoverFileId",
                        column: x => x.CoverFileId,
                        principalTable: "stored_files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_blogger_profiles_languages",
                table: "blogger_profiles",
                column: "Languages")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_portfolio_items_CoverFileId",
                table: "portfolio_items",
                column: "CoverFileId");

            migrationBuilder.CreateIndex(
                name: "IX_portfolio_items_OrderId",
                table: "portfolio_items",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_portfolio_items_ProfileId_CreatedAt",
                table: "portfolio_items",
                columns: new[] { "ProfileId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_portfolio_items_ProfileId_OrderId",
                table: "portfolio_items",
                columns: new[] { "ProfileId", "OrderId" },
                unique: true,
                filter: "\"OrderId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "portfolio_items");

            migrationBuilder.DropIndex(
                name: "ix_blogger_profiles_languages",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "Audience",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "Brands",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "Languages",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "NotAdvertising",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "WorkStyle",
                table: "blogger_profiles");
        }
    }
}
