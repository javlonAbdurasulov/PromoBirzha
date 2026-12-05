using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Catalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateIndex(
                name: "ix_blogger_profiles_display_name_trgm",
                table: "blogger_profiles",
                column: "DisplayName")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_blogger_profiles_niche_trgm",
                table: "blogger_profiles",
                column: "Niche")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_blogger_channels_handle_trgm",
                table: "blogger_channels",
                column: "Handle")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_blogger_channels_platform",
                table: "blogger_channels",
                column: "Platform");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_blogger_profiles_display_name_trgm",
                table: "blogger_profiles");

            migrationBuilder.DropIndex(
                name: "ix_blogger_profiles_niche_trgm",
                table: "blogger_profiles");

            migrationBuilder.DropIndex(
                name: "ix_blogger_channels_handle_trgm",
                table: "blogger_channels");

            migrationBuilder.DropIndex(
                name: "ix_blogger_channels_platform",
                table: "blogger_channels");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
        }
    }
}
