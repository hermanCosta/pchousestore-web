using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlignServiceOrderCreationResponse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_idempotency_record_completion_shape",
                table: "idempotency_record");

            migrationBuilder.DropColumn(
                name: "response_location",
                table: "idempotency_record");

            migrationBuilder.AddCheckConstraint(
                name: "ck_idempotency_record_completion_shape",
                table: "idempotency_record",
                sql: "(completed_at IS NULL AND expires_at IS NULL AND response_status IS NULL AND response_body IS NULL) OR (completed_at IS NOT NULL AND expires_at IS NOT NULL AND response_status IS NOT NULL AND response_body IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_idempotency_record_completion_shape",
                table: "idempotency_record");

            migrationBuilder.AddColumn<string>(
                name: "response_location",
                table: "idempotency_record",
                type: "text",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_idempotency_record_completion_shape",
                table: "idempotency_record",
                sql: "(completed_at IS NULL AND expires_at IS NULL AND response_status IS NULL AND response_body IS NULL AND response_location IS NULL) OR (completed_at IS NOT NULL AND expires_at IS NOT NULL AND response_status IS NOT NULL AND response_body IS NOT NULL)");
        }
    }
}
