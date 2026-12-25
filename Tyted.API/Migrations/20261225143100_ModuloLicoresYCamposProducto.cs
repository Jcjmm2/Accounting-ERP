using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class ModuloLicoresYCamposProducto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CapacidadLitros",
                table: "Productos",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescripcionCorta",
                table: "Productos",
                type: "character varying(36)",
                maxLength: 36,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "GradosAlcohol",
                table: "Productos",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OrigenEspecie",
                table: "Productos",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UnidadCapacidad",
                table: "Productos",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HabilitarModuloLicores",
                table: "Empresa",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "NumeroLicenciaLicores",
                table: "Empresa",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CapacidadLitros",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "DescripcionCorta",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "GradosAlcohol",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "OrigenEspecie",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "UnidadCapacidad",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "HabilitarModuloLicores",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "NumeroLicenciaLicores",
                table: "Empresa");
        }
    }
}
