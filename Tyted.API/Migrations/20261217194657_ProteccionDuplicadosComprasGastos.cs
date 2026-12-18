using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class ProteccionDuplicadosComprasGastos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Consulta sugerida de saneamiento previo en caso de existir duplicados históricos:
            // SELECT "EmpresaId", "CodigoProv", "TipoTransaccion", UPPER(BTRIM("NumeroFactura")), COALESCE(UPPER(BTRIM("NumeroControl")), ''), COUNT(*)
            // FROM "Compras"
            // WHERE "IsAnulada" = false AND "CodigoProv" IS NOT NULL AND "NumeroFactura" IS NOT NULL AND BTRIM("NumeroFactura") <> ''
            // GROUP BY 1, 2, 3, 4, 5 HAVING COUNT(*) > 1;
            migrationBuilder.Sql(@"
DO $$
BEGIN
    CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Compras_Unico_Factura_Fiscal""
    ON ""Compras"" (
        ""EmpresaId"",
        ""CodigoProv"",
        ""TipoTransaccion"",
        (UPPER(BTRIM(""NumeroFactura""))),
        (COALESCE(UPPER(BTRIM(""NumeroControl"")), ''))
    )
    WHERE ""IsAnulada"" = false
      AND ""CodigoProv"" IS NOT NULL
      AND ""NumeroFactura"" IS NOT NULL
      AND BTRIM(""NumeroFactura"") <> '';
EXCEPTION WHEN unique_violation THEN
    RAISE NOTICE 'No se pudo crear IX_Compras_Unico_Factura_Fiscal porque existen duplicados históricos en Compras.';
END $$;

DO $$
BEGIN
    CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Gastos_Unico_Factura_Fiscal""
    ON ""Gastos"" (
        ""EmpresaId"",
        ""CodigoProv"",
        ""TipoTransaccion"",
        (UPPER(BTRIM(""NumeroFactura""))),
        (COALESCE(UPPER(BTRIM(""NumeroControl"")), ''))
    )
    WHERE ""IsAnulada"" = false
      AND ""CodigoProv"" IS NOT NULL
      AND ""NumeroFactura"" IS NOT NULL
      AND BTRIM(""NumeroFactura"") <> '';
EXCEPTION WHEN unique_violation THEN
    RAISE NOTICE 'No se pudo crear IX_Gastos_Unico_Factura_Fiscal porque existen duplicados históricos en Gastos.';
END $$;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP INDEX IF EXISTS ""IX_Compras_Unico_Factura_Fiscal"";
DROP INDEX IF EXISTS ""IX_Gastos_Unico_Factura_Fiscal"";
");
        }
    }
}
