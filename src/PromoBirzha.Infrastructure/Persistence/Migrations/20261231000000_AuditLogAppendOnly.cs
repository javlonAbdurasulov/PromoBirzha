using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PromoBirzha.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Журнал действий сотрудников только пополняется: триггер запрещает UPDATE, DELETE и TRUNCATE даже приложению.
    /// Миграция написана вручную (EF не создаёт триггеры) и не меняет модель — поэтому без Designer-файла.
    /// Дата в имени — после миграции Notifications, которая создаёт таблицу audit_log.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261231000000_AuditLogAppendOnly")]
    public partial class AuditLogAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION audit_log_append_only() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'audit_log: записи журнала нельзя менять или удалять';
                END;
                $$;

                CREATE TRIGGER audit_log_no_update_delete
                    BEFORE UPDATE OR DELETE ON audit_log
                    FOR EACH ROW EXECUTE FUNCTION audit_log_append_only();

                CREATE TRIGGER audit_log_no_truncate
                    BEFORE TRUNCATE ON audit_log
                    FOR EACH STATEMENT EXECUTE FUNCTION audit_log_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS audit_log_no_truncate ON audit_log;
                DROP TRIGGER IF EXISTS audit_log_no_update_delete ON audit_log;
                DROP FUNCTION IF EXISTS audit_log_append_only();
                """);
        }
    }
}
