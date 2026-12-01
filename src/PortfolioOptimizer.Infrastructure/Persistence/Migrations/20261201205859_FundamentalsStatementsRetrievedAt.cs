using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioOptimizer.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FundamentalsStatementsRetrievedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "StatementsRetrievedAtUtc",
                table: "FundamentalsFetchStates",
                type: "timestamp with time zone",
                nullable: true);
            // Until now every successful fetch included the statements.
            migrationBuilder.Sql("""UPDATE "FundamentalsFetchStates" SET "StatementsRetrievedAtUtc" = "RetrievedAtUtc" WHERE "RetrievedAtUtc" IS NOT NULL;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StatementsRetrievedAtUtc",
                table: "FundamentalsFetchStates");
        }
    }
}
