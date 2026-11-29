using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class MultiEmpresaEntidadesOperativas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Paciente",
                table: "Ventas",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "Proveedores",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ConceptoOperacionalId",
                table: "Productos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "Productos",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "EsServicio",
                table: "Productos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "InventarioMovimientos",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "CuentasPorPagar",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "CuentasPorCobrar",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ConceptoOperacionalId",
                table: "ComprasDetalle",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "ComprasDetalle",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "Clientes",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "Categorias",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("UPDATE \"Proveedores\" SET \"EmpresaId\" = 1 WHERE \"EmpresaId\" = 0;");
            migrationBuilder.Sql("UPDATE \"Productos\" SET \"EmpresaId\" = 1 WHERE \"EmpresaId\" = 0;");
            migrationBuilder.Sql("UPDATE \"InventarioMovimientos\" SET \"EmpresaId\" = 1 WHERE \"EmpresaId\" = 0;");
            migrationBuilder.Sql("UPDATE \"CuentasPorPagar\" SET \"EmpresaId\" = 1 WHERE \"EmpresaId\" = 0;");
            migrationBuilder.Sql("UPDATE \"CuentasPorCobrar\" SET \"EmpresaId\" = 1 WHERE \"EmpresaId\" = 0;");
            migrationBuilder.Sql("UPDATE \"ComprasDetalle\" SET \"EmpresaId\" = 1 WHERE \"EmpresaId\" = 0;");
            migrationBuilder.Sql("UPDATE \"Clientes\" SET \"EmpresaId\" = 1 WHERE \"EmpresaId\" = 0;");
            migrationBuilder.Sql("UPDATE \"Categorias\" SET \"EmpresaId\" = 1 WHERE \"EmpresaId\" = 0;");

            migrationBuilder.CreateIndex(
                name: "IX_Proveedores_EmpresaId",
                table: "Proveedores",
                column: "EmpresaId");

            migrationBuilder.CreateIndex(
                name: "IX_Productos_ConceptoOperacionalId",
                table: "Productos",
                column: "ConceptoOperacionalId");

            migrationBuilder.CreateIndex(
                name: "IX_Productos_EmpresaId",
                table: "Productos",
                column: "EmpresaId");

            migrationBuilder.CreateIndex(
                name: "IX_InventarioMovimientos_EmpresaId",
                table: "InventarioMovimientos",
                column: "EmpresaId");

            migrationBuilder.CreateIndex(
                name: "IX_CuentasPorPagar_EmpresaId",
                table: "CuentasPorPagar",
                column: "EmpresaId");

            migrationBuilder.CreateIndex(
                name: "IX_CuentasPorCobrar_EmpresaId",
                table: "CuentasPorCobrar",
                column: "EmpresaId");

            migrationBuilder.CreateIndex(
                name: "IX_ComprasDetalle_ConceptoOperacionalId",
                table: "ComprasDetalle",
                column: "ConceptoOperacionalId");

            migrationBuilder.CreateIndex(
                name: "IX_Clientes_EmpresaId",
                table: "Clientes",
                column: "EmpresaId");

            migrationBuilder.CreateIndex(
                name: "IX_Categorias_EmpresaId",
                table: "Categorias",
                column: "EmpresaId");

            migrationBuilder.AddForeignKey(
                name: "FK_ComprasDetalle_ConceptosOperacionales_ConceptoOperacionalId",
                table: "ComprasDetalle",
                column: "ConceptoOperacionalId",
                principalTable: "ConceptosOperacionales",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Productos_ConceptosOperacionales_ConceptoOperacionalId",
                table: "Productos",
                column: "ConceptoOperacionalId",
                principalTable: "ConceptosOperacionales",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ComprasDetalle_ConceptosOperacionales_ConceptoOperacionalId",
                table: "ComprasDetalle");

            migrationBuilder.DropForeignKey(
                name: "FK_Productos_ConceptosOperacionales_ConceptoOperacionalId",
                table: "Productos");

            migrationBuilder.DropIndex(
                name: "IX_Proveedores_EmpresaId",
                table: "Proveedores");

            migrationBuilder.DropIndex(
                name: "IX_Productos_ConceptoOperacionalId",
                table: "Productos");

            migrationBuilder.DropIndex(
                name: "IX_Productos_EmpresaId",
                table: "Productos");

            migrationBuilder.DropIndex(
                name: "IX_InventarioMovimientos_EmpresaId",
                table: "InventarioMovimientos");

            migrationBuilder.DropIndex(
                name: "IX_CuentasPorPagar_EmpresaId",
                table: "CuentasPorPagar");

            migrationBuilder.DropIndex(
                name: "IX_CuentasPorCobrar_EmpresaId",
                table: "CuentasPorCobrar");

            migrationBuilder.DropIndex(
                name: "IX_ComprasDetalle_ConceptoOperacionalId",
                table: "ComprasDetalle");

            migrationBuilder.DropIndex(
                name: "IX_Clientes_EmpresaId",
                table: "Clientes");

            migrationBuilder.DropIndex(
                name: "IX_Categorias_EmpresaId",
                table: "Categorias");

            migrationBuilder.DropColumn(
                name: "Paciente",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "ConceptoOperacionalId",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "EsServicio",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "InventarioMovimientos");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "CuentasPorPagar");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "CuentasPorCobrar");

            migrationBuilder.DropColumn(
                name: "ConceptoOperacionalId",
                table: "ComprasDetalle");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "ComprasDetalle");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "Clientes");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "Categorias");
        }
    }
}
