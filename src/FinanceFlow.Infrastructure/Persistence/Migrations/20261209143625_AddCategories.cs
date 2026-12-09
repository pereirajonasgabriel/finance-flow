using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceFlow.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Replaces the free-text <c>transactions.category</c> column with a <c>categories</c> table and a
    /// <c>transactions.category_id</c> foreign key, keeping existing values.
    /// </summary>
    /// <remarks>
    /// Scaffolded by EF Core, then reordered by hand: the generated version dropped the old column first,
    /// which would lose the data. Order: create the new schema, copy the data, add the foreign key, and only
    /// then drop the old column. The whole migration runs in one database transaction.
    /// </remarks>
    public partial class AddCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Case-insensitive collation used by categories.name.
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:CollationDefinition:case_insensitive", "und-u-ks-level2,und-u-ks-level2,icu,False");

            // 2. The new table, with the case-insensitive unique index on the name.
            migrationBuilder.CreateTable(
                name: "categories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "case_insensitive"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_categories", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_categories_name",
                table: "categories",
                column: "name",
                unique: true);

            // 3. The new nullable foreign key column, still without the constraint.
            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                table: "transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_transactions_category_id",
                table: "transactions",
                column: "category_id");

            // 4. Data: one category per distinct non-empty name. Names are compared with the same collation as
            //    the unique index, so "Food" and "food " become one category. The spelling kept is the one used
            //    by the oldest transaction. Empty and blank values become "no category".
            migrationBuilder.Sql(
                """
                INSERT INTO categories (id, name, created_at)
                SELECT gen_random_uuid(), name, now()
                FROM (
                    SELECT DISTINCT ON (btrim(category) COLLATE case_insensitive) btrim(category) AS name
                    FROM transactions
                    WHERE category IS NOT NULL AND btrim(category) <> ''
                    ORDER BY btrim(category) COLLATE case_insensitive, created_at, id
                ) AS distinct_names;

                UPDATE transactions AS t
                SET category_id = c.id
                FROM categories AS c
                WHERE c.name = btrim(t.category) COLLATE case_insensitive;
                """);

            // 5. The constraint, once every category_id points to an existing category.
            migrationBuilder.AddForeignKey(
                name: "fk_transactions_categories_category_id",
                table: "transactions",
                column: "category_id",
                principalTable: "categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // 6. Only now is the old column safe to drop.
            migrationBuilder.DropColumn(
                name: "category",
                table: "transactions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "category",
                table: "transactions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            // Copy each transaction's current category name back into the text column.
            migrationBuilder.Sql(
                """
                UPDATE transactions AS t
                SET category = c.name
                FROM categories AS c
                WHERE c.id = t.category_id;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_transactions_categories_category_id",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "ix_transactions_category_id",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "category_id",
                table: "transactions");

            migrationBuilder.DropTable(
                name: "categories");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:CollationDefinition:case_insensitive", "und-u-ks-level2,und-u-ks-level2,icu,False");
        }
    }
}
