using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class EmisionResumidaClinicaYSnapshotFiscal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CategoriaFiscalClinica",
                table: "VentasDetalle",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescripcionSnapshot",
                table: "VentasDetalle",
                type: "character varying(510)",
                maxLength: 510,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsInsumoDescartable",
                table: "VentasDetalle",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EmisionResumidaClinica",
                table: "Ventas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotFiscalJson",
                table: "Ventas",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CategoriaFiscalClinica",
                table: "Productos",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsInsumoDescartable",
                table: "Productos",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CategoriaFiscalClinica",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "DescripcionSnapshot",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "EsInsumoDescartable",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "EmisionResumidaClinica",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "SnapshotFiscalJson",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "CategoriaFiscalClinica",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "EsInsumoDescartable",
                table: "Productos");
        }
    }
}
