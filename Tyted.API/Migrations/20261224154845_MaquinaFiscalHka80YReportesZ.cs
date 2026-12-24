using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class MaquinaFiscalHka80YReportesZ : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NumeroReporteZ",
                table: "Ventas",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SerialMaquinaFiscal",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApiKeyAgenteFiscal",
                table: "Empresa",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MapaMediosPagoFiscalJson",
                table: "Empresa",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PuertoComFiscal",
                table: "Empresa",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SerialMaquinaFiscal",
                table: "Empresa",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UrlAgenteFiscal",
                table: "Empresa",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "ReportesZFiscales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    SerialMaquinaFiscal = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    NumeroZ = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    FechaReporte = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FacturaDesde = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    FacturaHasta = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CantidadFacturas = table.Column<int>(type: "integer", nullable: false),
                    NotaCreditoDesde = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    NotaCreditoHasta = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    TotalExentoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Base16Bs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Iva16Bs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Base8Bs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Iva8Bs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Base31Bs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Iva31Bs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TotalIgtfBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TotalVentasDiariasBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TotalErpBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    DiferenciaBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    UsuarioId = table.Column<int>(type: "integer", nullable: false),
                    FechaRegistroUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportesZFiscales", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReportesZFiscales_EmpresaId_SerialMaquinaFiscal_NumeroZ",
                table: "ReportesZFiscales",
                columns: new[] { "EmpresaId", "SerialMaquinaFiscal", "NumeroZ" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReportesZFiscales");

            migrationBuilder.DropColumn(
                name: "NumeroReporteZ",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "SerialMaquinaFiscal",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "ApiKeyAgenteFiscal",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "MapaMediosPagoFiscalJson",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "PuertoComFiscal",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "SerialMaquinaFiscal",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "UrlAgenteFiscal",
                table: "Empresa");
        }
    }
}
