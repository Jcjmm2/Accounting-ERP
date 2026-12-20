using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class Fase3IgtfYEndpointsDigitales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AplicaIgtf",
                table: "Ventas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "BaseIgtfMonedaBase",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "BaseIgtfMonedaExt",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoIgtfMonedaBase",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoIgtfMonedaExt",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeIgtf",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAPagarMonedaBase",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAPagarMonedaExt",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "EstadoImprentaDigital",
                table: "RetencionesIvaRecibidas",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaSincronizacionDigitalUtc",
                table: "RetencionesIvaRecibidas",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MensajeImprentaDigital",
                table: "RetencionesIvaRecibidas",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SincronizadoImprentaDigital",
                table: "RetencionesIvaRecibidas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("UPDATE \"Ventas\" SET \"TotalAPagarMonedaBase\" = \"TotalMonedaBase\", \"TotalAPagarMonedaExt\" = \"TotalMonedaExt\" WHERE \"TotalAPagarMonedaBase\" = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AplicaIgtf",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "BaseIgtfMonedaBase",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "BaseIgtfMonedaExt",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoIgtfMonedaBase",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoIgtfMonedaExt",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "PorcentajeIgtf",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "TotalAPagarMonedaBase",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "TotalAPagarMonedaExt",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "EstadoImprentaDigital",
                table: "RetencionesIvaRecibidas");

            migrationBuilder.DropColumn(
                name: "FechaSincronizacionDigitalUtc",
                table: "RetencionesIvaRecibidas");

            migrationBuilder.DropColumn(
                name: "MensajeImprentaDigital",
                table: "RetencionesIvaRecibidas");

            migrationBuilder.DropColumn(
                name: "SincronizadoImprentaDigital",
                table: "RetencionesIvaRecibidas");
        }
    }
}
