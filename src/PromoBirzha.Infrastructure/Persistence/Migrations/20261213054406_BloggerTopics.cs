using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BloggerTopics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "Topics",
                table: "blogger_profiles",
                type: "character varying(16)[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.CreateIndex(
                name: "ix_blogger_profiles_topics",
                table: "blogger_profiles",
                column: "Topics")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_blogger_profiles_topics",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "Topics",
                table: "blogger_profiles");
        }
    }
}
