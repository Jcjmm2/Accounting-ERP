using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class HistoriasClinicasYAuditoria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "HistoriaClinicaId",
                table: "Clientes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HistoriasClinicas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    NumeroHistoria = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    CorrelativoNumerico = table.Column<int>(type: "integer", nullable: false),
                    CedulaPrincipal = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    NombrePaciente = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FechaNacimiento = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Telefono = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Activa = table.Column<bool>(type: "boolean", nullable: false),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FechaActualizacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistoriasClinicas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HistoriasClinicasAuditoria",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    HistoriaClinicaId = table.Column<int>(type: "integer", nullable: true),
                    TipoEvento = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    HistoriaAnterior = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    HistoriaNueva = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    CedulaAnterior = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CedulaNueva = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    NombreAnterior = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    NombreNuevo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ClienteOrigenId = table.Column<int>(type: "integer", nullable: true),
                    ClienteDestinoId = table.Column<int>(type: "integer", nullable: true),
                    RegistrosReasignados = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    UsuarioSolicitante = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SupervisorAutorizador = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Fecha = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistoriasClinicasAuditoria", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HistoriasClinicasAuditoria_HistoriasClinicas_HistoriaClinic~",
                        column: x => x.HistoriaClinicaId,
                        principalTable: "HistoriasClinicas",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Clientes_EmpresaId_NumeroHistoriaClinica",
                table: "Clientes",
                columns: new[] { "EmpresaId", "NumeroHistoriaClinica" });

            migrationBuilder.CreateIndex(
                name: "IX_Clientes_HistoriaClinicaId",
                table: "Clientes",
                column: "HistoriaClinicaId");

            migrationBuilder.CreateIndex(
                name: "IX_HistoriasClinicas_EmpresaId_CedulaPrincipal",
                table: "HistoriasClinicas",
                columns: new[] { "EmpresaId", "CedulaPrincipal" });

            migrationBuilder.CreateIndex(
                name: "IX_HistoriasClinicas_EmpresaId_NumeroHistoria",
                table: "HistoriasClinicas",
                columns: new[] { "EmpresaId", "NumeroHistoria" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HistoriasClinicasAuditoria_EmpresaId_HistoriaClinicaId_Fecha",
                table: "HistoriasClinicasAuditoria",
                columns: new[] { "EmpresaId", "HistoriaClinicaId", "Fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_HistoriasClinicasAuditoria_HistoriaClinicaId",
                table: "HistoriasClinicasAuditoria",
                column: "HistoriaClinicaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Clientes_HistoriasClinicas_HistoriaClinicaId",
                table: "Clientes",
                column: "HistoriaClinicaId",
                principalTable: "HistoriasClinicas",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Clientes_HistoriasClinicas_HistoriaClinicaId",
                table: "Clientes");

            migrationBuilder.DropTable(
                name: "HistoriasClinicasAuditoria");

            migrationBuilder.DropTable(
                name: "HistoriasClinicas");

            migrationBuilder.DropIndex(
                name: "IX_Clientes_EmpresaId_NumeroHistoriaClinica",
                table: "Clientes");

            migrationBuilder.DropIndex(
                name: "IX_Clientes_HistoriaClinicaId",
                table: "Clientes");

            migrationBuilder.DropColumn(
                name: "HistoriaClinicaId",
                table: "Clientes");
        }
    }
}
