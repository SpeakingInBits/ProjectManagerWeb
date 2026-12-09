using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectManagerWeb.Data.Migrations;

/// <inheritdoc />
public partial class _20261209191026_TaskPrepSteps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ParentTaskId",
            table: "Tasks",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "PrepDaysBefore",
            table: "Tasks",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateIndex(
            name: "IX_Tasks_ParentTaskId",
            table: "Tasks",
            column: "ParentTaskId");

        migrationBuilder.AddForeignKey(
            name: "FK_Tasks_Tasks_ParentTaskId",
            table: "Tasks",
            column: "ParentTaskId",
            principalTable: "Tasks",
            principalColumn: "Id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Tasks_Tasks_ParentTaskId",
            table: "Tasks");

        migrationBuilder.DropIndex(
            name: "IX_Tasks_ParentTaskId",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "ParentTaskId",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "PrepDaysBefore",
            table: "Tasks");
    }
}
