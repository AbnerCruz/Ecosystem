using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core.Application;

/// <summary>
/// Storage of the SIMULATED cash (tables cx_*). Created with IF NOT EXISTS and deliberately NOT a schema_version bump:
/// an older build (Migrations.Current=1) keeps opening the same database and simply ignores these tables, and the
/// rollback is dropping them (docs/caixa/PLANO.md). Postings and transactions are append-only.
/// </summary>
public static class CashStore
{
    public static void Ensure(SqliteConnection c) => Db.Exec(c, null, Ddl);

    private const string Ddl = """
CREATE TABLE IF NOT EXISTS cx_accounts(id TEXT PRIMARY KEY, org_id TEXT NOT NULL, name TEXT NOT NULL, currency TEXT NOT NULL,
  kind TEXT NOT NULL CHECK(kind IN ('cash','holding','expense','external')), system_key TEXT, created_by TEXT NOT NULL, created_at TEXT NOT NULL, UNIQUE(org_id, system_key));
CREATE TABLE IF NOT EXISTS cx_transactions(seq INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT NOT NULL UNIQUE, idem_key TEXT UNIQUE, kind TEXT NOT NULL, memo TEXT NOT NULL DEFAULT '',
  ref TEXT, reversal_of TEXT, org_id TEXT NOT NULL, actor_id TEXT, simulated INTEGER NOT NULL DEFAULT 1 CHECK(simulated=1), at TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS cx_postings(id INTEGER PRIMARY KEY AUTOINCREMENT, tx_id TEXT NOT NULL REFERENCES cx_transactions(id), account_id TEXT NOT NULL REFERENCES cx_accounts(id),
  currency TEXT NOT NULL, amount_minor INTEGER NOT NULL CHECK(amount_minor<>0));
CREATE INDEX IF NOT EXISTS ix_cx_postings_acc ON cx_postings(account_id);
CREATE INDEX IF NOT EXISTS ix_cx_postings_tx ON cx_postings(tx_id);
CREATE TABLE IF NOT EXISTS cx_policies(id TEXT PRIMARY KEY, org_id TEXT NOT NULL, name TEXT NOT NULL, on_event TEXT NOT NULL, when_json TEXT NOT NULL, then_json TEXT NOT NULL,
  enabled INTEGER NOT NULL DEFAULT 1, created_by TEXT NOT NULL, created_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE IF NOT EXISTS cx_intents(id TEXT PRIMARY KEY, origin_key TEXT NOT NULL UNIQUE, org_id TEXT NOT NULL, kind TEXT NOT NULL, from_account TEXT NOT NULL, to_account TEXT NOT NULL,
  amount_minor INTEGER NOT NULL, currency TEXT NOT NULL, reason TEXT NOT NULL DEFAULT '', state TEXT NOT NULL DEFAULT 'pending_owner', requested_by TEXT, decided_by TEXT, decided_at TEXT, tx_id TEXT, created_at TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS cx_batches(id TEXT PRIMARY KEY, org_id TEXT NOT NULL, from_account TEXT NOT NULL, currency TEXT NOT NULL, period TEXT NOT NULL, state TEXT NOT NULL DEFAULT 'draft',
  created_by TEXT NOT NULL, approved_by TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE IF NOT EXISTS cx_items(id TEXT PRIMARY KEY, batch_id TEXT NOT NULL REFERENCES cx_batches(id), n INTEGER NOT NULL, label TEXT NOT NULL, amount_minor INTEGER NOT NULL CHECK(amount_minor>0),
  state TEXT NOT NULL DEFAULT 'draft', gateway_key TEXT, last_tx TEXT, reason TEXT, updated_at TEXT NOT NULL, UNIQUE(batch_id, n));
CREATE TABLE IF NOT EXISTS cx_gateway_calls(key TEXT PRIMARY KEY, item_id TEXT NOT NULL, amount_minor INTEGER NOT NULL, currency TEXT NOT NULL, state TEXT NOT NULL DEFAULT 'accepted', at TEXT NOT NULL);
CREATE TRIGGER IF NOT EXISTS cx_postings_no_update BEFORE UPDATE ON cx_postings BEGIN SELECT RAISE(ABORT,'ledger postings are append-only'); END;
CREATE TRIGGER IF NOT EXISTS cx_postings_no_delete BEFORE DELETE ON cx_postings BEGIN SELECT RAISE(ABORT,'ledger postings are append-only'); END;
CREATE TRIGGER IF NOT EXISTS cx_tx_no_update BEFORE UPDATE ON cx_transactions BEGIN SELECT RAISE(ABORT,'ledger transactions are append-only'); END;
CREATE TRIGGER IF NOT EXISTS cx_tx_no_delete BEFORE DELETE ON cx_transactions BEGIN SELECT RAISE(ABORT,'ledger transactions are append-only'); END;
""";
}
