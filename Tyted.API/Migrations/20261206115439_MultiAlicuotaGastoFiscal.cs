using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class MultiAlicuotaGastoFiscal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Base16",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "Base31",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "Base8",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "Exento",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "Iva16",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "Iva31",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "Iva8",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalMonedaExt",
                table: "Gastos",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "GastosDetalles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    GastoId = table.Column<int>(type: "integer", nullable: false),
                    ConceptoOperacionalId = table.Column<int>(type: "integer", nullable: true),
                    Descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    MontoBase = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TasaIVA = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoIva = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TotalLinea = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GastosDetalles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GastosDetalles_Gastos_GastoId",
                        column: x => x.GastoId,
                        principalTable: "Gastos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GastosDetalles_GastoId",
                table: "GastosDetalles",
                column: "GastoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GastosDetalles");

            migrationBuilder.DropColumn(
                name: "Base16",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "Base31",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "Base8",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "Exento",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "Iva16",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "Iva31",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "Iva8",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "TotalMonedaExt",
                table: "Gastos");
        }
    }
}
