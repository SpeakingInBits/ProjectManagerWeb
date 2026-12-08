using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectManagerWeb.Data.Migrations;

/// <inheritdoc />
public partial class _20261206021240_GitHubSync : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "RepoSnapshots",
            columns: table => new
            {
                ProjectId = table.Column<int>(type: "int", nullable: false),
                OpenIssueCount = table.Column<int>(type: "int", nullable: false),
                OpenPullRequestCount = table.Column<int>(type: "int", nullable: false),
                DefaultBranch = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                PushedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                IsArchived = table.Column<bool>(type: "bit", nullable: false),
                SyncedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RepoSnapshots", x => x.ProjectId);
                table.ForeignKey(
                    name: "FK_RepoSnapshots_Projects_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RepoItems",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ProjectId = table.Column<int>(type: "int", nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Number = table.Column<int>(type: "int", nullable: false),
                Title = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                Url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                Author = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                IsDraft = table.Column<bool>(type: "bit", nullable: false),
                ReviewRequestedFromOwner = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RepoItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_RepoItems_RepoSnapshots_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "RepoSnapshots",
                    principalColumn: "ProjectId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RepoItems_ProjectId_Kind_Number",
            table: "RepoItems",
            columns: new[] { "ProjectId", "Kind", "Number" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RepoItems");

        migrationBuilder.DropTable(
            name: "RepoSnapshots");
    }
}
