using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class EnriquecerAbonoCxcAuditoria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AsientoContableId",
                table: "AbonosCXC",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuentaContableId",
                table: "AbonosCXC",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "AbonosCXC",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoAbonadoBs",
                table: "AbonosCXC",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TasaDeCambio",
                table: "AbonosCXC",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Usuario",
                table: "AbonosCXC",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AsientoContableId",
                table: "AbonosCXC");

            migrationBuilder.DropColumn(
                name: "CuentaContableId",
                table: "AbonosCXC");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "AbonosCXC");

            migrationBuilder.DropColumn(
                name: "MontoAbonadoBs",
                table: "AbonosCXC");

            migrationBuilder.DropColumn(
                name: "TasaDeCambio",
                table: "AbonosCXC");

            migrationBuilder.DropColumn(
                name: "Usuario",
                table: "AbonosCXC");
        }
    }
}
