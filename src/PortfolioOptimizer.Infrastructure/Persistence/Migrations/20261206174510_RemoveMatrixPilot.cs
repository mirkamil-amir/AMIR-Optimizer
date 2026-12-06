using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PortfolioOptimizer.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Removes the old Matrix Pilot (autonomous paper-portfolio cycles; owner, 2026-12-06, D-88). The development database's
    /// rows were backed up before (../PortfolioOptimizer-backups/matrix-pilot-tables-before-removal-2026-12-06.sql).
    /// </summary>
    /// <inheritdoc />
    public partial class RemoveMatrixPilot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MatrixPilotEvents");

            migrationBuilder.DropTable(
                name: "MatrixPilotMandates");

            migrationBuilder.DropTable(
                name: "MatrixPilotSteps");

            migrationBuilder.DropTable(
                name: "MatrixPilotCycles");

            migrationBuilder.DropTable(
                name: "MatrixPilots");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MatrixPilots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ActiveCycleId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActiveCycleStartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BaselineAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BaselineJson = table.Column<string>(type: "jsonb", nullable: true),
                    ConsecutiveFailures = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Effort = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    EnabledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FallbackModels = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false, defaultValue: ""),
                    Frequency = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LastDecisionAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastSuccessfulDecisionAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MandateVersion = table.Column<int>(type: "integer", nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NextDecisionAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    PauseReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PausedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PortfolioId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixPilots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatrixPilots_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MatrixPilots_Portfolios_PortfolioId",
                        column: x => x.PortfolioId,
                        principalTable: "Portfolios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MatrixPilotCycles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AsOfUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ComparisonJson = table.Column<string>(type: "jsonb", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ContextJson = table.Column<string>(type: "jsonb", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CritiqueJson = table.Column<string>(type: "jsonb", nullable: true),
                    CycleKey = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DataMs = table.Column<double>(type: "double precision", nullable: false),
                    DecisionJson = table.Column<string>(type: "jsonb", nullable: true),
                    Effort = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ExecutedJson = table.Column<string>(type: "jsonb", nullable: true),
                    ExecutionMs = table.Column<double>(type: "double precision", nullable: false),
                    Fees = table.Column<decimal>(type: "numeric(28,6)", precision: 28, scale: 6, nullable: false),
                    FitRevisions = table.Column<int>(type: "integer", nullable: false),
                    InitialDecisionJson = table.Column<string>(type: "jsonb", nullable: true),
                    InputTokens = table.Column<int>(type: "integer", nullable: false),
                    MandateVersion = table.Column<int>(type: "integer", nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ModelCalls = table.Column<int>(type: "integer", nullable: false),
                    ModelMs = table.Column<double>(type: "double precision", nullable: false),
                    ModelReported = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    NarrativeJson = table.Column<string>(type: "jsonb", nullable: true),
                    NarrativeSource = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    OutcomeReason = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: true),
                    OutputTokens = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Phase = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PilotId = table.Column<Guid>(type: "uuid", nullable: false),
                    PortfolioId = table.Column<Guid>(type: "uuid", nullable: false),
                    PromptVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: true),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SchemaVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ShadowJson = table.Column<string>(type: "jsonb", nullable: true),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ToolCalls = table.Column<int>(type: "integer", nullable: false),
                    ToolMs = table.Column<double>(type: "double precision", nullable: false),
                    ToolsVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TotalMs = table.Column<double>(type: "double precision", nullable: false),
                    TradeBatchId = table.Column<Guid>(type: "uuid", nullable: true),
                    TradesBooked = table.Column<int>(type: "integer", nullable: false),
                    Trigger = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ValidationJson = table.Column<string>(type: "jsonb", nullable: true),
                    ValidationMs = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixPilotCycles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatrixPilotCycles_MatrixPilots_PilotId",
                        column: x => x.PilotId,
                        principalTable: "MatrixPilots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MatrixPilotEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Action = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Actor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uuid", nullable: true),
                    CycleId = table.Column<Guid>(type: "uuid", nullable: true),
                    NewStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    PilotId = table.Column<Guid>(type: "uuid", nullable: false),
                    PreviousStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Reason = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixPilotEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatrixPilotEvents_MatrixPilots_PilotId",
                        column: x => x.PilotId,
                        principalTable: "MatrixPilots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MatrixPilotMandates",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ChangesJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    MandateJson = table.Column<string>(type: "jsonb", nullable: false),
                    PilotId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixPilotMandates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatrixPilotMandates_MatrixPilots_PilotId",
                        column: x => x.PilotId,
                        principalTable: "MatrixPilots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MatrixPilotSteps",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CycleId = table.Column<Guid>(type: "uuid", nullable: false),
                    DurationMs = table.Column<double>(type: "double precision", nullable: false),
                    InputJson = table.Column<string>(type: "text", nullable: true),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    OutputHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    OutputJson = table.Column<string>(type: "text", nullable: true),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Summary = table.Column<string>(type: "character varying(1100)", maxLength: 1100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixPilotSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatrixPilotSteps_MatrixPilotCycles_CycleId",
                        column: x => x.CycleId,
                        principalTable: "MatrixPilotCycles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilotCycles_Outcome",
                table: "MatrixPilotCycles",
                column: "Outcome");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilotCycles_PilotId_CreatedAtUtc",
                table: "MatrixPilotCycles",
                columns: new[] { "PilotId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilotCycles_PilotId_CycleKey",
                table: "MatrixPilotCycles",
                columns: new[] { "PilotId", "CycleKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilotEvents_PilotId_Id",
                table: "MatrixPilotEvents",
                columns: new[] { "PilotId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilotMandates_PilotId_Version",
                table: "MatrixPilotMandates",
                columns: new[] { "PilotId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilotSteps_CycleId_Sequence",
                table: "MatrixPilotSteps",
                columns: new[] { "CycleId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilots_OwnerId_Status",
                table: "MatrixPilots",
                columns: new[] { "OwnerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilots_PortfolioId",
                table: "MatrixPilots",
                column: "PortfolioId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixPilots_Status_NextDecisionAtUtc",
                table: "MatrixPilots",
                columns: new[] { "Status", "NextDecisionAtUtc" });
        }
    }
}
