using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class RetencionIvaGastosYCxpUnified : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CuentasPorPagar_Compras_CompraId",
                table: "CuentasPorPagar");

            migrationBuilder.AddColumn<int>(
                name: "AsientoReversoId",
                table: "RetencionesIvaEmitidas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaAnulacion",
                table: "RetencionesIvaEmitidas",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GastoId",
                table: "RetencionesIvaEmitidas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MotivoAnulacion",
                table: "RetencionesIvaEmitidas",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AsientoPagoId",
                table: "Gastos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuentaBancariaId",
                table: "Gastos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuentaCajaBancoId",
                table: "Gastos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsCredito",
                table: "Gastos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaPago",
                table: "Gastos",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaVencimiento",
                table: "Gastos",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeRetencionIva",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "ReferenciaPago",
                table: "Gastos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "CompraId",
                table: "CuentasPorPagar",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "GastoId",
                table: "CuentasPorPagar",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoBrutoFacturaUSD",
                table: "CuentasPorPagar",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoRetencionIslrUSD",
                table: "CuentasPorPagar",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoRetencionIvaUSD",
                table: "CuentasPorPagar",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateIndex(
                name: "IX_RetencionesIvaEmitidas_GastoId",
                table: "RetencionesIvaEmitidas",
                column: "GastoId",
                unique: true,
                filter: "\"GastoId\" IS NOT NULL AND \"Estado\" = 'Emitida'");

            migrationBuilder.CreateIndex(
                name: "IX_CuentasPorPagar_GastoId",
                table: "CuentasPorPagar",
                column: "GastoId");

            migrationBuilder.AddForeignKey(
                name: "FK_CuentasPorPagar_Compras_CompraId",
                table: "CuentasPorPagar",
                column: "CompraId",
                principalTable: "Compras",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CuentasPorPagar_Gastos_GastoId",
                table: "CuentasPorPagar",
                column: "GastoId",
                principalTable: "Gastos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RetencionesIvaEmitidas_Gastos_GastoId",
                table: "RetencionesIvaEmitidas",
                column: "GastoId",
                principalTable: "Gastos",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CuentasPorPagar_Compras_CompraId",
                table: "CuentasPorPagar");

            migrationBuilder.DropForeignKey(
                name: "FK_CuentasPorPagar_Gastos_GastoId",
                table: "CuentasPorPagar");

            migrationBuilder.DropForeignKey(
                name: "FK_RetencionesIvaEmitidas_Gastos_GastoId",
                table: "RetencionesIvaEmitidas");

            migrationBuilder.DropIndex(
                name: "IX_RetencionesIvaEmitidas_GastoId",
                table: "RetencionesIvaEmitidas");

            migrationBuilder.DropIndex(
                name: "IX_CuentasPorPagar_GastoId",
                table: "CuentasPorPagar");

            migrationBuilder.DropColumn(
                name: "AsientoReversoId",
                table: "RetencionesIvaEmitidas");

            migrationBuilder.DropColumn(
                name: "FechaAnulacion",
                table: "RetencionesIvaEmitidas");

            migrationBuilder.DropColumn(
                name: "GastoId",
                table: "RetencionesIvaEmitidas");

            migrationBuilder.DropColumn(
                name: "MotivoAnulacion",
                table: "RetencionesIvaEmitidas");

            migrationBuilder.DropColumn(
                name: "AsientoPagoId",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "CuentaBancariaId",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "CuentaCajaBancoId",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "EsCredito",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "FechaPago",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "FechaVencimiento",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "PorcentajeRetencionIva",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "ReferenciaPago",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "GastoId",
                table: "CuentasPorPagar");

            migrationBuilder.DropColumn(
                name: "MontoBrutoFacturaUSD",
                table: "CuentasPorPagar");

            migrationBuilder.DropColumn(
                name: "MontoRetencionIslrUSD",
                table: "CuentasPorPagar");

            migrationBuilder.DropColumn(
                name: "MontoRetencionIvaUSD",
                table: "CuentasPorPagar");

            migrationBuilder.AlterColumn<int>(
                name: "CompraId",
                table: "CuentasPorPagar",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CuentasPorPagar_Compras_CompraId",
                table: "CuentasPorPagar",
                column: "CompraId",
                principalTable: "Compras",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
