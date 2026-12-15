using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyPoGoCompanion.Data.Migrations
{
    /// <inheritdoc />
    public partial class CollectionReplacementPreview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "preview_fingerprint",
                table: "collection_imports",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "replaces_id",
                table: "collection_imports",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_collection_imports_replaces_id",
                table: "collection_imports",
                column: "replaces_id");

            migrationBuilder.AddForeignKey(
                name: "fk_collection_imports_collection_imports_replaces_id",
                table: "collection_imports",
                column: "replaces_id",
                principalTable: "collection_imports",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_collection_imports_collection_imports_replaces_id",
                table: "collection_imports");

            migrationBuilder.DropIndex(
                name: "ix_collection_imports_replaces_id",
                table: "collection_imports");

            migrationBuilder.DropColumn(
                name: "preview_fingerprint",
                table: "collection_imports");

            migrationBuilder.DropColumn(
                name: "replaces_id",
                table: "collection_imports");
        }
    }
}
