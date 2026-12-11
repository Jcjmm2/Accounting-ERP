using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AgregarRetencionesIvaRecibidas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RetencionesIvaRecibidas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    ClienteId = table.Column<int>(type: "integer", nullable: false),
                    NumeroComprobante = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TipoTransaccion = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    FechaComprobante = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FechaRecepcion = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    PorcentajeRetencion = table.Column<int>(type: "integer", nullable: false),
                    MontoTotalRetenidoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CuentaContrapartidaClave = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Observacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Usuario = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FechaRegistro = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    AbonoCxcId = table.Column<int>(type: "integer", nullable: true),
                    AsientoContableId = table.Column<int>(type: "integer", nullable: true),
                    AsientoReversoId = table.Column<int>(type: "integer", nullable: true),
                    FechaAnulacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    MotivoAnulacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetencionesIvaRecibidas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RetencionesIvaRecibidas_Clientes_ClienteId",
                        column: x => x.ClienteId,
                        principalTable: "Clientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RetencionesIvaRecibidasDetalles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RetencionIvaRecibidaId = table.Column<int>(type: "integer", nullable: false),
                    VentaId = table.Column<int>(type: "integer", nullable: true),
                    NumeroFacturaAfectada = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    FechaFacturaAfectada = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    BaseImponibleBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    IvaFacturaBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    IvaRetenidoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetencionesIvaRecibidasDetalles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RetencionesIvaRecibidasDetalles_RetencionesIvaRecibidas_Ret~",
                        column: x => x.RetencionIvaRecibidaId,
                        principalTable: "RetencionesIvaRecibidas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RetencionesIvaRecibidasDetalles_Ventas_VentaId",
                        column: x => x.VentaId,
                        principalTable: "Ventas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RetencionesIvaRecibidas_ClienteId",
                table: "RetencionesIvaRecibidas",
                column: "ClienteId");

            migrationBuilder.CreateIndex(
                name: "IX_RetencionesIvaRecibidas_EmpresaId_FechaRecepcion_Estado",
                table: "RetencionesIvaRecibidas",
                columns: new[] { "EmpresaId", "FechaRecepcion", "Estado" });

            migrationBuilder.CreateIndex(
                name: "IX_RetencionesIvaRecibidas_EmpresaId_NumeroComprobante",
                table: "RetencionesIvaRecibidas",
                columns: new[] { "EmpresaId", "NumeroComprobante" },
                unique: true,
                filter: "\"Estado\" = 'Vigente'");

            migrationBuilder.CreateIndex(
                name: "IX_RetencionesIvaRecibidasDetalles_RetencionIvaRecibidaId",
                table: "RetencionesIvaRecibidasDetalles",
                column: "RetencionIvaRecibidaId");

            migrationBuilder.CreateIndex(
                name: "IX_RetencionesIvaRecibidasDetalles_VentaId",
                table: "RetencionesIvaRecibidasDetalles",
                column: "VentaId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RetencionesIvaRecibidasDetalles");

            migrationBuilder.DropTable(
                name: "RetencionesIvaRecibidas");
        }
    }
}
