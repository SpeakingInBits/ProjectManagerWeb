using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectManagerWeb.Data.Migrations;

/// <inheritdoc />
public partial class _20261209042620_Campaigns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "CampaignId",
            table: "Tasks",
            type: "int",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Campaigns",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                TargetFramework = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Campaigns", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Tasks_CampaignId",
            table: "Tasks",
            column: "CampaignId");

        migrationBuilder.AddForeignKey(
            name: "FK_Tasks_Campaigns_CampaignId",
            table: "Tasks",
            column: "CampaignId",
            principalTable: "Campaigns",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Tasks_Campaigns_CampaignId",
            table: "Tasks");

        migrationBuilder.DropTable(
            name: "Campaigns");

        migrationBuilder.DropIndex(
            name: "IX_Tasks_CampaignId",
            table: "Tasks");

        migrationBuilder.DropColumn(
            name: "CampaignId",
            table: "Tasks");
    }
}
