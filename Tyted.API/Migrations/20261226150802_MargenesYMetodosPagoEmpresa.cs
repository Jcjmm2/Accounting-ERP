using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class MargenesYMetodosPagoEmpresa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MargenPrecio1Defecto",
                table: "Empresa",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MargenPrecio2Defecto",
                table: "Empresa",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MargenPrecio3Defecto",
                table: "Empresa",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MetodoCalculoMargen",
                table: "Empresa",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "MetodoPagoDefecto",
                table: "Empresa",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MetodosPagoConfigJson",
                table: "Empresa",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MargenPrecio1Defecto",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "MargenPrecio2Defecto",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "MargenPrecio3Defecto",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "MetodoCalculoMargen",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "MetodoPagoDefecto",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "MetodosPagoConfigJson",
                table: "Empresa");
        }
    }
}
