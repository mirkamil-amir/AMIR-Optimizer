using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioOptimizer.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StockLabels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StockClassifications",
                columns: table => new
                {
                    AssetId = table.Column<int>(type: "integer", nullable: false),
                    Dimension = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Label = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Value = table.Column<double>(type: "double precision", nullable: true),
                    Percentile = table.Column<double>(type: "double precision", nullable: true),
                    PeerGroup = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    PeerCount = table.Column<int>(type: "integer", nullable: false),
                    Explanation = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    AsOf = table.Column<DateOnly>(type: "date", nullable: true),
                    ComputedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsSimulated = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockClassifications", x => new { x.AssetId, x.Dimension });
                    table.ForeignKey(
                        name: "FK_StockClassifications_Assets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockClassifications_Dimension_Label",
                table: "StockClassifications",
                columns: new[] { "Dimension", "Label" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StockClassifications");
        }
    }
}
