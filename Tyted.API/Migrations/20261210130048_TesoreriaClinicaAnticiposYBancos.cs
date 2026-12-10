using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class TesoreriaClinicaAnticiposYBancos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EsVentaMixta",
                table: "Ventas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "FinanciadorTipo",
                table: "Ventas",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoInicialPagadoUSD",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAplicadoAnticiposUSD",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAplicadoAnticiposVES",
                table: "Ventas",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ComisionBancariaBs",
                table: "MovimientosBancarios",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "RetencionIslrPosBs",
                table: "MovimientosBancarios",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "AnticiposPacientes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    Fecha = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    PacienteId = table.Column<int>(type: "integer", nullable: false),
                    CajaSesionId = table.Column<int>(type: "integer", nullable: true),
                    Usuario = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Departamento = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    MetodoPago = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CuentaBancariaId = table.Column<int>(type: "integer", nullable: true),
                    Referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    MontoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoVES = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    TasaDeCambio = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    SaldoDisponibleUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    SaldoDisponibleVES = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    Estado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Observacion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    AsientoContableId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnticiposPacientes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnticiposPacientes_CajaSesiones_CajaSesionId",
                        column: x => x.CajaSesionId,
                        principalTable: "CajaSesiones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_AnticiposPacientes_Clientes_PacienteId",
                        column: x => x.PacienteId,
                        principalTable: "Clientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AnticiposPacientes_CuentasBancarias_CuentaBancariaId",
                        column: x => x.CuentaBancariaId,
                        principalTable: "CuentasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "VentasAnticiposAplicados",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EmpresaId = table.Column<int>(type: "integer", nullable: false),
                    VentaId = table.Column<int>(type: "integer", nullable: false),
                    AnticipoPacienteId = table.Column<int>(type: "integer", nullable: false),
                    MontoAplicadoUSD = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    MontoAplicadoVES = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    FechaAplicacion = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VentasAnticiposAplicados", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VentasAnticiposAplicados_AnticiposPacientes_AnticipoPacient~",
                        column: x => x.AnticipoPacienteId,
                        principalTable: "AnticiposPacientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VentasAnticiposAplicados_Ventas_VentaId",
                        column: x => x.VentaId,
                        principalTable: "Ventas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnticiposPacientes_CajaSesionId",
                table: "AnticiposPacientes",
                column: "CajaSesionId");

            migrationBuilder.CreateIndex(
                name: "IX_AnticiposPacientes_CuentaBancariaId",
                table: "AnticiposPacientes",
                column: "CuentaBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_AnticiposPacientes_EmpresaId_Fecha",
                table: "AnticiposPacientes",
                columns: new[] { "EmpresaId", "Fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_AnticiposPacientes_EmpresaId_PacienteId_Estado",
                table: "AnticiposPacientes",
                columns: new[] { "EmpresaId", "PacienteId", "Estado" });

            migrationBuilder.CreateIndex(
                name: "IX_AnticiposPacientes_PacienteId",
                table: "AnticiposPacientes",
                column: "PacienteId");

            migrationBuilder.CreateIndex(
                name: "IX_VentasAnticiposAplicados_AnticipoPacienteId",
                table: "VentasAnticiposAplicados",
                column: "AnticipoPacienteId");

            migrationBuilder.CreateIndex(
                name: "IX_VentasAnticiposAplicados_EmpresaId_AnticipoPacienteId",
                table: "VentasAnticiposAplicados",
                columns: new[] { "EmpresaId", "AnticipoPacienteId" });

            migrationBuilder.CreateIndex(
                name: "IX_VentasAnticiposAplicados_EmpresaId_VentaId",
                table: "VentasAnticiposAplicados",
                columns: new[] { "EmpresaId", "VentaId" });

            migrationBuilder.CreateIndex(
                name: "IX_VentasAnticiposAplicados_VentaId",
                table: "VentasAnticiposAplicados",
                column: "VentaId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VentasAnticiposAplicados");

            migrationBuilder.DropTable(
                name: "AnticiposPacientes");

            migrationBuilder.DropColumn(
                name: "EsVentaMixta",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FinanciadorTipo",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoInicialPagadoUSD",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "TotalAplicadoAnticiposUSD",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "TotalAplicadoAnticiposVES",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "ComisionBancariaBs",
                table: "MovimientosBancarios");

            migrationBuilder.DropColumn(
                name: "RetencionIslrPosBs",
                table: "MovimientosBancarios");
        }
    }
}
