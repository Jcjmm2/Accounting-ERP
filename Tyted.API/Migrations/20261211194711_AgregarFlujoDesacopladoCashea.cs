using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AgregarFlujoDesacopladoCashea : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Estado",
                table: "LotesLiquidacionCashea",
                type: "character varying(35)",
                maxLength: 35,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AddColumn<int>(
                name: "AsientoCierreFiscalId",
                table: "LotesLiquidacionCashea",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AsientoFactoringId",
                table: "LotesLiquidacionCashea",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "BaseImponibleFacturaBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaCertificadoBursatil",
                table: "LotesLiquidacionCashea",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaFacturaCashea",
                table: "LotesLiquidacionCashea",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaFinPeriodo",
                table: "LotesLiquidacionCashea",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaInicioPeriodo",
                table: "LotesLiquidacionCashea",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "IvaFacturaBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoAjustesCancelacionesUSD",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoAnticipoComisionBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoAnticipoFactoringBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoCuponesUSD",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoErroresBancariosUSD",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoPasivoProvRetIslrBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoPasivoProvRetIvaBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "PoliticaMomento1Aplicada",
                table: "LotesLiquidacionCashea",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "RetencionIslrSeniatBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "RetencionIvaSeniatBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TasaFacturaCasheaBCV",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TieneCertificadoBursatil",
                table: "LotesLiquidacionCashea",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "TieneFacturaFiscal",
                table: "LotesLiquidacionCashea",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CuentaDifCambioFacturaCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CuentaDifRedondeoIvaCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CuentaDifRetIslrCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CuentaDifRetIvaCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CuentaGastoAnticipadoComisionCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CuentaGastoAnticipadoFactoringCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CuentaIvaGastoExentoCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CuentaIvaPorDocumentarCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CuentaPasivoProvRetencionesCodigo",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DestinoIvaComision",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PoliticaMomento1",
                table: "CasheaConfigsEmpresa",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "UmbralDifMontoUSD",
                table: "CasheaConfigsEmpresa",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "UmbralDifPorcentaje",
                table: "CasheaConfigsEmpresa",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "CasheaLotesDiferencias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CasheaLoteId = table.Column<int>(type: "integer", nullable: false),
                    ConceptoCodigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Naturaleza = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    MontoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    EquivalenteUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    SuperoUmbral = table.Column<bool>(type: "boolean", nullable: false),
                    ConfirmadoPorUsuarioId = table.Column<int>(type: "integer", nullable: true),
                    FechaRegistro = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CasheaLotesDiferencias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CasheaLotesDiferencias_LotesLiquidacionCashea_CasheaLoteId",
                        column: x => x.CasheaLoteId,
                        principalTable: "LotesLiquidacionCashea",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CasheaLotesDiferencias_CasheaLoteId",
                table: "CasheaLotesDiferencias",
                column: "CasheaLoteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CasheaLotesDiferencias");

            migrationBuilder.DropColumn(
                name: "AsientoCierreFiscalId",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "AsientoFactoringId",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "BaseImponibleFacturaBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "FechaCertificadoBursatil",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "FechaFacturaCashea",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "FechaFinPeriodo",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "FechaInicioPeriodo",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "IvaFacturaBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoAjustesCancelacionesUSD",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoAnticipoComisionBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoAnticipoFactoringBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoCuponesUSD",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoErroresBancariosUSD",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoPasivoProvRetIslrBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoPasivoProvRetIvaBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "PoliticaMomento1Aplicada",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "RetencionIslrSeniatBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "RetencionIvaSeniatBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "TasaFacturaCasheaBCV",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "TieneCertificadoBursatil",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "TieneFacturaFiscal",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "CuentaDifCambioFacturaCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "CuentaDifRedondeoIvaCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "CuentaDifRetIslrCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "CuentaDifRetIvaCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "CuentaGastoAnticipadoComisionCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "CuentaGastoAnticipadoFactoringCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "CuentaIvaGastoExentoCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "CuentaIvaPorDocumentarCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "CuentaPasivoProvRetencionesCodigo",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "DestinoIvaComision",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "PoliticaMomento1",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "UmbralDifMontoUSD",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.DropColumn(
                name: "UmbralDifPorcentaje",
                table: "CasheaConfigsEmpresa");

            migrationBuilder.AlterColumn<string>(
                name: "Estado",
                table: "LotesLiquidacionCashea",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(35)",
                oldMaxLength: 35);
        }
    }
}
