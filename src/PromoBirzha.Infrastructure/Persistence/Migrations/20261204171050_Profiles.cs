using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Profiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NewEmail",
                table: "one_time_tokens",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "blogger_profiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Niche = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    City = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    About = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_blogger_profiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_blogger_profiles_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "company_profiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Industry = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Website = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    City = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    About = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TypicalBudgetMinor = table.Column<long>(type: "bigint", nullable: true),
                    TypicalBudgetCurrency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_company_profiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_company_profiles_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "availability_intervals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    To = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_availability_intervals", x => x.Id);
                    table.CheckConstraint("ck_availability_order", "\"To\" >= \"From\"");
                    table.ForeignKey(
                        name: "FK_availability_intervals_blogger_profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "blogger_profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "blogger_channels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Platform = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Handle = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Subscribers = table.Column<long>(type: "bigint", nullable: false),
                    AverageViews = table.Column<long>(type: "bigint", nullable: true),
                    StatsPeriodDays = table.Column<int>(type: "integer", nullable: true),
                    StatsPostsCount = table.Column<int>(type: "integer", nullable: true),
                    StatsUpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StatsVerification = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OwnershipCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OwnershipStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OwnershipRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OwnershipReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OwnershipReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    OwnershipRejectReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_blogger_channels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_blogger_channels_blogger_profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "blogger_profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "channel_prices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PinHours = table.Column<int>(type: "integer", nullable: true),
                    KeepDays = table.Column<int>(type: "integer", nullable: true),
                    Note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_channel_prices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_channel_prices_blogger_channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "blogger_channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_availability_intervals_ProfileId_From",
                table: "availability_intervals",
                columns: new[] { "ProfileId", "From" });

            migrationBuilder.CreateIndex(
                name: "IX_blogger_channels_OwnershipStatus",
                table: "blogger_channels",
                column: "OwnershipStatus");

            migrationBuilder.CreateIndex(
                name: "IX_blogger_channels_ProfileId",
                table: "blogger_channels",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "ux_blogger_channels_verified_handle",
                table: "blogger_channels",
                columns: new[] { "Platform", "Handle" },
                unique: true,
                filter: "\"OwnershipStatus\" = 'Verified'");

            migrationBuilder.CreateIndex(
                name: "IX_blogger_profiles_UserId",
                table: "blogger_profiles",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_channel_prices_ChannelId_Format",
                table: "channel_prices",
                columns: new[] { "ChannelId", "Format" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_company_profiles_UserId",
                table: "company_profiles",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "availability_intervals");

            migrationBuilder.DropTable(
                name: "channel_prices");

            migrationBuilder.DropTable(
                name: "company_profiles");

            migrationBuilder.DropTable(
                name: "blogger_channels");

            migrationBuilder.DropTable(
                name: "blogger_profiles");

            migrationBuilder.DropColumn(
                name: "NewEmail",
                table: "one_time_tokens");
        }
    }
}
