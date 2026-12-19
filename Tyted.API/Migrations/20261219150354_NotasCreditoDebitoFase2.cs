using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class NotasCreditoDebitoFase2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ReingresaInventario",
                table: "VentasDetalle",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "AnticipoGeneradoId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DestinoExcedenteNC",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoAnticipoGeneradoUSD",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoReembolsoUSD",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "RebajaCxcUSD",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "AjustesHonorariosMedicos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    MedicoId = table.Column<int>(type: "integer", nullable: false),
                    FacturaOrigenId = table.Column<int>(type: "integer", nullable: false),
                    NotaAjusteId = table.Column<int>(type: "integer", nullable: false),
                    DetalleNotaId = table.Column<int>(type: "integer", nullable: true),
                    DetalleFacturaOrigenId = table.Column<int>(type: "integer", nullable: true),
                    TipoAjuste = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    NumeroNota = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    NumeroFacturaOrigen = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    DescripcionServicio = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    YaEstabaLiquidado = table.Column<bool>(type: "boolean", nullable: false),
                    LiquidacionOrigenId = table.Column<int>(type: "integer", nullable: true),
                    MontoBrutoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoBrutoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeComisionClinica = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    NetoMedicoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    NetoMedicoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LiquidacionAplicadaId = table.Column<int>(type: "integer", nullable: true),
                    UsuarioAutorizador = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FechaRegistro = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Observacion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AjustesHonorariosMedicos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AjustesHonorariosMedicos_Medicos_MedicoId",
                        column: x => x.MedicoId,
                        principalTable: "Medicos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AjustesHonorariosMedicos_EmpresaId_MedicoId_Estado",
                table: "AjustesHonorariosMedicos",
                columns: new[] { "EmpresaId", "MedicoId", "Estado" });

            migrationBuilder.CreateIndex(
                name: "IX_AjustesHonorariosMedicos_EmpresaId_NotaAjusteId",
                table: "AjustesHonorariosMedicos",
                columns: new[] { "EmpresaId", "NotaAjusteId" });

            migrationBuilder.CreateIndex(
                name: "IX_AjustesHonorariosMedicos_MedicoId",
                table: "AjustesHonorariosMedicos",
                column: "MedicoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AjustesHonorariosMedicos");

            migrationBuilder.DropColumn(
                name: "ReingresaInventario",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "AnticipoGeneradoId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "DestinoExcedenteNC",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoAnticipoGeneradoUSD",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoReembolsoUSD",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "RebajaCxcUSD",
                table: "Ventas");
        }
    }
}
