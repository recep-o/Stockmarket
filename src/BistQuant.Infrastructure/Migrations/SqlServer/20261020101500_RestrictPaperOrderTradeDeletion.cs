using BistQuant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BistQuant.Infrastructure.Migrations.SqlServer;

[DbContext(typeof(BistQuantDbContext))]
[Migration("20261020101500_RestrictPaperOrderTradeDeletion")]
public class RestrictPaperOrderTradeDeletion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Also normalize existing databases whose earlier cascade path was manually repaired.
        migrationBuilder.DropForeignKey(
            name: "FK_PaperTrades_PaperOrders_PaperOrderId",
            table: "PaperTrades");
        migrationBuilder.AddForeignKey(
            name: "FK_PaperTrades_PaperOrders_PaperOrderId",
            table: "PaperTrades",
            column: "PaperOrderId",
            principalTable: "PaperOrders",
            principalColumn: "Id",
            onDelete: ReferentialAction.NoAction);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The corrected preceding migration also uses NO ACTION. No schema reversal
        // is needed; restoring SET NULL would reintroduce SQL Server error 1785.
    }
}
