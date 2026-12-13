using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BloggerGalleryAudienceIntro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Audience",
                table: "stats_reviews",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExampleUrl",
                table: "channel_prices",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<Guid[]>(
                name: "GalleryFileIds",
                table: "blogger_profiles",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<Guid>(
                name: "IntroVideoFileId",
                table: "blogger_profiles",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Audience",
                table: "blogger_channels",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AudienceUpdatedAt",
                table: "blogger_channels",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AudienceVerification",
                table: "blogger_channels",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Declared");

            migrationBuilder.CreateIndex(
                name: "IX_blogger_profiles_IntroVideoFileId",
                table: "blogger_profiles",
                column: "IntroVideoFileId");

            migrationBuilder.AddForeignKey(
                name: "FK_blogger_profiles_stored_files_IntroVideoFileId",
                table: "blogger_profiles",
                column: "IntroVideoFileId",
                principalTable: "stored_files",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_blogger_profiles_stored_files_IntroVideoFileId",
                table: "blogger_profiles");

            migrationBuilder.DropIndex(
                name: "IX_blogger_profiles_IntroVideoFileId",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "Audience",
                table: "stats_reviews");

            migrationBuilder.DropColumn(
                name: "ExampleUrl",
                table: "channel_prices");

            migrationBuilder.DropColumn(
                name: "GalleryFileIds",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "IntroVideoFileId",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "Audience",
                table: "blogger_channels");

            migrationBuilder.DropColumn(
                name: "AudienceUpdatedAt",
                table: "blogger_channels");

            migrationBuilder.DropColumn(
                name: "AudienceVerification",
                table: "blogger_channels");
        }
    }
}
