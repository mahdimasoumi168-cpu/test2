using Microsoft.Data.Sqlite;
using System.Data;

namespace NobatYar;

internal static class WorkflowQueue
{
    private static string ConnectionString(string path) => $"Data Source={path};Cache=Shared;Foreign Keys=True";

    public static void Initialize(string path)
    {
        using var c = new SqliteConnection(ConnectionString(path));
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
        PRAGMA foreign_keys=ON;
        CREATE TABLE IF NOT EXISTS workflow_jobs(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            applicant_id INTEGER NOT NULL REFERENCES applicants(id) ON DELETE CASCADE,
            state TEXT NOT NULL DEFAULT 'Queued',
            priority INTEGER NOT NULL DEFAULT 0,
            attempts INTEGER NOT NULL DEFAULT 0,
            max_attempts INTEGER NOT NULL DEFAULT 5,
            next_attempt_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
            lease_until_utc TEXT,
            last_error TEXT,
            created_at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
            updated_at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
        );
        CREATE INDEX IF NOT EXISTS ix_workflow_jobs_due
            ON workflow_jobs(state, next_attempt_utc, priority DESC, id);
        CREATE INDEX IF NOT EXISTS ix_workflow_jobs_applicant
            ON workflow_jobs(applicant_id, id DESC);
        CREATE UNIQUE INDEX IF NOT EXISTS ux_workflow_jobs_active_applicant
            ON workflow_jobs(applicant_id)
            WHERE state IN ('Queued','Processing','AwaitingOfficialVerification','Submitting','SubmittedPendingConfirmation');
        CREATE TABLE IF NOT EXISTS workflow_events(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            job_id INTEGER NOT NULL REFERENCES workflow_jobs(id) ON DELETE CASCADE,
            event_type TEXT NOT NULL,
            details TEXT,
            created_at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
        );
        -- A process that disappeared while holding a lease must never be treated as success.
        UPDATE workflow_jobs
        SET state='NeedsReview',
            lease_until_utc=NULL,
            last_error=COALESCE(last_error,'پردازش پیش از تأیید نهایی متوقف شده است؛ بررسی وضعیت سامانه الزامی است.'),
            updated_at_utc=CURRENT_TIMESTAMP
        WHERE state='Processing'
          AND (lease_until_utc IS NULL OR lease_until_utc < CURRENT_TIMESTAMP);
        """;
        cmd.ExecuteNonQuery();
    }

    public static long Enqueue(string path, long applicantId)
    {
        using var c = new SqliteConnection(ConnectionString(path));
        c.Open();
        using var tx = c.BeginTransaction();
        using (var exists = c.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM applicants WHERE id=$id";
            exists.Parameters.AddWithValue("$id", applicantId);
            if (Convert.ToInt32(exists.ExecuteScalar()) == 0)
                throw new InvalidOperationException("پرونده انتخاب‌شده وجود ندارد.");
        }

        using (var active = c.CreateCommand())
        {
            active.Transaction = tx;
            active.CommandText = """
                SELECT id FROM workflow_jobs
                WHERE applicant_id=$id
                  AND state IN ('Queued','Processing','AwaitingOfficialVerification','Submitting','SubmittedPendingConfirmation')
                ORDER BY id DESC LIMIT 1
                """;
            active.Parameters.AddWithValue("$id", applicantId);
            var found = active.ExecuteScalar();
            if (found != null && found != DBNull.Value)
            {
                tx.Commit();
                return Convert.ToInt64(found);
            }
        }

        long jobId;
        using (var insert = c.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = "INSERT INTO workflow_jobs(applicant_id,state) VALUES($id,'Queued'); SELECT last_insert_rowid();";
            insert.Parameters.AddWithValue("$id", applicantId);
            jobId = Convert.ToInt64(insert.ExecuteScalar());
        }
        AddEvent(c, tx, jobId, "Queued", "پرونده به صف پایدار اضافه شد.");
        tx.Commit();
        return jobId;
    }

    public static int Retry(string path, long jobId)
    {
        using var c = new SqliteConnection(ConnectionString(path));
        c.Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE workflow_jobs
            SET state='Queued', attempts=0, next_attempt_utc=CURRENT_TIMESTAMP,
                lease_until_utc=NULL, last_error=NULL, updated_at_utc=CURRENT_TIMESTAMP
            WHERE id=$id AND state IN ('NeedsReview','Failed','Cancelled','CapacityUnavailable')
            """;
        cmd.Parameters.AddWithValue("$id", jobId);
        var changed = cmd.ExecuteNonQuery();
        if (changed > 0) AddEvent(c, tx, jobId, "Requeued", "پرونده با درخواست اپراتور دوباره در صف قرار گرفت.");
        tx.Commit();
        return changed;
    }

    public static DataTable GetRecent(string path)
    {
        using var c = new SqliteConnection(ConnectionString(path));
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT j.id AS شناسه, j.applicant_id AS شناسه_پرونده,
                   a.name || ' ' || a.surname AS نام_متقاضی,
                   j.state AS وضعیت,
                   j.attempts AS تعداد_تلاش,
                   j.next_attempt_utc AS زمان_بعدی,
                   COALESCE(j.last_error,'') AS آخرین_خطا
            FROM workflow_jobs j
            JOIN applicants a ON a.id=j.applicant_id
            ORDER BY CASE j.state WHEN 'Processing' THEN 0 WHEN 'Queued' THEN 1 WHEN 'NeedsReview' THEN 2 ELSE 3 END,
                     j.priority DESC, j.id DESC
            LIMIT 500
            """;
        using var reader = cmd.ExecuteReader();
        var table = new DataTable();
        table.Load(reader);
        return table;
    }

    public static (int queued, int review, int completed, int failed) GetCounts(string path)
    {
        using var c = new SqliteConnection(ConnectionString(path));
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT
              SUM(CASE WHEN state IN ('Queued','Processing','AwaitingOfficialVerification','Submitting','SubmittedPendingConfirmation') THEN 1 ELSE 0 END),
              SUM(CASE WHEN state='NeedsReview' THEN 1 ELSE 0 END),
              SUM(CASE WHEN state='Booked' THEN 1 ELSE 0 END),
              SUM(CASE WHEN state='Failed' THEN 1 ELSE 0 END)
            FROM workflow_jobs
            """;
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return (0,0,0,0);
        return (r.IsDBNull(0) ? 0 : r.GetInt32(0),
                r.IsDBNull(1) ? 0 : r.GetInt32(1),
                r.IsDBNull(2) ? 0 : r.GetInt32(2),
                r.IsDBNull(3) ? 0 : r.GetInt32(3));
    }

    private static void AddEvent(SqliteConnection c, SqliteTransaction tx, long jobId, string type, string details)
    {
        using var e = c.CreateCommand();
        e.Transaction = tx;
        e.CommandText = "INSERT INTO workflow_events(job_id,event_type,details) VALUES($id,$type,$details)";
        e.Parameters.AddWithValue("$id", jobId);
        e.Parameters.AddWithValue("$type", type);
        e.Parameters.AddWithValue("$details", details);
        e.ExecuteNonQuery();
    }
}
