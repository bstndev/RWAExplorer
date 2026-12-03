using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RwaExplorer.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DailyMetrics",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Value = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyMetrics", x => new { x.Date, x.Key });
                });

            migrationBuilder.CreateTable(
                name: "Issuers",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    ImageUrl = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Issuers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PulseReports",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    PayloadJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PulseReports", x => x.Date);
                });

            migrationBuilder.CreateTable(
                name: "Rwas",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Symbol = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    AssetType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    ImageUrl = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Rwas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SyncStates",
                columns: table => new
                {
                    JobName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    LastStartedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastSucceededAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastFailedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastDurationMs = table.Column<long>(type: "INTEGER", nullable: false),
                    LastApiCalls = table.Column<int>(type: "INTEGER", nullable: false),
                    LastItemCount = table.Column<int>(type: "INTEGER", nullable: false),
                    LastMessage = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncStates", x => x.JobName);
                });

            migrationBuilder.CreateTable(
                name: "Tokens",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RwaId = table.Column<string>(type: "TEXT", nullable: false),
                    IssuerId = table.Column<string>(type: "TEXT", nullable: true),
                    Chain = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Address = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    CoinGeckoCoinId = table.Column<string>(type: "TEXT", nullable: true),
                    Symbol = table.Column<string>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    FirstSeenAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Tokens_Issuers_IssuerId",
                        column: x => x.IssuerId,
                        principalTable: "Issuers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Tokens_Rwas_RwaId",
                        column: x => x.RwaId,
                        principalTable: "Rwas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TokenDepths",
                columns: table => new
                {
                    TokenId = table.Column<int>(type: "INTEGER", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CostToMoveUp2PctUsd = table.Column<double>(type: "REAL", nullable: true),
                    CostToMoveDown2PctUsd = table.Column<double>(type: "REAL", nullable: true),
                    CexVolumeShare = table.Column<double>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TokenDepths", x => new { x.TokenId, x.AtUtc });
                    table.ForeignKey(
                        name: "FK_TokenDepths_Tokens_TokenId",
                        column: x => x.TokenId,
                        principalTable: "Tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TokenSnapshots",
                columns: table => new
                {
                    TokenId = table.Column<int>(type: "INTEGER", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    OnchainPriceUsd = table.Column<double>(type: "REAL", nullable: true),
                    SolanaSupply = table.Column<double>(type: "REAL", nullable: true),
                    ReferencePriceUsd = table.Column<double>(type: "REAL", nullable: true),
                    ReferencePriceSource = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    CoinMarketCapUsd = table.Column<double>(type: "REAL", nullable: true),
                    LiquidityUsd = table.Column<double>(type: "REAL", nullable: true),
                    Volume24hUsd = table.Column<double>(type: "REAL", nullable: true),
                    PriceChange24hPct = table.Column<double>(type: "REAL", nullable: true),
                    SolanaValueUsd = table.Column<double>(type: "REAL", nullable: true),
                    ValueStatus = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    LiquidityRatio = table.Column<double>(type: "REAL", nullable: true),
                    LiquidityClass = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    PriceAnomaly = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TokenSnapshots", x => new { x.TokenId, x.AtUtc });
                    table.ForeignKey(
                        name: "FK_TokenSnapshots_Tokens_TokenId",
                        column: x => x.TokenId,
                        principalTable: "Tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Rwas_AssetType",
                table: "Rwas",
                column: "AssetType");

            migrationBuilder.CreateIndex(
                name: "IX_Tokens_Chain_Address",
                table: "Tokens",
                columns: new[] { "Chain", "Address" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tokens_CoinGeckoCoinId",
                table: "Tokens",
                column: "CoinGeckoCoinId");

            migrationBuilder.CreateIndex(
                name: "IX_Tokens_IssuerId",
                table: "Tokens",
                column: "IssuerId");

            migrationBuilder.CreateIndex(
                name: "IX_Tokens_RwaId",
                table: "Tokens",
                column: "RwaId");

            migrationBuilder.CreateIndex(
                name: "IX_TokenSnapshots_AtUtc",
                table: "TokenSnapshots",
                column: "AtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DailyMetrics");

            migrationBuilder.DropTable(
                name: "PulseReports");

            migrationBuilder.DropTable(
                name: "SyncStates");

            migrationBuilder.DropTable(
                name: "TokenDepths");

            migrationBuilder.DropTable(
                name: "TokenSnapshots");

            migrationBuilder.DropTable(
                name: "Tokens");

            migrationBuilder.DropTable(
                name: "Issuers");

            migrationBuilder.DropTable(
                name: "Rwas");
        }
    }
}
