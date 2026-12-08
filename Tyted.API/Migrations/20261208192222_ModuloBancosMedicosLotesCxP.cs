using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class ModuloBancosMedicosLotesCxP : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CuentaBancariaId",
                table: "VentasPagos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Referencia",
                table: "VentasPagos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroLote",
                table: "VentasDetalle",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductoLoteId",
                table: "VentasDetalle",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroLote",
                table: "InventarioMovimientos",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductoLoteId",
                table: "InventarioMovimientos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaVencimiento",
                table: "ComprasDetalle",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroLote",
                table: "ComprasDetalle",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuentaBancariaId",
                table: "Compras",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuentaCajaBancoId",
                table: "Compras",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReferenciaPago",
                table: "Compras",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuentaBancariaId",
                table: "AbonosCXC",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Referencia",
                table: "AbonosCXC",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AbonosCXP",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    CuentaPorPagarId = table.Column<int>(type: "integer", nullable: false),
                    FechaAbono = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    MontoAbonadoMonedaBase = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TasaDeCambio = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoAbonadoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MetodoPago = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    CuentaContableId = table.Column<int>(type: "integer", nullable: true),
                    CuentaBancariaId = table.Column<int>(type: "integer", nullable: true),
                    Referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    AsientoContableId = table.Column<int>(type: "integer", nullable: true),
                    Notas = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AbonosCXP", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AbonosCXP_CuentasPorPagar_CuentaPorPagarId",
                        column: x => x.CuentaPorPagarId,
                        principalTable: "CuentasPorPagar",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CuentasBancarias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    CuentaContableId = table.Column<int>(type: "integer", nullable: false),
                    Banco = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NumeroCuenta = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    TipoCuenta = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Moneda = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    SaldoInicial = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    FechaSaldoInicial = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Titular = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Activa = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CuentasBancarias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CuentasBancarias_CuentasContables_CuentaContableId",
                        column: x => x.CuentaContableId,
                        principalTable: "CuentasContables",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LiquidacionesMedicos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    NumeroLiquidacion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    MedicoId = table.Column<int>(type: "integer", nullable: false),
                    FechaLiquidacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TotalBrutoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeComisionClinica = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoComisionClinicaUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    NetoMedicoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TasaDeCambio = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TotalBrutoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoComisionClinicaBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeIslr = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoSustraendoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoIslrRetenidoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    NetoAPagarMedicoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    CuentaBancariaId = table.Column<int>(type: "integer", nullable: true),
                    CuentaContableBancoId = table.Column<int>(type: "integer", nullable: true),
                    ReferenciaPago = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FechaPago = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    AsientoLiquidacionId = table.Column<int>(type: "integer", nullable: true),
                    AsientoPagoId = table.Column<int>(type: "integer", nullable: true),
                    Observaciones = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    UsuarioId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LiquidacionesMedicos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LiquidacionesMedicos_Medicos_MedicoId",
                        column: x => x.MedicoId,
                        principalTable: "Medicos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductoLotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    CodigoProd = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NumeroLote = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    FechaVencimiento = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    StockInicial = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    StockDisponible = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    CostoUnitarioUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    CompraId = table.Column<int>(type: "integer", nullable: true),
                    FechaIngreso = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductoLotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductoLotes_Productos_CodigoProd",
                        column: x => x.CodigoProd,
                        principalTable: "Productos",
                        principalColumn: "CodigoProd",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ConciliacionesBancarias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    CuentaBancariaId = table.Column<int>(type: "integer", nullable: false),
                    PeriodoContableId = table.Column<int>(type: "integer", nullable: true),
                    FechaCorte = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    SaldoExtractoBanco = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    SaldoLibros = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PartidasTransitoIngresos = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PartidasTransitoEgresos = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Diferencia = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UsuarioId = table.Column<int>(type: "integer", nullable: false),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    FechaCierre = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Observaciones = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConciliacionesBancarias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConciliacionesBancarias_CuentasBancarias_CuentaBancariaId",
                        column: x => x.CuentaBancariaId,
                        principalTable: "CuentasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExtractosBancariosLineas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    CuentaBancariaId = table.Column<int>(type: "integer", nullable: false),
                    ConciliacionBancariaId = table.Column<int>(type: "integer", nullable: true),
                    Fecha = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Cargo = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Abono = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    SaldoBanco = table.Column<decimal>(type: "numeric(18,4)", nullable: true),
                    Estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtractosBancariosLineas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExtractosBancariosLineas_CuentasBancarias_CuentaBancariaId",
                        column: x => x.CuentaBancariaId,
                        principalTable: "CuentasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MovimientosBancarios",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    CuentaBancariaId = table.Column<int>(type: "integer", nullable: false),
                    AsientoContableId = table.Column<int>(type: "integer", nullable: true),
                    Fecha = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Tipo = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    TipoMovimiento = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Concepto = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    OrigenModulo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    OrigenId = table.Column<int>(type: "integer", nullable: true),
                    MontoMonedaCuenta = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TasaDeCambio = table.Column<decimal>(type: "numeric(18,6)", nullable: false),
                    MontoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    EstadoConciliacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ConciliacionDetalleId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovimientosBancarios", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MovimientosBancarios_CuentasBancarias_CuentaBancariaId",
                        column: x => x.CuentaBancariaId,
                        principalTable: "CuentasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LiquidacionesMedicosDetalles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    LiquidacionMedicoId = table.Column<int>(type: "integer", nullable: false),
                    VentaDetalleId = table.Column<int>(type: "integer", nullable: false),
                    VentaId = table.Column<int>(type: "integer", nullable: false),
                    NumeroFactura = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    FechaVenta = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    DescripcionServicio = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    MontoBrutoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoBrutoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    PorcentajeComisionClinica = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoComisionUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoComisionBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    NetoMedicoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    NetoMedicoBs = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LiquidacionesMedicosDetalles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LiquidacionesMedicosDetalles_LiquidacionesMedicos_Liquidaci~",
                        column: x => x.LiquidacionMedicoId,
                        principalTable: "LiquidacionesMedicos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LiquidacionesMedicosDetalles_VentasDetalle_VentaDetalleId",
                        column: x => x.VentaDetalleId,
                        principalTable: "VentasDetalle",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ConciliacionesDetalles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ConciliacionBancariaId = table.Column<int>(type: "integer", nullable: false),
                    MovimientoBancarioId = table.Column<int>(type: "integer", nullable: true),
                    ExtractoBancarioLineaId = table.Column<int>(type: "integer", nullable: true),
                    TipoCruce = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    MontoConciliado = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    FechaCruce = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConciliacionesDetalles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConciliacionesDetalles_ConciliacionesBancarias_Conciliacion~",
                        column: x => x.ConciliacionBancariaId,
                        principalTable: "ConciliacionesBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ConciliacionesDetalles_ExtractosBancariosLineas_ExtractoBan~",
                        column: x => x.ExtractoBancarioLineaId,
                        principalTable: "ExtractosBancariosLineas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ConciliacionesDetalles_MovimientosBancarios_MovimientoBanca~",
                        column: x => x.MovimientoBancarioId,
                        principalTable: "MovimientosBancarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AbonosCXP_CuentaPorPagarId",
                table: "AbonosCXP",
                column: "CuentaPorPagarId");

            migrationBuilder.CreateIndex(
                name: "IX_AbonosCXP_EmpresaId_CuentaPorPagarId",
                table: "AbonosCXP",
                columns: new[] { "EmpresaId", "CuentaPorPagarId" });

            migrationBuilder.CreateIndex(
                name: "IX_ConciliacionesBancarias_CuentaBancariaId",
                table: "ConciliacionesBancarias",
                column: "CuentaBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_ConciliacionesBancarias_EmpresaId_CuentaBancariaId_FechaCor~",
                table: "ConciliacionesBancarias",
                columns: new[] { "EmpresaId", "CuentaBancariaId", "FechaCorte" });

            migrationBuilder.CreateIndex(
                name: "IX_ConciliacionesDetalles_ConciliacionBancariaId",
                table: "ConciliacionesDetalles",
                column: "ConciliacionBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_ConciliacionesDetalles_ExtractoBancarioLineaId",
                table: "ConciliacionesDetalles",
                column: "ExtractoBancarioLineaId");

            migrationBuilder.CreateIndex(
                name: "IX_ConciliacionesDetalles_MovimientoBancarioId",
                table: "ConciliacionesDetalles",
                column: "MovimientoBancarioId");

            migrationBuilder.CreateIndex(
                name: "IX_CuentasBancarias_CuentaContableId",
                table: "CuentasBancarias",
                column: "CuentaContableId");

            migrationBuilder.CreateIndex(
                name: "IX_CuentasBancarias_EmpresaId_CuentaContableId",
                table: "CuentasBancarias",
                columns: new[] { "EmpresaId", "CuentaContableId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExtractosBancariosLineas_CuentaBancariaId",
                table: "ExtractosBancariosLineas",
                column: "CuentaBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtractosBancariosLineas_EmpresaId_CuentaBancariaId_Fecha",
                table: "ExtractosBancariosLineas",
                columns: new[] { "EmpresaId", "CuentaBancariaId", "Fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacionesMedicos_EmpresaId_NumeroLiquidacion",
                table: "LiquidacionesMedicos",
                columns: new[] { "EmpresaId", "NumeroLiquidacion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacionesMedicos_MedicoId",
                table: "LiquidacionesMedicos",
                column: "MedicoId");

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacionesMedicosDetalles_LiquidacionMedicoId",
                table: "LiquidacionesMedicosDetalles",
                column: "LiquidacionMedicoId");

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacionesMedicosDetalles_VentaDetalleId",
                table: "LiquidacionesMedicosDetalles",
                column: "VentaDetalleId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosBancarios_CuentaBancariaId",
                table: "MovimientosBancarios",
                column: "CuentaBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosBancarios_EmpresaId_CuentaBancariaId_Fecha",
                table: "MovimientosBancarios",
                columns: new[] { "EmpresaId", "CuentaBancariaId", "Fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductoLotes_CodigoProd",
                table: "ProductoLotes",
                column: "CodigoProd");

            migrationBuilder.CreateIndex(
                name: "IX_ProductoLotes_EmpresaId_CodigoProd_NumeroLote",
                table: "ProductoLotes",
                columns: new[] { "EmpresaId", "CodigoProd", "NumeroLote" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AbonosCXP");

            migrationBuilder.DropTable(
                name: "ConciliacionesDetalles");

            migrationBuilder.DropTable(
                name: "LiquidacionesMedicosDetalles");

            migrationBuilder.DropTable(
                name: "ProductoLotes");

            migrationBuilder.DropTable(
                name: "ConciliacionesBancarias");

            migrationBuilder.DropTable(
                name: "ExtractosBancariosLineas");

            migrationBuilder.DropTable(
                name: "MovimientosBancarios");

            migrationBuilder.DropTable(
                name: "LiquidacionesMedicos");

            migrationBuilder.DropTable(
                name: "CuentasBancarias");

            migrationBuilder.DropColumn(
                name: "CuentaBancariaId",
                table: "VentasPagos");

            migrationBuilder.DropColumn(
                name: "Referencia",
                table: "VentasPagos");

            migrationBuilder.DropColumn(
                name: "NumeroLote",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "ProductoLoteId",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "NumeroLote",
                table: "InventarioMovimientos");

            migrationBuilder.DropColumn(
                name: "ProductoLoteId",
                table: "InventarioMovimientos");

            migrationBuilder.DropColumn(
                name: "FechaVencimiento",
                table: "ComprasDetalle");

            migrationBuilder.DropColumn(
                name: "NumeroLote",
                table: "ComprasDetalle");

            migrationBuilder.DropColumn(
                name: "CuentaBancariaId",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "CuentaCajaBancoId",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "ReferenciaPago",
                table: "Compras");

            migrationBuilder.DropColumn(
                name: "CuentaBancariaId",
                table: "AbonosCXC");

            migrationBuilder.DropColumn(
                name: "Referencia",
                table: "AbonosCXC");
        }
    }
}
