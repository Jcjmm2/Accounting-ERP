using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class Fase1MatrizIslrDecreto1808 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EsTarifa2",
                table: "RetencionesIslrEmitidas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EstadoDeclaracion",
                table: "RetencionesIslrEmitidas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "PENDIENTE");

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaDeclaracion",
                table: "RetencionesIslrEmitidas",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LiquidacionMedicoId",
                table: "RetencionesIslrEmitidas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PeriodoEnterado",
                table: "RetencionesIslrEmitidas",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeBaseImponible",
                table: "RetencionesIslrEmitidas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 100m);

            migrationBuilder.AddColumn<decimal>(
                name: "UtAplicada",
                table: "RetencionesIslrEmitidas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AlterColumn<int>(
                name: "DiasCredito",
                table: "Proveedores",
                type: "integer",
                nullable: false,
                defaultValue: 15,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AlterColumn<string>(
                name: "CondicionIva",
                table: "Proveedores",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                defaultValue: "Ordinario",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AlterColumn<bool>(
                name: "Activo",
                table: "Proveedores",
                type: "boolean",
                nullable: false,
                defaultValue: true,
                oldClrType: typeof(bool),
                oldType: "boolean");

            migrationBuilder.AddColumn<bool>(
                name: "EsExentoIslr",
                table: "Proveedores",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EsRadioemisora",
                table: "Proveedores",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SujetoRetencionIslr",
                table: "Productos",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConceptoIslrSugeridoId",
                table: "Medicos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsExentoIslr",
                table: "Medicos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "TipoPersonaISLR",
                table: "Medicos",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "PNR");

            migrationBuilder.AddColumn<string>(
                name: "NumeroControlMedico",
                table: "LiquidacionesMedicos",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroFacturaMedico",
                table: "LiquidacionesMedicos",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IncluirFechaOperacionXml",
                table: "Empresa",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MomentoRetencionIslrDefecto",
                table: "Empresa",
                type: "character varying(25)",
                maxLength: 25,
                nullable: false,
                defaultValue: "ABONO_EN_CUENTA");

            migrationBuilder.AddColumn<bool>(
                name: "Activo",
                table: "ConceptosOperacionales",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoInterno",
                table: "ConceptosOperacionales",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsTarifa2",
                table: "ConceptosOperacionales",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "FactorSustraendoUt",
                table: "ConceptosOperacionales",
                type: "numeric(10,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "PermiteControlNA",
                table: "ConceptosOperacionales",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeBaseImponible",
                table: "ConceptosOperacionales",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 100m);

            migrationBuilder.CreateTable(
                name: "AcumuladosTarifa2Islr",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    AnioFiscal = table.Column<int>(type: "integer", nullable: false),
                    RifSujeto = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    BaseAcumuladaUt = table.Column<decimal>(type: "numeric(18,6)", nullable: false),
                    ImpuestoAcumuladoUt = table.Column<decimal>(type: "numeric(18,6)", nullable: false),
                    BaseAcumuladaBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    RetenidoAcumuladoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    FechaUltimaActualizacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcumuladosTarifa2Islr", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ValoresUnidadTributaria",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Valor = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    FechaVigenciaDesde = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    GacetaOficial = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false),
                    FechaRegistro = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ValoresUnidadTributaria", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RetencionesIslrEmitidas_LiquidacionMedicoId",
                table: "RetencionesIslrEmitidas",
                column: "LiquidacionMedicoId",
                unique: true,
                filter: "\"LiquidacionMedicoId\" IS NOT NULL AND \"Estado\" = 'Emitida'");

            migrationBuilder.CreateIndex(
                name: "IX_Medicos_ConceptoIslrSugeridoId",
                table: "Medicos",
                column: "ConceptoIslrSugeridoId");

            migrationBuilder.CreateIndex(
                name: "IX_ConceptosOperacionales_EmpresaId_CodigoInterno",
                table: "ConceptosOperacionales",
                columns: new[] { "EmpresaId", "CodigoInterno" });

            migrationBuilder.CreateIndex(
                name: "IX_AcumuladosTarifa2Islr_EmpresaId_AnioFiscal_RifSujeto",
                table: "AcumuladosTarifa2Islr",
                columns: new[] { "EmpresaId", "AnioFiscal", "RifSujeto" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ValoresUnidadTributaria_Activo_FechaVigenciaDesde",
                table: "ValoresUnidadTributaria",
                columns: new[] { "Activo", "FechaVigenciaDesde" });

            migrationBuilder.AddForeignKey(
                name: "FK_Medicos_ConceptosOperacionales_ConceptoIslrSugeridoId",
                table: "Medicos",
                column: "ConceptoIslrSugeridoId",
                principalTable: "ConceptosOperacionales",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_RetencionesIslrEmitidas_LiquidacionesMedicos_LiquidacionMed~",
                table: "RetencionesIslrEmitidas",
                column: "LiquidacionMedicoId",
                principalTable: "LiquidacionesMedicos",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Medicos_ConceptosOperacionales_ConceptoIslrSugeridoId",
                table: "Medicos");

            migrationBuilder.DropForeignKey(
                name: "FK_RetencionesIslrEmitidas_LiquidacionesMedicos_LiquidacionMed~",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropTable(
                name: "AcumuladosTarifa2Islr");

            migrationBuilder.DropTable(
                name: "ValoresUnidadTributaria");

            migrationBuilder.DropIndex(
                name: "IX_RetencionesIslrEmitidas_LiquidacionMedicoId",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropIndex(
                name: "IX_Medicos_ConceptoIslrSugeridoId",
                table: "Medicos");

            migrationBuilder.DropIndex(
                name: "IX_ConceptosOperacionales_EmpresaId_CodigoInterno",
                table: "ConceptosOperacionales");

            migrationBuilder.DropColumn(
                name: "EsTarifa2",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropColumn(
                name: "EstadoDeclaracion",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropColumn(
                name: "FechaDeclaracion",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropColumn(
                name: "LiquidacionMedicoId",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropColumn(
                name: "PeriodoEnterado",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropColumn(
                name: "PorcentajeBaseImponible",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropColumn(
                name: "UtAplicada",
                table: "RetencionesIslrEmitidas");

            migrationBuilder.DropColumn(
                name: "EsExentoIslr",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "EsRadioemisora",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "SujetoRetencionIslr",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "ConceptoIslrSugeridoId",
                table: "Medicos");

            migrationBuilder.DropColumn(
                name: "EsExentoIslr",
                table: "Medicos");

            migrationBuilder.DropColumn(
                name: "TipoPersonaISLR",
                table: "Medicos");

            migrationBuilder.DropColumn(
                name: "NumeroControlMedico",
                table: "LiquidacionesMedicos");

            migrationBuilder.DropColumn(
                name: "NumeroFacturaMedico",
                table: "LiquidacionesMedicos");

            migrationBuilder.DropColumn(
                name: "IncluirFechaOperacionXml",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "MomentoRetencionIslrDefecto",
                table: "Empresa");

            migrationBuilder.DropColumn(
                name: "Activo",
                table: "ConceptosOperacionales");

            migrationBuilder.DropColumn(
                name: "CodigoInterno",
                table: "ConceptosOperacionales");

            migrationBuilder.DropColumn(
                name: "EsTarifa2",
                table: "ConceptosOperacionales");

            migrationBuilder.DropColumn(
                name: "FactorSustraendoUt",
                table: "ConceptosOperacionales");

            migrationBuilder.DropColumn(
                name: "PermiteControlNA",
                table: "ConceptosOperacionales");

            migrationBuilder.DropColumn(
                name: "PorcentajeBaseImponible",
                table: "ConceptosOperacionales");

            migrationBuilder.AlterColumn<int>(
                name: "DiasCredito",
                table: "Proveedores",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 15);

            migrationBuilder.AlterColumn<string>(
                name: "CondicionIva",
                table: "Proveedores",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true,
                oldDefaultValue: "Ordinario");

            migrationBuilder.AlterColumn<bool>(
                name: "Activo",
                table: "Proveedores",
                type: "boolean",
                nullable: false,
                oldClrType: typeof(bool),
                oldType: "boolean",
                oldDefaultValue: true);
        }
    }
}
