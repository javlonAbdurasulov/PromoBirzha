using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Files : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LogoFileId",
                table: "company_profiles",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AvatarFileId",
                table: "blogger_profiles",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CoverFileId",
                table: "blogger_profiles",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "stats_reviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    BloggerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Subscribers = table.Column<long>(type: "bigint", nullable: false),
                    AverageViews = table.Column<long>(type: "bigint", nullable: true),
                    PeriodDays = table.Column<int>(type: "integer", nullable: true),
                    PostsCount = table.Column<int>(type: "integer", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    RejectReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stats_reviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_stats_reviews_blogger_channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "blogger_channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stored_files",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Purpose = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    FileName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DeclaredSize = table.Column<long>(type: "bigint", nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: true),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RejectReason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UploadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReadyAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AttachedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AttachedTo = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stored_files", x => x.Id);
                    table.ForeignKey(
                        name: "FK_stored_files_users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_company_profiles_LogoFileId",
                table: "company_profiles",
                column: "LogoFileId");

            migrationBuilder.CreateIndex(
                name: "IX_blogger_profiles_AvatarFileId",
                table: "blogger_profiles",
                column: "AvatarFileId");

            migrationBuilder.CreateIndex(
                name: "IX_blogger_profiles_CoverFileId",
                table: "blogger_profiles",
                column: "CoverFileId");

            migrationBuilder.CreateIndex(
                name: "IX_stats_reviews_ChannelId_CreatedAt",
                table: "stats_reviews",
                columns: new[] { "ChannelId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_stats_reviews_queue",
                table: "stats_reviews",
                column: "CreatedAt",
                filter: "\"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ux_stats_reviews_pending",
                table: "stats_reviews",
                column: "ChannelId",
                unique: true,
                filter: "\"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_stored_files_AttachedTo",
                table: "stored_files",
                column: "AttachedTo",
                filter: "\"AttachedTo\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_stored_files_orphans",
                table: "stored_files",
                column: "CreatedAt",
                filter: "\"AttachedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_stored_files_OwnerUserId_CreatedAt",
                table: "stored_files",
                columns: new[] { "OwnerUserId", "CreatedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_blogger_profiles_stored_files_AvatarFileId",
                table: "blogger_profiles",
                column: "AvatarFileId",
                principalTable: "stored_files",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_blogger_profiles_stored_files_CoverFileId",
                table: "blogger_profiles",
                column: "CoverFileId",
                principalTable: "stored_files",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_company_profiles_stored_files_LogoFileId",
                table: "company_profiles",
                column: "LogoFileId",
                principalTable: "stored_files",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_blogger_profiles_stored_files_AvatarFileId",
                table: "blogger_profiles");

            migrationBuilder.DropForeignKey(
                name: "FK_blogger_profiles_stored_files_CoverFileId",
                table: "blogger_profiles");

            migrationBuilder.DropForeignKey(
                name: "FK_company_profiles_stored_files_LogoFileId",
                table: "company_profiles");

            migrationBuilder.DropTable(
                name: "stats_reviews");

            migrationBuilder.DropTable(
                name: "stored_files");

            migrationBuilder.DropIndex(
                name: "IX_company_profiles_LogoFileId",
                table: "company_profiles");

            migrationBuilder.DropIndex(
                name: "IX_blogger_profiles_AvatarFileId",
                table: "blogger_profiles");

            migrationBuilder.DropIndex(
                name: "IX_blogger_profiles_CoverFileId",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "LogoFileId",
                table: "company_profiles");

            migrationBuilder.DropColumn(
                name: "AvatarFileId",
                table: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "CoverFileId",
                table: "blogger_profiles");
        }
    }
}
