using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class CasheaExcedenteClienteAnticipo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AnticipoPacienteGeneradoId",
                table: "LotesLiquidacionCashea",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DestinoExcedenteCliente",
                table: "LotesLiquidacionCashea",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoExcedenteClienteBs",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoExcedenteClienteUSD",
                table: "LotesLiquidacionCashea",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "MotivoExcedenteCliente",
                table: "LotesLiquidacionCashea",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupervisorAutorizadorExcedente",
                table: "LotesLiquidacionCashea",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TieneIncidenciaExcedente",
                table: "LotesLiquidacionCashea",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LoteCasheaOrigenId",
                table: "AnticiposPacientes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnticiposPacientes_LoteCasheaOrigenId",
                table: "AnticiposPacientes",
                column: "LoteCasheaOrigenId");

            migrationBuilder.AddForeignKey(
                name: "FK_AnticiposPacientes_LotesLiquidacionCashea_LoteCasheaOrigenId",
                table: "AnticiposPacientes",
                column: "LoteCasheaOrigenId",
                principalTable: "LotesLiquidacionCashea",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AnticiposPacientes_LotesLiquidacionCashea_LoteCasheaOrigenId",
                table: "AnticiposPacientes");

            migrationBuilder.DropIndex(
                name: "IX_AnticiposPacientes_LoteCasheaOrigenId",
                table: "AnticiposPacientes");

            migrationBuilder.DropColumn(
                name: "AnticipoPacienteGeneradoId",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "DestinoExcedenteCliente",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoExcedenteClienteBs",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MontoExcedenteClienteUSD",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "MotivoExcedenteCliente",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "SupervisorAutorizadorExcedente",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "TieneIncidenciaExcedente",
                table: "LotesLiquidacionCashea");

            migrationBuilder.DropColumn(
                name: "LoteCasheaOrigenId",
                table: "AnticiposPacientes");
        }
    }
}
