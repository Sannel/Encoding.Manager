using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sannel.Encoding.Manager.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261205195548_AddMovieImdbId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ImdbId",
            table: "EncodeQueueItems",
            type: "TEXT",
            nullable: true);

        // Move installs still on the old default movie template to the Jellyfin-friendly one; custom templates stay.
        migrationBuilder.Sql("""
            UPDATE "AppSettings" SET "MovieTrackDestinationTemplate" = 'Movies/{MovieTitle} ({MovieYear}) [imdbid-{IMDBID}]/{MovieName} ({MovieYear}) - {Resolution}'
            WHERE "MovieTrackDestinationTemplate" IN ('Movies/{MovieName} ({MovieYear})/{MovieName} - {Resolution}', 'Movies\{MovieName} ({MovieYear})\{MovieName} - {Resolution}');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE "AppSettings" SET "MovieTrackDestinationTemplate" = 'Movies/{MovieName} ({MovieYear})/{MovieName} - {Resolution}'
            WHERE "MovieTrackDestinationTemplate" = 'Movies/{MovieTitle} ({MovieYear}) [imdbid-{IMDBID}]/{MovieName} ({MovieYear}) - {Resolution}';
            """);

        migrationBuilder.DropColumn(
            name: "ImdbId",
            table: "EncodeQueueItems");
    }
}
