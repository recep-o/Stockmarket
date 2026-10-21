using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BistQuant.Infrastructure.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class DurableJobsAndSessionsSqlServer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PaperPortfolios_UserId",
                table: "PaperPortfolios");

            migrationBuilder.AddColumn<int>(
                name: "TokenVersion",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AlterColumn<decimal>(
                name: "AnnualizedReturn",
                table: "BacktestResults",
                type: "decimal(10,4)",
                precision: 10,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(10,4)",
                oldPrecision: 10,
                oldScale: 4);

            migrationBuilder.AddColumn<bool>(
                name: "ForceRevisionCheck",
                table: "BackfillJobs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ExecutionLeases",
                columns: table => new
                {
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Owner = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ExpiresAtTicks = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExecutionLeases", x => x.Name);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaperPortfolios_UserId_IsForwardTest",
                table: "PaperPortfolios",
                columns: new[] { "UserId", "IsForwardTest" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExecutionLeases");

            migrationBuilder.DropIndex(
                name: "IX_PaperPortfolios_UserId_IsForwardTest",
                table: "PaperPortfolios");

            migrationBuilder.DropColumn(
                name: "TokenVersion",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ForceRevisionCheck",
                table: "BackfillJobs");

            migrationBuilder.AlterColumn<decimal>(
                name: "AnnualizedReturn",
                table: "BacktestResults",
                type: "decimal(10,4)",
                precision: 10,
                scale: 4,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(10,4)",
                oldPrecision: 10,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaperPortfolios_UserId",
                table: "PaperPortfolios",
                column: "UserId");
        }
    }
}
