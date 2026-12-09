using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class ModuloCasheaFactoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CuentasPorCobrar_Ventas_VentaId",
                table: "CuentasPorCobrar");

            migrationBuilder.AddColumn<bool>(
                name: "EsVentaCashea",
                table: "Ventas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoFinanciadoCasheaUSD",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoInicialCasheaUSD",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "NumeroOrdenCashea",
                table: "Ventas",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PlanCasheaId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeAsumeComisionCashea",
                table: "Medicos",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "VentaId",
                table: "CuentasPorCobrar",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "ClienteDeudorId",
                table: "CuentasPorCobrar",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CompraId",
                table: "CuentasPorCobrar",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrdenCasheaId",
                table: "CuentasPorCobrar",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SaldoRevaluadoBs",
                table: "CuentasPorCobrar",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TasaOrigenBCV",
                table: "CuentasPorCobrar",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TasaUltimaRevaluacionBCV",
                table: "CuentasPorCobrar",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TipoCartera",
                table: "CuentasPorCobrar",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CasheaConfigsEmpresa",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    ClienteCasheaId = table.Column<int>(type: "integer", nullable: true),
                    ProveedorCasheaId = table.Column<int>(type: "integer", nullable: true),
                    RazonSocialCashea = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    RifCashea = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CasaBolsaNombre = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    CasaBolsaRif = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CuentaCxcCasheaCodigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CuentaCxcReintegroCodigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CuentaGastoComisionCodigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CuentaGastoFactoringCodigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CuentaDiferencialIngresoCodigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CuentaDiferencialGastoCodigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    CuentaAjusteRedondeoCodigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    PorcentajeIslrComision = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    AplicaRetencionIva = table.Column<bool>(type: "boolean", nullable: false),
                    PorcentajeRetencionIva = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Activa = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CasheaConfigsEmpresa", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LotesLiquidacionCashea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    NumeroLote = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    FechaInicioSemana = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FechaFinSemana = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FechaLiquidacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    TasaLiquidacionBCV = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    NumeroFacturaCashea = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    NumeroControlCashea = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    SoporteCasaBolsa = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    CuentaBancariaId = table.Column<int>(type: "integer", nullable: false),
                    ReferenciaBancaria = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    MontoBrutoFinanciadoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoComisionTecUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoIvaComisionUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoDescuentoFactoringUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoNetoBancarioUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoNetoBancarioBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoIslrRetenidoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoIvaRetenidoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoReintegroRetencionesBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    DiferencialCxcBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    DiferencialComisionesBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    DiferencialTercerosBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    AjusteRedondeoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    CompraCasheaId = table.Column<int>(type: "integer", nullable: true),
                    AsientoCompuestoId = table.Column<int>(type: "integer", nullable: true),
                    MovimientoBancarioId = table.Column<int>(type: "integer", nullable: true),
                    CuentaReintegroId = table.Column<int>(type: "integer", nullable: true),
                    Estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UsuarioId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LotesLiquidacionCashea", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanesCashea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    Nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PorcentajeInicial = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeFinanciado = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeComisionTec = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    AplicaIvaComision = table.Column<bool>(type: "boolean", nullable: false),
                    PorcentajeDescuentoFactoring = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeAsumeClinica = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeAsumeMedico = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    ModoProrrateo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    FechaVigenciaDesde = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FechaVigenciaHasta = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanesCashea", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LotesCasheaDetalles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    LoteLiquidacionCasheaId = table.Column<int>(type: "integer", nullable: false),
                    OrdenCasheaId = table.Column<int>(type: "integer", nullable: true),
                    NumeroOrdenCashea = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    TipoLinea = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    MontoFinanciadoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoComisionTecUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoIvaComisionUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoDescuentoFactoringUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoNetoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TasaEmisionBCV = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    DiferencialCxcBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Notas = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LotesCasheaDetalles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LotesCasheaDetalles_LotesLiquidacionCashea_LoteLiquidacionC~",
                        column: x => x.LoteLiquidacionCasheaId,
                        principalTable: "LotesLiquidacionCashea",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrdenesCashea",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    VentaId = table.Column<int>(type: "integer", nullable: false),
                    CuentaPorCobrarId = table.Column<int>(type: "integer", nullable: true),
                    PlanCasheaId = table.Column<int>(type: "integer", nullable: true),
                    NumeroOrdenCashea = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    NumeroFactura = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    FechaEmision = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    TasaEmisionBCV = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoFacturaUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoInicialUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoFinanciadoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoPendienteUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoPropiosUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoTercerosUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeAsumeClinica = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeAsumeMedico = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Estado = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    LoteLiquidacionCasheaId = table.Column<int>(type: "integer", nullable: true),
                    FechaLiquidacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TasaLiquidacionBCV = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    TasaUltimaRevaluacionBCV = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    FechaUltimaRevaluacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    LiberadoParaMedicos = table.Column<bool>(type: "boolean", nullable: false),
                    Observaciones = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrdenesCashea", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrdenesCashea_CuentasPorCobrar_CuentaPorCobrarId",
                        column: x => x.CuentaPorCobrarId,
                        principalTable: "CuentasPorCobrar",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrdenesCashea_PlanesCashea_PlanCasheaId",
                        column: x => x.PlanCasheaId,
                        principalTable: "PlanesCashea",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrdenesCashea_Ventas_VentaId",
                        column: x => x.VentaId,
                        principalTable: "Ventas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CasheaConfigsEmpresa_EmpresaId",
                table: "CasheaConfigsEmpresa",
                column: "EmpresaId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LotesCasheaDetalles_LoteLiquidacionCasheaId",
                table: "LotesCasheaDetalles",
                column: "LoteLiquidacionCasheaId");

            migrationBuilder.CreateIndex(
                name: "IX_LotesLiquidacionCashea_EmpresaId_NumeroLote",
                table: "LotesLiquidacionCashea",
                columns: new[] { "EmpresaId", "NumeroLote" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrdenesCashea_CuentaPorCobrarId",
                table: "OrdenesCashea",
                column: "CuentaPorCobrarId");

            migrationBuilder.CreateIndex(
                name: "IX_OrdenesCashea_EmpresaId_Estado_FechaEmision",
                table: "OrdenesCashea",
                columns: new[] { "EmpresaId", "Estado", "FechaEmision" });

            migrationBuilder.CreateIndex(
                name: "IX_OrdenesCashea_EmpresaId_NumeroOrdenCashea",
                table: "OrdenesCashea",
                columns: new[] { "EmpresaId", "NumeroOrdenCashea" });

            migrationBuilder.CreateIndex(
                name: "IX_OrdenesCashea_PlanCasheaId",
                table: "OrdenesCashea",
                column: "PlanCasheaId");

            migrationBuilder.CreateIndex(
                name: "IX_OrdenesCashea_VentaId",
                table: "OrdenesCashea",
                column: "VentaId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanesCashea_EmpresaId_Activo",
                table: "PlanesCashea",
                columns: new[] { "EmpresaId", "Activo" });

            migrationBuilder.AddForeignKey(
                name: "FK_CuentasPorCobrar_Ventas_VentaId",
                table: "CuentasPorCobrar",
                column: "VentaId",
                principalTable: "Ventas",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CuentasPorCobrar_Ventas_VentaId",
                table: "CuentasPorCobrar");

            migrationBuilder.DropTable(
                name: "CasheaConfigsEmpresa");

            migrationBuilder.DropTable(
                name: "LotesCasheaDetalles");

            migrationBuilder.DropTable(
                name: "OrdenesCashea");

            migrationBuilder.DropTable(
                name: "LotesLiquidacionCashea");

            migrationBuilder.DropTable(
                name: "PlanesCashea");

            migrationBuilder.DropColumn(
                name: "EsVentaCashea",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoFinanciadoCasheaUSD",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoInicialCasheaUSD",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "NumeroOrdenCashea",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "PlanCasheaId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "PorcentajeAsumeComisionCashea",
                table: "Medicos");

            migrationBuilder.DropColumn(
                name: "ClienteDeudorId",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "CompraId",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "OrdenCasheaId",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "SaldoRevaluadoBs",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "TasaOrigenBCV",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "TasaUltimaRevaluacionBCV",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "TipoCartera",
                table: "CuentasPorCobrar");

            migrationBuilder.AlterColumn<int>(
                name: "VentaId",
                table: "CuentasPorCobrar",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CuentasPorCobrar_Ventas_VentaId",
                table: "CuentasPorCobrar",
                column: "VentaId",
                principalTable: "Ventas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
