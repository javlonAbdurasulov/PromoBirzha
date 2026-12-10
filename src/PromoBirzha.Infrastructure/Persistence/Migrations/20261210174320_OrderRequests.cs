using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CompanyPhone",
                table: "orders",
                type: "character varying(13)",
                maxLength: 13,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CustomerIsBlogger",
                table: "orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PayBy",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PaymentDue",
                table: "orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Topic",
                table: "orders",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                table: "company_profiles",
                type: "character varying(13)",
                maxLength: 13,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DailyLimit",
                table: "channel_prices",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                table: "blogger_profiles",
                type: "character varying(13)",
                maxLength: 13,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_orders_Status_PayBy",
                table: "orders",
                columns: new[] { "Status", "PayBy" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_orders_Status_PayBy",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "CompanyPhone",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "CustomerIsBlogger",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayBy",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PaymentDue",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "Topic",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "Phone",
                table: "company_profiles");

            migrationBuilder.DropColumn(
                name: "DailyLimit",
                table: "channel_prices");

            migrationBuilder.DropColumn(
                name: "Phone",
                table: "blogger_profiles");
        }
    }
}
