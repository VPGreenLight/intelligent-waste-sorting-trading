using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecolink.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropStaffAttendancesTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "staff_attendances");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "staff_attendances",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    staff_id = table.Column<Guid>(type: "uuid", nullable: false),
                    check_in_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    check_out_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    shift_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    streak_day = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    tasks_completed_snapshot = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    work_date = table.Column<DateOnly>(type: "date", nullable: false),
                    work_points_earned = table.Column<int>(type: "integer", nullable: false, defaultValue: 10),
                    worked_minutes = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_attendances", x => x.id);
                    table.ForeignKey(
                        name: "fk_staff_attendances_staff_profiles",
                        column: x => x.staff_id,
                        principalTable: "staff_profiles",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "idx_staff_attendances_work_date",
                table: "staff_attendances",
                column: "work_date");

            migrationBuilder.CreateIndex(
                name: "uq_staff_attendances_staff_work_date",
                table: "staff_attendances",
                columns: new[] { "staff_id", "work_date" },
                unique: true);
        }
    }
}
