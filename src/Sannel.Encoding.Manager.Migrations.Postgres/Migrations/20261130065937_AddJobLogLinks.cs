using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sannel.Encoding.Manager.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261130065937_AddJobLogLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "JobId",
            table: "LogEntries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RunnerName",
            table: "LogEntries",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastError",
            table: "EncodeQueueItems",
            type: "text",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_LogEntries_JobId",
            table: "LogEntries",
            column: "JobId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_LogEntries_JobId",
            table: "LogEntries");

        migrationBuilder.DropColumn(
            name: "JobId",
            table: "LogEntries");

        migrationBuilder.DropColumn(
            name: "RunnerName",
            table: "LogEntries");

        migrationBuilder.DropColumn(
            name: "LastError",
            table: "EncodeQueueItems");
    }
}
