using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JobPilot.Storage.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class RunHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "jp_runs",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    RecurringJobId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: true),
                    Function = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    ScheduledFor = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FinishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DurationMs = table.Column<long>(type: "INTEGER", nullable: true),
                    Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                    Error = table.Column<string>(type: "TEXT", nullable: true),
                    ErrorStackTrace = table.Column<string>(type: "TEXT", nullable: true),
                    ArgumentsJson = table.Column<string>(type: "TEXT", nullable: true),
                    Worker = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ExecutionId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jp_runs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_jp_runs_CreatedAt",
                table: "jp_runs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_jp_runs_Provider_ScheduledFor",
                table: "jp_runs",
                columns: new[] { "Provider", "ScheduledFor" });

            migrationBuilder.CreateIndex(
                name: "IX_jp_runs_Provider_Status_FinishedAt",
                table: "jp_runs",
                columns: new[] { "Provider", "Status", "FinishedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_jp_runs_Provider_UpdatedAt",
                table: "jp_runs",
                columns: new[] { "Provider", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_jp_runs_RecurringJobId_ScheduledFor",
                table: "jp_runs",
                columns: new[] { "RecurringJobId", "ScheduledFor" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "jp_runs");
        }
    }
}
