using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectManagerWeb.Data.Migrations;

/// <inheritdoc />
public partial class _20261208042140_RepoHealth : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "BranchRules",
            table: "RepoSnapshots",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CiState",
            table: "RepoSnapshots",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "CodeScanningAlerts",
            table: "RepoSnapshots",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DependabotAlerts",
            table: "RepoSnapshots",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "DependabotSevereAlerts",
            table: "RepoSnapshots",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "HasWorkflows",
            table: "RepoSnapshots",
            type: "bit",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "HealthNotes",
            table: "RepoSnapshots",
            type: "nvarchar(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "SecretScanningAlerts",
            table: "RepoSnapshots",
            type: "int",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "BranchRules",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "CiState",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "CodeScanningAlerts",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "DependabotAlerts",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "DependabotSevereAlerts",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "HasWorkflows",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "HealthNotes",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "SecretScanningAlerts",
            table: "RepoSnapshots");
    }
}
