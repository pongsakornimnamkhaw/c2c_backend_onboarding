using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Onboarding.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBlockedTasksAndProgressReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "contact_name",
                table: "teams",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "contact_note",
                table: "teams",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "blocked_at",
                table: "plan_tasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "blocked_reason",
                table: "plan_tasks",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "blocked_waiting_team_id",
                table: "plan_tasks",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "progress_reviews",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    plan_id = table.Column<int>(type: "integer", nullable: false),
                    checkpoint = table.Column<string>(type: "text", nullable: false),
                    reviewer = table.Column<string>(type: "text", nullable: false),
                    criteria = table.Column<string>(type: "jsonb", nullable: false),
                    focus = table.Column<string>(type: "jsonb", nullable: false),
                    submitted_by = table.Column<string>(type: "text", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_progress_reviews", x => x.id);
                    table.ForeignKey(
                        name: "FK_progress_reviews_onboarding_plans_plan_id",
                        column: x => x.plan_id,
                        principalTable: "onboarding_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_plan_tasks_blocked_waiting_team_id",
                table: "plan_tasks",
                column: "blocked_waiting_team_id");

            migrationBuilder.CreateIndex(
                name: "IX_progress_reviews_plan_id_checkpoint_reviewer",
                table: "progress_reviews",
                columns: new[] { "plan_id", "checkpoint", "reviewer" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_plan_tasks_teams_blocked_waiting_team_id",
                table: "plan_tasks",
                column: "blocked_waiting_team_id",
                principalTable: "teams",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_plan_tasks_teams_blocked_waiting_team_id",
                table: "plan_tasks");

            migrationBuilder.DropTable(
                name: "progress_reviews");

            migrationBuilder.DropIndex(
                name: "IX_plan_tasks_blocked_waiting_team_id",
                table: "plan_tasks");

            migrationBuilder.DropColumn(
                name: "contact_name",
                table: "teams");

            migrationBuilder.DropColumn(
                name: "contact_note",
                table: "teams");

            migrationBuilder.DropColumn(
                name: "blocked_at",
                table: "plan_tasks");

            migrationBuilder.DropColumn(
                name: "blocked_reason",
                table: "plan_tasks");

            migrationBuilder.DropColumn(
                name: "blocked_waiting_team_id",
                table: "plan_tasks");
        }
    }
}
