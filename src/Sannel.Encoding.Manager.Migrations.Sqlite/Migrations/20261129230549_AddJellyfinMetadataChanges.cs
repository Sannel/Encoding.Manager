using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sannel.Encoding.Manager.Migrations.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261129230549_AddJellyfinMetadataChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "JellyfinMetadataChanges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<string>(type: "TEXT", nullable: false),
                ServerId = table.Column<Guid>(type: "TEXT", nullable: false),
                ServerName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                ItemId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                ItemName = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                ItemType = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                Action = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                DetailsJson = table.Column<string>(type: "TEXT", nullable: false),
                ChangedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                ChangedByObjectId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                Via = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JellyfinMetadataChanges", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_JellyfinMetadataChanges_CreatedAt",
            table: "JellyfinMetadataChanges",
            column: "CreatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_JellyfinMetadataChanges_ServerId_ItemId",
            table: "JellyfinMetadataChanges",
            columns: new[] { "ServerId", "ItemId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "JellyfinMetadataChanges");
    }
}
