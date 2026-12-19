using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class NotasCreditoDebitoFase1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DetalleOrigenId",
                table: "VentasDetalle",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ConfirmacionRetencionFisica",
                table: "Ventas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EsDiferencialCambiario",
                table: "Ventas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EstadoFiscal",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "FacturaOrigenId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MotivoAjuste",
                table: "Ventas",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NotaRevertidaId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TipoAjuste",
                table: "Ventas",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TipoDocumento",
                table: "Ventas",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "UsuarioAnulacionFisica",
                table: "Ventas",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.Sql(@"
                UPDATE ""Ventas"" SET ""TipoDocumento"" = 'FAC' WHERE COALESCE(""TipoDocumento"", '') = '';
                UPDATE ""Ventas"" SET ""EstadoFiscal"" = CASE WHEN ""IsAnulada"" = TRUE THEN 'ANULADA_FISICA' ELSE 'EMITIDA' END WHERE COALESCE(""EstadoFiscal"", '') = '';
            ");

            migrationBuilder.CreateIndex(
                name: "IX_Ventas_EmpresaId_TipoDocumento_NumeroFactura",
                table: "Ventas",
                columns: new[] { "EmpresaId", "TipoDocumento", "NumeroFactura" },
                unique: true,
                filter: "\"Origen\" = 'POS' AND \"NumeroFactura\" IS NOT NULL AND TRIM(\"NumeroFactura\") <> '' AND UPPER(TRIM(\"NumeroFactura\")) <> 'S/N'");

            migrationBuilder.CreateIndex(
                name: "IX_Ventas_FacturaOrigenId",
                table: "Ventas",
                column: "FacturaOrigenId");

            migrationBuilder.CreateIndex(
                name: "IX_Ventas_NotaRevertidaId",
                table: "Ventas",
                column: "NotaRevertidaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Ventas_Ventas_FacturaOrigenId",
                table: "Ventas",
                column: "FacturaOrigenId",
                principalTable: "Ventas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Ventas_Ventas_NotaRevertidaId",
                table: "Ventas",
                column: "NotaRevertidaId",
                principalTable: "Ventas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Ventas_Ventas_FacturaOrigenId",
                table: "Ventas");

            migrationBuilder.DropForeignKey(
                name: "FK_Ventas_Ventas_NotaRevertidaId",
                table: "Ventas");

            migrationBuilder.DropIndex(
                name: "IX_Ventas_EmpresaId_TipoDocumento_NumeroFactura",
                table: "Ventas");

            migrationBuilder.DropIndex(
                name: "IX_Ventas_FacturaOrigenId",
                table: "Ventas");

            migrationBuilder.DropIndex(
                name: "IX_Ventas_NotaRevertidaId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "DetalleOrigenId",
                table: "VentasDetalle");

            migrationBuilder.DropColumn(
                name: "ConfirmacionRetencionFisica",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "EsDiferencialCambiario",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "EstadoFiscal",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FacturaOrigenId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MotivoAjuste",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "NotaRevertidaId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "TipoAjuste",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "TipoDocumento",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "UsuarioAnulacionFisica",
                table: "Ventas");
        }
    }
}
