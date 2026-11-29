using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class FacturacionTercerosEsquemaA : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EsCuentaDeTerceros",
                table: "VentasDetalle",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MedicoId",
                table: "VentasDetalle",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MedicoNombre",
                table: "VentasDetalle",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MedicoRif",
                table: "VentasDetalle",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeComisionClinica",
                table: "VentasDetalle",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "CedulaHistoria",
                table: "Ventas",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ContieneTerceros",
                table: "Ventas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "CuentaCajaId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FormatoEmision",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MedicoTratanteId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroCartaAval",
                table: "Ventas",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PacienteId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsPaciente",
                table: "Clientes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaNacimiento",
                table: "Clientes",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroHistoriaClinica",
                table: "Clientes",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Medicos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    NombreCompleto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Rif = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Especialidad = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    RegistroMpps = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    PorcentajeComisionClinica = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    CuentaContablePasivo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Medicos", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Medicos_EmpresaId",
                table: "Medicos",
                column: "EmpresaId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Medicos");

            migrationBuilder.DropColumn(
                name: "EsCuentaDeTerceros",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "MedicoId",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "MedicoNombre",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "MedicoRif",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "PorcentajeComisionClinica",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "CedulaHistoria",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "ContieneTerceros",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "CuentaCajaId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FormatoEmision",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MedicoTratanteId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "NumeroCartaAval",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "PacienteId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "EsPaciente",
                table: "Clientes");

            migrationBuilder.DropColumn(
                name: "FechaNacimiento",
                table: "Clientes");

            migrationBuilder.DropColumn(
                name: "NumeroHistoriaClinica",
                table: "Clientes");
        }
    }
}
