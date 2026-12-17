using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class IntegracionConceptosPlanCuentas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CuentaContableId",
                table: "ConceptosOperacionales",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "UsarNombreCuentaContable",
                table: "ConceptosOperacionales",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConceptosOperacionales_CuentaContableId",
                table: "ConceptosOperacionales",
                column: "CuentaContableId");

            migrationBuilder.AddForeignKey(
                name: "FK_ConceptosOperacionales_CuentasContables_CuentaContableId",
                table: "ConceptosOperacionales",
                column: "CuentaContableId",
                principalTable: "CuentasContables",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ConceptosOperacionales_CuentasContables_CuentaContableId",
                table: "ConceptosOperacionales");

            migrationBuilder.DropIndex(
                name: "IX_ConceptosOperacionales_CuentaContableId",
                table: "ConceptosOperacionales");

            migrationBuilder.DropColumn(
                name: "CuentaContableId",
                table: "ConceptosOperacionales");

            migrationBuilder.DropColumn(
                name: "UsarNombreCuentaContable",
                table: "ConceptosOperacionales");
        }
    }
}
