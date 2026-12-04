using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RwaExplorer.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TokenDepthLatest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The table becomes "latest state per token" (key TokenId). Older depth rows are disposable and would
            // break the new key if a token had several of them: clear them before SQLite rebuilds the table.
            migrationBuilder.Sql("DELETE FROM \"TokenDepths\";");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TokenDepths",
                table: "TokenDepths");

            migrationBuilder.DropColumn(
                name: "CexVolumeShare",
                table: "TokenDepths");

            migrationBuilder.RenameColumn(
                name: "AtUtc",
                table: "TokenDepths",
                newName: "FetchedAtUtc");

            migrationBuilder.AddColumn<int>(
                name: "CountedPoolCount",
                table: "TokenDepths",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PoolCount",
                table: "TokenDepths",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddPrimaryKey(
                name: "PK_TokenDepths",
                table: "TokenDepths",
                column: "TokenId");

            migrationBuilder.CreateTable(
                name: "TokenDepthPools",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TokenId = table.Column<int>(type: "INTEGER", nullable: false),
                    MarketName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    MarketId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    QuoteAddress = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CostToMoveUp2PctUsd = table.Column<double>(type: "REAL", nullable: true),
                    CostToMoveDown2PctUsd = table.Column<double>(type: "REAL", nullable: true),
                    Volume24hUsd = table.Column<double>(type: "REAL", nullable: true),
                    IsStale = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsAnomaly = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TokenDepthPools", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TokenDepthPools_TokenDepths_TokenId",
                        column: x => x.TokenId,
                        principalTable: "TokenDepths",
                        principalColumn: "TokenId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TokenDepthPools_TokenId",
                table: "TokenDepthPools",
                column: "TokenId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TokenDepthPools");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TokenDepths",
                table: "TokenDepths");

            migrationBuilder.DropColumn(
                name: "CountedPoolCount",
                table: "TokenDepths");

            migrationBuilder.DropColumn(
                name: "PoolCount",
                table: "TokenDepths");

            migrationBuilder.RenameColumn(
                name: "FetchedAtUtc",
                table: "TokenDepths",
                newName: "AtUtc");

            migrationBuilder.AddColumn<double>(
                name: "CexVolumeShare",
                table: "TokenDepths",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddPrimaryKey(
                name: "PK_TokenDepths",
                table: "TokenDepths",
                columns: new[] { "TokenId", "AtUtc" });
        }
    }
}
