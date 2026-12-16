using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AgrupacionFiscalEnCategorias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CategoriaPadreFiscalId",
                table: "Categorias",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EsInsumoDescartable",
                table: "Categorias",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EtiquetaFiscalResumen",
                table: "Categorias",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModoImpresionFiscal",
                table: "Categorias",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Categorias_CategoriaPadreFiscalId",
                table: "Categorias",
                column: "CategoriaPadreFiscalId");

            migrationBuilder.AddForeignKey(
                name: "FK_Categorias_Categorias_CategoriaPadreFiscalId",
                table: "Categorias",
                column: "CategoriaPadreFiscalId",
                principalTable: "Categorias",
                principalColumn: "IdCategoria",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Categorias_Categorias_CategoriaPadreFiscalId",
                table: "Categorias");

            migrationBuilder.DropIndex(
                name: "IX_Categorias_CategoriaPadreFiscalId",
                table: "Categorias");

            migrationBuilder.DropColumn(
                name: "CategoriaPadreFiscalId",
                table: "Categorias");

            migrationBuilder.DropColumn(
                name: "EsInsumoDescartable",
                table: "Categorias");

            migrationBuilder.DropColumn(
                name: "EtiquetaFiscalResumen",
                table: "Categorias");

            migrationBuilder.DropColumn(
                name: "ModoImpresionFiscal",
                table: "Categorias");
        }
    }
}
