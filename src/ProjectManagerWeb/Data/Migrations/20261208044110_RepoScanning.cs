using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProjectManagerWeb.Data.Migrations;

/// <inheritdoc />
public partial class _20261208044110_RepoScanning : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "HasDependabotConfig",
            table: "RepoSnapshots",
            type: "bit",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ProjectFileCount",
            table: "RepoSnapshots",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ScanNotes",
            table: "RepoSnapshots",
            type: "nvarchar(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ScanVersion",
            table: "RepoSnapshots",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ScannedAt",
            table: "RepoSnapshots",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ScannedCommit",
            table: "RepoSnapshots",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SdkVersion",
            table: "RepoSnapshots",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TargetFrameworks",
            table: "RepoSnapshots",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "UsesKeyVault",
            table: "RepoSnapshots",
            type: "bit",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "UsesUserSecrets",
            table: "RepoSnapshots",
            type: "bit",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SecretsNotes",
            table: "Projects",
            type: "nvarchar(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SecretsStorageOverride",
            table: "Projects",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "HasDependabotConfig",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "ProjectFileCount",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "ScanNotes",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "ScanVersion",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "ScannedAt",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "ScannedCommit",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "SdkVersion",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "TargetFrameworks",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "UsesKeyVault",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "UsesUserSecrets",
            table: "RepoSnapshots");

        migrationBuilder.DropColumn(
            name: "SecretsNotes",
            table: "Projects");

        migrationBuilder.DropColumn(
            name: "SecretsStorageOverride",
            table: "Projects");
    }
}
