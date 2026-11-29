using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class DesacoplaEmisionImputacionComprasGastos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FechaRegistroFiscal",
                table: "Gastos",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PeriodoFiscalId",
                table: "Gastos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaRegistroFiscal",
                table: "Compras",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PeriodoFiscalId",
                table: "Compras",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Gastos_PeriodoFiscalId",
                table: "Gastos",
                column: "PeriodoFiscalId");

            migrationBuilder.CreateIndex(
                name: "IX_Compras_PeriodoFiscalId",
                table: "Compras",
                column: "PeriodoFiscalId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Gastos_PeriodoFiscalId",
                table: "Gastos");

            migrationBuilder.DropIndex(
                name: "IX_Compras_PeriodoFiscalId",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "FechaRegistroFiscal",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "PeriodoFiscalId",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "FechaRegistroFiscal",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "PeriodoFiscalId",
                table: "Compras");
        }
    }
}
