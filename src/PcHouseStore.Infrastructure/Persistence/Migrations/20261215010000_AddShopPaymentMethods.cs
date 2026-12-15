using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261215010000_AddShopPaymentMethods")]
public partial class AddShopPaymentMethods : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "payment_method",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                family = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                display_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                requires_reference = table.Column<bool>(type: "boolean", nullable: false),
                affects_drawer = table.Column<bool>(type: "boolean", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payment_method", x => x.id);
                table.CheckConstraint("ck_payment_method_code", "code IN ('CASH', 'CARD')");
                table.CheckConstraint("ck_payment_method_family", "family IN ('CASH', 'CARD')");
            });

        migrationBuilder.CreateTable(
            name: "shop_payment_method",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                shop_id = table.Column<long>(type: "bigint", nullable: false),
                payment_method_id = table.Column<long>(type: "bigint", nullable: false),
                enabled = table.Column<bool>(type: "boolean", nullable: false),
                provider_config_ref = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shop_payment_method", x => x.id);
                table.CheckConstraint(
                    "ck_shop_payment_method_provider_reference",
                    "provider_config_ref IS NULL OR length(btrim(provider_config_ref)) > 0");
                table.ForeignKey(
                    name: "FK_shop_payment_method_payment_method_payment_method_id",
                    column: x => x.payment_method_id,
                    principalTable: "payment_method",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_shop_payment_method_shop_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shop",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "uq_payment_method_code",
            table: "payment_method",
            column: "code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_payment_method_active_code",
            table: "payment_method",
            columns: new[] { "is_active", "code" });

        migrationBuilder.CreateIndex(
            name: "uq_shop_payment_method_shop_method",
            table: "shop_payment_method",
            columns: new[] { "shop_id", "payment_method_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_shop_payment_method_shop_enabled",
            table: "shop_payment_method",
            columns: new[] { "shop_id", "enabled" });

        migrationBuilder.CreateIndex(
            name: "ix_shop_payment_method_payment_method_id",
            table: "shop_payment_method",
            column: "payment_method_id");

        migrationBuilder.InsertData(
            table: "payment_method",
            columns: new[] { "id", "code", "family", "display_name", "requires_reference", "affects_drawer", "is_active" },
            values: new object[,]
            {
                { 1L, "CASH", "CASH", "Cash", false, true, true },
                { 2L, "CARD", "CARD", "Card", true, false, true }
            });

        migrationBuilder.Sql("""
            SELECT setval(
                pg_get_serial_sequence('payment_method', 'id'),
                (SELECT MAX(id) FROM payment_method));
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "shop_payment_method");
        migrationBuilder.DropTable(name: "payment_method");
    }
}
