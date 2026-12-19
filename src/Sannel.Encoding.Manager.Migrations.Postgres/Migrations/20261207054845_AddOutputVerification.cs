using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sannel.Encoding.Manager.Migrations.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261207054845_AddOutputVerification : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "LibraryCategory",
            table: "EncodeQueueItems",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RetryTrackIndexesJson",
            table: "EncodeQueueItems",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "VerifyAttempt",
            table: "EncodeQueueItems",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "AnimeFolder",
            table: "AppSettings",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "AnimeMoviesFolder",
            table: "AppSettings",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "LibraryRoots",
            table: "AppSettings",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MoviesFolder",
            table: "AppSettings",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "ShowsFolder",
            table: "AppSettings",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "TracksFolder",
            table: "AppSettings",
            type: "text",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "EncodeOutputFiles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                QueueItemId = table.Column<Guid>(type: "uuid", nullable: false),
                TrackIndex = table.Column<int>(type: "integer", nullable: false),
                Angle = table.Column<int>(type: "integer", nullable: false),
                RelativePath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                DestinationRootLabel = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                DestinationRelativePath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                ExpectedDurationSeconds = table.Column<double>(type: "double precision", nullable: false),
                ActualDurationSeconds = table.Column<double>(type: "double precision", nullable: true),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Error = table.Column<string>(type: "text", nullable: true),
                Attempt = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<string>(type: "character varying(48)", nullable: false),
                CompletedAt = table.Column<string>(type: "character varying(48)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EncodeOutputFiles", x => x.Id);
                table.ForeignKey(
                    name: "FK_EncodeOutputFiles_EncodeQueueItems_QueueItemId",
                    column: x => x.QueueItemId,
                    principalTable: "EncodeQueueItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EncodeOutputFiles_QueueItemId_TrackIndex_Angle",
            table: "EncodeOutputFiles",
            columns: new[] { "QueueItemId", "TrackIndex", "Angle" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EncodeOutputFiles_Status",
            table: "EncodeOutputFiles",
            column: "Status");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EncodeOutputFiles");

        migrationBuilder.DropColumn(
            name: "LibraryCategory",
            table: "EncodeQueueItems");

        migrationBuilder.DropColumn(
            name: "RetryTrackIndexesJson",
            table: "EncodeQueueItems");

        migrationBuilder.DropColumn(
            name: "VerifyAttempt",
            table: "EncodeQueueItems");

        migrationBuilder.DropColumn(
            name: "AnimeFolder",
            table: "AppSettings");

        migrationBuilder.DropColumn(
            name: "AnimeMoviesFolder",
            table: "AppSettings");

        migrationBuilder.DropColumn(
            name: "LibraryRoots",
            table: "AppSettings");

        migrationBuilder.DropColumn(
            name: "MoviesFolder",
            table: "AppSettings");

        migrationBuilder.DropColumn(
            name: "ShowsFolder",
            table: "AppSettings");

        migrationBuilder.DropColumn(
            name: "TracksFolder",
            table: "AppSettings");
    }
}
