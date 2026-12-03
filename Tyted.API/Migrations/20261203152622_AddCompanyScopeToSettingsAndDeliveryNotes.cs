using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyScopeToSettingsAndDeliveryNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "NotasEntregaCompra",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM "NotasEntregaCompra" AS nota
                        LEFT JOIN "Proveedores" AS proveedor
                            ON proveedor."CodigoProv" = nota."ProveedorId"
                        WHERE proveedor."CodigoProv" IS NULL
                    ) THEN
                        RAISE EXCEPTION 'No se puede asignar EmpresaId a todas las notas de entrega legacy. Corrija sus proveedores antes de migrar.';
                    END IF;
                END $$;

                UPDATE "NotasEntregaCompra"
                SET "EmpresaId" = (
                    SELECT "EmpresaId"
                    FROM "Proveedores"
                    WHERE "CodigoProv" = "NotasEntregaCompra"."ProveedorId"
                );
                """);

            migrationBuilder.AlterColumn<int>(
                name: "EmpresaId",
                table: "NotasEntregaCompra",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "EmpresaConfigs",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmpresaConfigs_EmpresaId_Clave",
                table: "EmpresaConfigs",
                columns: new[] { "EmpresaId", "Clave" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EmpresaConfigs_EmpresaId_Clave",
                table: "EmpresaConfigs");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "NotasEntregaCompra");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "EmpresaConfigs");
        }
    }
}
