using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PortfolioOptimizer.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnalystData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AnalystRatingChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AssetId = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    GradedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Firm = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    FromGrade = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ToGrade = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    PriceTargetAction = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    PriceTarget = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    PriorPriceTarget = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    FirstSeenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalystRatingChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnalystRatingChanges_Assets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AnalystSnapshots",
                columns: table => new
                {
                    AssetId = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AttemptedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RetrievedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    RatingMonth = table.Column<DateOnly>(type: "date", nullable: true),
                    StrongBuy = table.Column<int>(type: "integer", nullable: true),
                    Buy = table.Column<int>(type: "integer", nullable: true),
                    Hold = table.Column<int>(type: "integer", nullable: true),
                    Sell = table.Column<int>(type: "integer", nullable: true),
                    StrongSell = table.Column<int>(type: "integer", nullable: true),
                    RecommendationMean = table.Column<double>(type: "double precision", nullable: true),
                    RecommendationKey = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    AnalystCount = table.Column<int>(type: "integer", nullable: true),
                    TargetMean = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    TargetMedian = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    TargetLow = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    TargetHigh = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    TargetCurrency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalystSnapshots", x => x.AssetId);
                    table.ForeignKey(
                        name: "FK_AnalystSnapshots_Assets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnalystRatingChanges_AssetId_Source_GradedAtUtc_Firm",
                table: "AnalystRatingChanges",
                columns: new[] { "AssetId", "Source", "GradedAtUtc", "Firm" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AnalystRatingChanges");

            migrationBuilder.DropTable(
                name: "AnalystSnapshots");
        }
    }
}
