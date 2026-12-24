using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class EstacionesCajaFiscal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EstacionesCaja",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    CodigoEstacion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    TipoEstacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UrlAgenteFiscal = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ApiKeyAgente = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PuertoComDetectado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    SerialMaquinaFiscal = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Activa = table.Column<bool>(type: "boolean", nullable: false),
                    UltimaVerificacionUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EstacionesCaja", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EstacionesCaja_EmpresaId_CodigoEstacion",
                table: "EstacionesCaja",
                columns: new[] { "EmpresaId", "CodigoEstacion" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EstacionesCaja");
        }
    }
}
