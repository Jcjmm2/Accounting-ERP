using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class CasheaDesembolsoParcialYPlanComision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ComisionSobreVentaTotal",
                table: "PlanesCashea",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoFinanciadoADesembolsarUSD",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ComisionSobreVentaTotal",
                table: "PlanesCashea");

            migrationBuilder.DropColumn(
                name: "MontoFinanciadoADesembolsarUSD",
                table: "LotesLiquidacionCashea");
        }
    }
}
