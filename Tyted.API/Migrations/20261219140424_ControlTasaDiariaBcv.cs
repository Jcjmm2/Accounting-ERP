using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class ControlTasaDiariaBcv : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ConfirmacionesTasasDiarias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    FechaTrabajo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ValorTasaConfirmada = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    FechaValorBcv = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    OrigenConfirmacion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    UsuarioResponsable = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    FechaConfirmacionUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    TasaDeCambioId = table.Column<int>(type: "integer", nullable: true),
                    Observacion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConfirmacionesTasasDiarias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConfirmacionesTasasDiarias_Empresa_EmpresaId",
                        column: x => x.EmpresaId,
                        principalTable: "Empresa",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TasasBcvConsultasCache",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FechaConsultaUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FechaTrabajoVen = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ValorBcv = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    FechaValorBcv = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Fuente = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Exitosa = table.Column<bool>(type: "boolean", nullable: false),
                    DetalleError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TasasBcvConsultasCache", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConfirmacionesTasasDiarias_EmpresaId_FechaTrabajo",
                table: "ConfirmacionesTasasDiarias",
                columns: new[] { "EmpresaId", "FechaTrabajo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TasasBcvConsultasCache_FechaTrabajoVen_FechaConsultaUtc",
                table: "TasasBcvConsultasCache",
                columns: new[] { "FechaTrabajoVen", "FechaConsultaUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConfirmacionesTasasDiarias");

            migrationBuilder.DropTable(
                name: "TasasBcvConsultasCache");
        }
    }
}
