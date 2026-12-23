using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AmpliarPerfilFiscalProveedores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "PersonaISLR",
                table: "Proveedores",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Proveedores",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Activo",
                table: "Proveedores",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "ConceptoIslrSugeridoId",
                table: "Proveedores",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CondicionIva",
                table: "Proveedores",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Ordinario");

            migrationBuilder.AddColumn<int>(
                name: "CuentaContableCxpId",
                table: "Proveedores",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DiasCredito",
                table: "Proveedores",
                type: "integer",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<int>(
                name: "PorcentajeRetencionIvaHabitual",
                table: "Proveedores",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Proveedores_ConceptoIslrSugeridoId",
                table: "Proveedores",
                column: "ConceptoIslrSugeridoId");

            migrationBuilder.CreateIndex(
                name: "IX_Proveedores_EmpresaId_Activo",
                table: "Proveedores",
                columns: new[] { "EmpresaId", "Activo" });

            migrationBuilder.AddForeignKey(
                name: "FK_Proveedores_ConceptosOperacionales_ConceptoIslrSugeridoId",
                table: "Proveedores",
                column: "ConceptoIslrSugeridoId",
                principalTable: "ConceptosOperacionales",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Proveedores_ConceptosOperacionales_ConceptoIslrSugeridoId",
                table: "Proveedores");

            migrationBuilder.DropIndex(
                name: "IX_Proveedores_ConceptoIslrSugeridoId",
                table: "Proveedores");

            migrationBuilder.DropIndex(
                name: "IX_Proveedores_EmpresaId_Activo",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "Activo",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "ConceptoIslrSugeridoId",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "CondicionIva",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "CuentaContableCxpId",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "DiasCredito",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "PorcentajeRetencionIvaHabitual",
                table: "Proveedores");

            migrationBuilder.AlterColumn<string>(
                name: "PersonaISLR",
                table: "Proveedores",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(10)",
                oldMaxLength: 10,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Proveedores",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(120)",
                oldMaxLength: 120,
                oldNullable: true);
        }
    }
}
