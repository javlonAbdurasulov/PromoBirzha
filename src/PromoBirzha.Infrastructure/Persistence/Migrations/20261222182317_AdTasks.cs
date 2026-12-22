using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TaskId",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ad_tasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompanyProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Brief = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Topic = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Platform = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    BloggersNeeded = table.Column<int>(type: "integer", nullable: false),
                    BudgetMinor = table.Column<long>(type: "bigint", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    KeepDays = table.Column<int>(type: "integer", nullable: true),
                    PublishBy = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ad_tasks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ad_tasks_company_profiles_CompanyProfileId",
                        column: x => x.CompanyProfileId,
                        principalTable: "company_profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ad_tasks_users_CompanyUserId",
                        column: x => x.CompanyUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "task_replies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    BloggerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    BloggerProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Handle = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PriceMinor = table.Column<long>(type: "bigint", nullable: false),
                    PublishOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_replies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_task_replies_ad_tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "ad_tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_task_replies_blogger_profiles_BloggerProfileId",
                        column: x => x.BloggerProfileId,
                        principalTable: "blogger_profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_task_replies_orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_task_replies_users_BloggerUserId",
                        column: x => x.BloggerUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_orders_TaskId",
                table: "orders",
                column: "TaskId");

            migrationBuilder.CreateIndex(
                name: "IX_ad_tasks_CompanyProfileId",
                table: "ad_tasks",
                column: "CompanyProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ad_tasks_CompanyUserId_RequestId",
                table: "ad_tasks",
                columns: new[] { "CompanyUserId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ad_tasks_open",
                table: "ad_tasks",
                column: "CreatedAt",
                filter: "\"Status\" = 'Open'");

            migrationBuilder.CreateIndex(
                name: "IX_task_replies_BloggerProfileId",
                table: "task_replies",
                column: "BloggerProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_task_replies_BloggerUserId_CreatedAt",
                table: "task_replies",
                columns: new[] { "BloggerUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_task_replies_OrderId",
                table: "task_replies",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_task_replies_TaskId_BloggerProfileId",
                table: "task_replies",
                columns: new[] { "TaskId", "BloggerProfileId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_orders_ad_tasks_TaskId",
                table: "orders",
                column: "TaskId",
                principalTable: "ad_tasks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_ad_tasks_TaskId",
                table: "orders");

            migrationBuilder.DropTable(
                name: "task_replies");

            migrationBuilder.DropTable(
                name: "ad_tasks");

            migrationBuilder.DropIndex(
                name: "IX_orders_TaskId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "TaskId",
                table: "orders");
        }
    }
}
