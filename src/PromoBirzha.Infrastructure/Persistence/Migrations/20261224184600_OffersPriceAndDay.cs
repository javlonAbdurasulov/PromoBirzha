using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OffersPriceAndDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateOnly>(
                name: "PublishOn",
                table: "pitches",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AddColumn<Guid>(
                name: "OfferId",
                table: "pitches",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<DateOnly>(
                name: "PublishOn",
                table: "pitch_terms",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AlterColumn<long>(
                name: "BudgetMinor",
                table: "ad_tasks",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.CreateIndex(
                name: "IX_pitches_OfferId",
                table: "pitches",
                column: "OfferId");

            migrationBuilder.AddForeignKey(
                name: "FK_pitches_offers_OfferId",
                table: "pitches",
                column: "OfferId",
                principalTable: "offers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_pitches_offers_OfferId",
                table: "pitches");

            migrationBuilder.DropIndex(
                name: "IX_pitches_OfferId",
                table: "pitches");

            migrationBuilder.DropColumn(
                name: "OfferId",
                table: "pitches");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "PublishOn",
                table: "pitches",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateOnly>(
                name: "PublishOn",
                table: "pitch_terms",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "BudgetMinor",
                table: "ad_tasks",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}
