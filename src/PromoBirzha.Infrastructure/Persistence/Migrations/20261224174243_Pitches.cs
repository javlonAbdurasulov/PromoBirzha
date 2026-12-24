using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Pitches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PitchId",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "pitches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    BloggerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    BloggerProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Platform = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Handle = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    KeepDays = table.Column<int>(type: "integer", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PriceMinor = table.Column<long>(type: "bigint", nullable: false),
                    PublishOn = table.Column<DateOnly>(type: "date", nullable: false),
                    NamedBy = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Round = table.Column<int>(type: "integer", nullable: false),
                    RespondBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ClosedBy = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    DeclineReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pitches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_pitches_blogger_profiles_BloggerProfileId",
                        column: x => x.BloggerProfileId,
                        principalTable: "blogger_profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pitches_company_profiles_CompanyProfileId",
                        column: x => x.CompanyProfileId,
                        principalTable: "company_profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pitches_users_BloggerUserId",
                        column: x => x.BloggerUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pitches_users_CompanyUserId",
                        column: x => x.CompanyUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pitch_terms",
                columns: table => new
                {
                    PitchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Round = table.Column<int>(type: "integer", nullable: false),
                    Side = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    PriceMinor = table.Column<long>(type: "bigint", nullable: false),
                    PublishOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Message = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pitch_terms", x => new { x.PitchId, x.Round });
                    table.ForeignKey(
                        name: "FK_pitch_terms_pitches_PitchId",
                        column: x => x.PitchId,
                        principalTable: "pitches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_orders_PitchId",
                table: "orders",
                column: "PitchId");

            migrationBuilder.CreateIndex(
                name: "IX_pitches_BloggerProfileId",
                table: "pitches",
                column: "BloggerProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_pitches_BloggerUserId_CreatedAt",
                table: "pitches",
                columns: new[] { "BloggerUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_pitches_BloggerUserId_RequestId",
                table: "pitches",
                columns: new[] { "BloggerUserId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pitches_CompanyProfileId",
                table: "pitches",
                column: "CompanyProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_pitches_CompanyUserId_CreatedAt",
                table: "pitches",
                columns: new[] { "CompanyUserId", "CreatedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_orders_pitches_PitchId",
                table: "orders",
                column: "PitchId",
                principalTable: "pitches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_pitches_PitchId",
                table: "orders");

            migrationBuilder.DropTable(
                name: "pitch_terms");

            migrationBuilder.DropTable(
                name: "pitches");

            migrationBuilder.DropIndex(
                name: "IX_orders_PitchId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PitchId",
                table: "orders");
        }
    }
}
