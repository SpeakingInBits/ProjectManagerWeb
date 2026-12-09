using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectManagerWeb.Data.Migrations;

/// <inheritdoc />
public partial class _20261209164431_RecurringTasks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "PreviousTaskId",
            table: "Tasks",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "RepeatAnchorDay",
            table: "Tasks",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "RepeatEvery",
            table: "Tasks",
            type: "int",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<string>(
            name: "RepeatFrom",
            table: "Tasks",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "DueDate");

        migrationBuilder.AddColumn<string>(
            name: "RepeatUnit",
            table: "Tasks",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Tasks_PreviousTaskId",
            table: "Tasks",
            column: "PreviousTaskId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Tasks_PreviousTaskId",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "PreviousTaskId",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "RepeatAnchorDay",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "RepeatEvery",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "RepeatFrom",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "RepeatUnit",
            table: "Tasks");
    }
}
