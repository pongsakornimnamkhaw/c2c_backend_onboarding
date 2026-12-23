using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Onboarding.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeePortalFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "stage",
                table: "template_tasks",
                type: "text",
                nullable: false,
                defaultValue: "pre_boarding");

            migrationBuilder.AddColumn<string>(
                name: "stage",
                table: "plan_tasks",
                type: "text",
                nullable: false,
                defaultValue: "pre_boarding");

            migrationBuilder.AddColumn<string>(
                name: "buddy_name",
                table: "onboarding_plans",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "buddy_position",
                table: "onboarding_plans",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "manager_name",
                table: "onboarding_plans",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "stage",
                table: "template_tasks");

            migrationBuilder.DropColumn(
                name: "stage",
                table: "plan_tasks");

            migrationBuilder.DropColumn(
                name: "buddy_name",
                table: "onboarding_plans");

            migrationBuilder.DropColumn(
                name: "buddy_position",
                table: "onboarding_plans");

            migrationBuilder.DropColumn(
                name: "manager_name",
                table: "onboarding_plans");
        }
    }
}
