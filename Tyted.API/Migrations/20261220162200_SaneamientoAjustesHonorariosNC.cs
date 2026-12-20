using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class SaneamientoAjustesHonorariosNC : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Estado",
                table: "AjustesHonorariosMedicos",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.Sql(@"
UPDATE ""AjustesHonorariosMedicos"" a
SET ""Estado"" = 'COMPENSADO_AUTO'
FROM ""Ventas"" v
WHERE a.""FacturaOrigenId"" = v.""Id""
  AND a.""TipoAjuste"" = 'DEBITO_NC'
  AND a.""Estado"" = 'PENDIENTE'
  AND a.""YaEstabaLiquidado"" = FALSE
  AND NOT EXISTS (
      SELECT 1
      FROM ""LiquidacionesMedicosDetalles"" lmd
      INNER JOIN ""LiquidacionesMedicos"" lm ON lm.""Id"" = lmd.""LiquidacionMedicoId""
      WHERE lmd.""VentaDetalleId"" = a.""DetalleFacturaOrigenId""
        AND lm.""Estado"" <> 'Anulada'
  )
  AND (
      v.""EstadoFiscal"" = 'ANULADA_NC'
      OR v.""IsAnulada"" = TRUE
      OR (
          a.""DetalleFacturaOrigenId"" IS NOT NULL
          AND COALESCE((
              SELECT CASE WHEN vd.""SubtotalLineaMonedaBase"" > 0 THEN vd.""SubtotalLineaMonedaBase"" ELSE vd.""TotalLineaMonedaBase"" END
              FROM ""VentasDetalle"" vd
              WHERE vd.""IdDetalle"" = a.""DetalleFacturaOrigenId""
          ), 0) <= COALESCE((
              SELECT SUM(a2.""MontoBrutoUSD"")
              FROM ""AjustesHonorariosMedicos"" a2
              WHERE a2.""DetalleFacturaOrigenId"" = a.""DetalleFacturaOrigenId""
                AND a2.""TipoAjuste"" = 'DEBITO_NC'
                AND a2.""Estado"" <> 'ANULADO'
                AND a2.""YaEstabaLiquidado"" = FALSE
          ), 0) + 0.005
      )
  );

UPDATE ""AjustesHonorariosMedicos"" a
SET ""Estado"" = 'APLICADO_EN_PENDIENTE'
WHERE a.""TipoAjuste"" = 'DEBITO_NC'
  AND a.""Estado"" = 'PENDIENTE'
  AND a.""YaEstabaLiquidado"" = FALSE;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE ""AjustesHonorariosMedicos""
SET ""Estado"" = 'PENDIENTE'
WHERE ""Estado"" IN ('APLICADO_EN_PENDIENTE', 'COMPENSADO_AUTO');
");

            migrationBuilder.AlterColumn<string>(
                name: "Estado",
                table: "AjustesHonorariosMedicos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(30)",
                oldMaxLength: 30);
        }
    }
}
