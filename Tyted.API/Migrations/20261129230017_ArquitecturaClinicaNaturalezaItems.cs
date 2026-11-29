using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class ArquitecturaClinicaNaturalezaItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CostoUnitarioMonedaBase",
                table: "VentasDetalle",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "NaturalezaItem",
                table: "VentasDetalle",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeMargenAplicado",
                table: "VentasDetalle",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "ControlaInventario",
                table: "Productos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "CostoServicioBase",
                table: "Productos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "NaturalezaItem",
                table: "Productos",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeMargenDefecto",
                table: "Productos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "BeneficiarioId",
                table: "Pedidos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "Pedidos",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaIngreso",
                table: "Pedidos",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HabitacionCama",
                table: "Pedidos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TipoFolio",
                table: "Pedidos",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_BeneficiarioId",
                table: "Pedidos",
                column: "BeneficiarioId");

            migrationBuilder.AddForeignKey(
                name: "FK_Pedidos_Clientes_BeneficiarioId",
                table: "Pedidos",
                column: "BeneficiarioId",
                principalTable: "Clientes",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Pedidos_Clientes_BeneficiarioId",
                table: "Pedidos");

            migrationBuilder.DropIndex(
                name: "IX_Pedidos_BeneficiarioId",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "CostoUnitarioMonedaBase",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "NaturalezaItem",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "PorcentajeMargenAplicado",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "ControlaInventario",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "CostoServicioBase",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "NaturalezaItem",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "PorcentajeMargenDefecto",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "BeneficiarioId",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "FechaIngreso",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "HabitacionCama",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "TipoFolio",
                table: "Pedidos");
        }
    }
}
