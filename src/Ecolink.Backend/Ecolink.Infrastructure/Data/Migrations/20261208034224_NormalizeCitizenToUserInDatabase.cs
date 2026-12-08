using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecolink.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeCitizenToUserInDatabase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "complainant_role",
                table: "transaction_complaints",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "User",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldDefaultValue: "Citizen");

            // Normalize legacy "Citizen" role strings and seeded demo accounts to "User"/"user".
            migrationBuilder.Sql("""
                UPDATE users
                SET role = 'User'
                WHERE LOWER(role) = 'citizen';

                UPDATE transaction_complaints
                SET complainant_role = 'User'
                WHERE LOWER(complainant_role) = 'citizen';

                UPDATE chat_messages
                SET sender_role = 'User'
                WHERE LOWER(sender_role) = 'citizen';

                UPDATE audit_logs
                SET actor_role = 'User'
                WHERE actor_role IS NOT NULL AND LOWER(actor_role) = 'citizen';

                UPDATE service_packages
                SET target_role = 'User'
                WHERE LOWER(target_role) = 'citizen';

                UPDATE users u
                SET username = 'user',
                    email = CASE
                        WHEN LOWER(u.email) = 'citizen@ecolink.vn'
                             AND NOT EXISTS (SELECT 1 FROM users u2 WHERE LOWER(u2.email) = 'user@ecolink.vn' AND u2.id <> u.id)
                        THEN 'user@ecolink.vn'
                        ELSE u.email
                    END
                WHERE LOWER(u.username) = 'citizen'
                  AND NOT EXISTS (SELECT 1 FROM users u2 WHERE LOWER(u2.username) = 'user' AND u2.id <> u.id);

                UPDATE users u
                SET username = 'user_vip',
                    email = CASE
                        WHEN LOWER(u.email) = 'citizen_vip@ecolink.vn'
                             AND NOT EXISTS (SELECT 1 FROM users u2 WHERE LOWER(u2.email) = 'user_vip@ecolink.vn' AND u2.id <> u.id)
                        THEN 'user_vip@ecolink.vn'
                        ELSE u.email
                    END
                WHERE LOWER(u.username) = 'citizen_vip'
                  AND NOT EXISTS (SELECT 1 FROM users u2 WHERE LOWER(u2.username) = 'user_vip' AND u2.id <> u.id);

                UPDATE users u
                SET username = REGEXP_REPLACE(LOWER(u.username), '^citizen_hl([0-9]+)$', 'user_hl\1'),
                    email = CASE
                        WHEN LOWER(u.email) ~ '^citizen_hl[0-9]+@ecolink\.vn$'
                             AND NOT EXISTS (
                                 SELECT 1 FROM users u2
                                 WHERE LOWER(u2.email) = REGEXP_REPLACE(LOWER(u.email), '^citizen_hl([0-9]+)@ecolink\.vn$', 'user_hl\1@ecolink.vn')
                                   AND u2.id <> u.id
                             )
                        THEN REGEXP_REPLACE(LOWER(u.email), '^citizen_hl([0-9]+)@ecolink\.vn$', 'user_hl\1@ecolink.vn')
                        ELSE u.email
                    END
                WHERE LOWER(u.username) ~ '^citizen_hl[0-9]+$'
                  AND NOT EXISTS (
                      SELECT 1 FROM users u2
                      WHERE LOWER(u2.username) = REGEXP_REPLACE(LOWER(u.username), '^citizen_hl([0-9]+)$', 'user_hl\1')
                        AND u2.id <> u.id
                  );

                UPDATE audit_logs
                SET actor_email = REGEXP_REPLACE(LOWER(actor_email), '^citizen', 'user')
                WHERE actor_email IS NOT NULL AND LOWER(actor_email) ~ '^citizen(_vip|_hl[0-9]+)?@ecolink\.vn$';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "complainant_role",
                table: "transaction_complaints",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Citizen",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldDefaultValue: "User");
        }
    }
}
