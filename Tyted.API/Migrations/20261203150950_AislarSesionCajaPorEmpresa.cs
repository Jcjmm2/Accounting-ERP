using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AislarSesionCajaPorEmpresa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CajaSesionId",
                table: "Ventas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "CajaSesiones",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT caja."Id"
                        FROM "CajaSesiones" AS caja
                        LEFT JOIN "Usuarios" AS usuario ON usuario."Username" = caja."Usuario"
                        LEFT JOIN "UsuariosEmpresas" AS ue
                            ON ue."UsuarioId" = usuario."Id" AND ue."Activo" = TRUE
                        GROUP BY caja."Id"
                        HAVING COUNT(ue."EmpresaId") <> 1
                    ) THEN
                        RAISE EXCEPTION 'No se puede asignar EmpresaId a todas las sesiones de caja legacy. Corrija sus asignaciones de usuario antes de migrar.';
                    END IF;
                END $$;

                UPDATE "CajaSesiones" AS caja
                SET "EmpresaId" = (
                    (
                        SELECT MIN(ue."EmpresaId")
                        FROM "Usuarios" AS usuario
                        INNER JOIN "UsuariosEmpresas" AS ue ON ue."UsuarioId" = usuario."Id"
                        WHERE usuario."Username" = caja."Usuario"
                          AND ue."Activo" = TRUE
                        HAVING COUNT(*) = 1
                    )
                );
                """);

            migrationBuilder.AlterColumn<int>(
                name: "EmpresaId",
                table: "CajaSesiones",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Ventas_CajaSesionId",
                table: "Ventas",
                column: "CajaSesionId");

            migrationBuilder.CreateIndex(
                name: "IX_CajaSesiones_EmpresaId_Usuario_IsAbierta",
                table: "CajaSesiones",
                columns: new[] { "EmpresaId", "Usuario", "IsAbierta" },
                unique: true,
                filter: "\"IsAbierta\" = TRUE");

            migrationBuilder.AddForeignKey(
                name: "FK_Ventas_CajaSesiones_CajaSesionId",
                table: "Ventas",
                column: "CajaSesionId",
                principalTable: "CajaSesiones",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Ventas_CajaSesiones_CajaSesionId",
                table: "Ventas");

            migrationBuilder.DropIndex(
                name: "IX_Ventas_CajaSesionId",
                table: "Ventas");

            migrationBuilder.DropIndex(
                name: "IX_CajaSesiones_EmpresaId_Usuario_IsAbierta",
                table: "CajaSesiones");

            migrationBuilder.DropColumn(
                name: "CajaSesionId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "CajaSesiones");
        }
    }
}
