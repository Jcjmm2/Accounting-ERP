using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class PuenteCajaBancos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MovimientosCaja_CajaSesiones_CajaSesionId",
                table: "MovimientosCaja");

            migrationBuilder.AlterColumn<int>(
                name: "CajaSesionId",
                table: "MovimientosCaja",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "AsientoLiquidacionId",
                table: "MovimientosCaja",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuentaBancariaSugeridaId",
                table: "MovimientosCaja",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuentaContableCajaId",
                table: "MovimientosCaja",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "MovimientosCaja",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "EstadoLiquidacion",
                table: "MovimientosCaja",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "MetodoPago",
                table: "MovimientosCaja",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Moneda",
                table: "MovimientosCaja",
                type: "character varying(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "MovimientoBancarioId",
                table: "MovimientosCaja",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrigenId",
                table: "MovimientosCaja",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OrigenModulo",
                table: "MovimientosCaja",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Referencia",
                table: "MovimientosCaja",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosCaja_CuentaBancariaSugeridaId",
                table: "MovimientosCaja",
                column: "CuentaBancariaSugeridaId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosCaja_EmpresaId_EstadoLiquidacion_MetodoPago",
                table: "MovimientosCaja",
                columns: new[] { "EmpresaId", "EstadoLiquidacion", "MetodoPago" });

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosCaja_MovimientoBancarioId",
                table: "MovimientosCaja",
                column: "MovimientoBancarioId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosCaja_OrigenModulo_OrigenId",
                table: "MovimientosCaja",
                columns: new[] { "OrigenModulo", "OrigenId" });

            migrationBuilder.AddForeignKey(
                name: "FK_MovimientosCaja_CajaSesiones_CajaSesionId",
                table: "MovimientosCaja",
                column: "CajaSesionId",
                principalTable: "CajaSesiones",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_MovimientosCaja_CuentasBancarias_CuentaBancariaSugeridaId",
                table: "MovimientosCaja",
                column: "CuentaBancariaSugeridaId",
                principalTable: "CuentasBancarias",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_MovimientosCaja_MovimientosBancarios_MovimientoBancarioId",
                table: "MovimientosCaja",
                column: "MovimientoBancarioId",
                principalTable: "MovimientosBancarios",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MovimientosCaja_CajaSesiones_CajaSesionId",
                table: "MovimientosCaja");

            migrationBuilder.DropForeignKey(
                name: "FK_MovimientosCaja_CuentasBancarias_CuentaBancariaSugeridaId",
                table: "MovimientosCaja");

            migrationBuilder.DropForeignKey(
                name: "FK_MovimientosCaja_MovimientosBancarios_MovimientoBancarioId",
                table: "MovimientosCaja");

            migrationBuilder.DropIndex(
                name: "IX_MovimientosCaja_CuentaBancariaSugeridaId",
                table: "MovimientosCaja");

            migrationBuilder.DropIndex(
                name: "IX_MovimientosCaja_EmpresaId_EstadoLiquidacion_MetodoPago",
                table: "MovimientosCaja");

            migrationBuilder.DropIndex(
                name: "IX_MovimientosCaja_MovimientoBancarioId",
                table: "MovimientosCaja");

            migrationBuilder.DropIndex(
                name: "IX_MovimientosCaja_OrigenModulo_OrigenId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "AsientoLiquidacionId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "CuentaBancariaSugeridaId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "CuentaContableCajaId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "EstadoLiquidacion",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "MetodoPago",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "Moneda",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "MovimientoBancarioId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "OrigenId",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "OrigenModulo",
                table: "MovimientosCaja");

            migrationBuilder.DropColumn(
                name: "Referencia",
                table: "MovimientosCaja");

            migrationBuilder.AlterColumn<int>(
                name: "CajaSesionId",
                table: "MovimientosCaja",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MovimientosCaja_CajaSesiones_CajaSesionId",
                table: "MovimientosCaja",
                column: "CajaSesionId",
                principalTable: "CajaSesiones",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
