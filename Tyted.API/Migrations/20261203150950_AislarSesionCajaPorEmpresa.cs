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
                UPDATE "CajaSesiones" AS caja
                SET "EmpresaId" = COALESCE(
                    (
                        SELECT MIN(v."EmpresaId")
                        FROM "Ventas" AS v
                        WHERE v."Usuario" = caja."Usuario"
                          AND v."FechaVenta" >= caja."FechaApertura"
                          AND v."FechaVenta" <= COALESCE(caja."FechaCierre", NOW())
                        HAVING COUNT(DISTINCT v."EmpresaId") = 1
                    ),
                    (
                        SELECT MIN(ue."EmpresaId")
                        FROM "Usuarios" AS usuario
                        INNER JOIN "UsuariosEmpresas" AS ue ON ue."UsuarioId" = usuario."Id"
                        WHERE usuario."Username" = caja."Usuario"
                          AND ue."Activo" = TRUE
                        HAVING COUNT(DISTINCT ue."EmpresaId") = 1
                    ),
                    (SELECT MIN("Id") FROM "Empresa"),
                    1
                )
                WHERE caja."EmpresaId" IS NULL;

                UPDATE "CajaSesiones" AS c1
                SET "IsAbierta" = FALSE,
                    "FechaCierre" = COALESCE(c1."FechaCierre", NOW()),
                    "ObservacionesCierre" = COALESCE(c1."ObservacionesCierre", '') || ' [Cerrada automáticamente en migración multiempresa]'
                WHERE c1."IsAbierta" = TRUE
                  AND EXISTS (
                      SELECT 1
                      FROM "CajaSesiones" AS c2
                      WHERE c2."EmpresaId" = c1."EmpresaId"
                        AND COALESCE(c2."Usuario", '') = COALESCE(c1."Usuario", '')
                        AND c2."IsAbierta" = TRUE
                        AND c2."Id" > c1."Id"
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
