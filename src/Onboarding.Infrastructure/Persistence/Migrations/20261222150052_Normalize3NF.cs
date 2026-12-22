using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Onboarding.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Normalize3NF : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_plan_tasks_assignee_code_status",
                table: "plan_tasks");

            migrationBuilder.DropColumn(
                name: "template_version",
                table: "onboarding_plans");

            migrationBuilder.RenameColumn(
                name: "assignee_code",
                table: "template_tasks",
                newName: "assignee_type");

            migrationBuilder.RenameColumn(
                name: "assignee_code",
                table: "plan_tasks",
                newName: "assignee_type");

            migrationBuilder.DropColumn(
                name: "manager_email",
                table: "new_hires");

            migrationBuilder.AddColumn<string>(
                name: "authentik_sub",
                table: "new_hires",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "assignee_team_id",
                table: "template_tasks",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "assignee_team_id",
                table: "plan_tasks",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_template_tasks_assignee_team_id",
                table: "template_tasks",
                column: "assignee_team_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_template_tasks_assignee_team",
                table: "template_tasks",
                sql: "(assignee_type = 'team' AND assignee_team_id IS NOT NULL) OR (assignee_type <> 'team' AND assignee_team_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_plan_tasks_assignee_team_id",
                table: "plan_tasks",
                column: "assignee_team_id");

            migrationBuilder.CreateIndex(
                name: "IX_plan_tasks_assignee_type_assignee_team_id_status",
                table: "plan_tasks",
                columns: new[] { "assignee_type", "assignee_team_id", "status" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_plan_tasks_assignee_team",
                table: "plan_tasks",
                sql: "(assignee_type = 'team' AND assignee_team_id IS NOT NULL) OR (assignee_type <> 'team' AND assignee_team_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_new_hires_authentik_sub",
                table: "new_hires",
                column: "authentik_sub",
                unique: true,
                filter: "authentik_sub IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_new_hires_company_email",
                table: "new_hires",
                column: "company_email",
                unique: true,
                filter: "company_email IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_plan_tasks_teams_assignee_team_id",
                table: "plan_tasks",
                column: "assignee_team_id",
                principalTable: "teams",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_template_tasks_teams_assignee_team_id",
                table: "template_tasks",
                column: "assignee_team_id",
                principalTable: "teams",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_plan_tasks_teams_assignee_team_id",
                table: "plan_tasks");

            migrationBuilder.DropForeignKey(
                name: "FK_template_tasks_teams_assignee_team_id",
                table: "template_tasks");

            migrationBuilder.DropIndex(
                name: "IX_template_tasks_assignee_team_id",
                table: "template_tasks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_template_tasks_assignee_team",
                table: "template_tasks");

            migrationBuilder.DropIndex(
                name: "IX_plan_tasks_assignee_team_id",
                table: "plan_tasks");

            migrationBuilder.DropIndex(
                name: "IX_plan_tasks_assignee_type_assignee_team_id_status",
                table: "plan_tasks");

            migrationBuilder.DropCheckConstraint(
                name: "ck_plan_tasks_assignee_team",
                table: "plan_tasks");

            migrationBuilder.DropIndex(
                name: "IX_new_hires_authentik_sub",
                table: "new_hires");

            migrationBuilder.DropIndex(
                name: "IX_new_hires_company_email",
                table: "new_hires");

            migrationBuilder.DropColumn(
                name: "assignee_team_id",
                table: "template_tasks");

            migrationBuilder.DropColumn(
                name: "assignee_team_id",
                table: "plan_tasks");

            migrationBuilder.RenameColumn(
                name: "assignee_type",
                table: "template_tasks",
                newName: "assignee_code");

            migrationBuilder.RenameColumn(
                name: "assignee_type",
                table: "plan_tasks",
                newName: "assignee_code");

            migrationBuilder.DropColumn(
                name: "authentik_sub",
                table: "new_hires");

            migrationBuilder.AddColumn<string>(
                name: "manager_email",
                table: "new_hires",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "template_version",
                table: "onboarding_plans",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_plan_tasks_assignee_code_status",
                table: "plan_tasks",
                columns: new[] { "assignee_code", "status" });
        }
    }
}
