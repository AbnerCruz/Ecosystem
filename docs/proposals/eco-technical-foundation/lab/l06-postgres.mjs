// Real PostgreSQL engine in WASM, two roles in one session; not a remote PG deployment.
import {createRequire} from "node:module";
import {resolve} from "node:path";
import assert from "node:assert/strict";
import {performance} from "node:perf_hooks";
const {PGlite} = createRequire(resolve("package.json"))("@electric-sql/pglite");
const db = new PGlite();
const start = performance.now();
try {
  console.log((await db.query("select version()")).rows[0].version);
  await db.exec(`
    CREATE ROLE eco_app;
    CREATE ROLE eco_backup_probe;
    CREATE TABLE draft_lab (
      tenant text NOT NULL, draft text NOT NULL, revision integer NOT NULL,
      body text NOT NULL, PRIMARY KEY (tenant,draft)
    );
    ALTER TABLE draft_lab ENABLE ROW LEVEL SECURITY;
    ALTER TABLE draft_lab FORCE ROW LEVEL SECURITY;
    CREATE POLICY drafts_per_tenant ON draft_lab
      TO eco_app USING (tenant = current_setting('eco.lab_tenant', true))
      WITH CHECK (tenant = current_setting('eco.lab_tenant', true));
    GRANT SELECT, INSERT, UPDATE ON draft_lab TO eco_app;
    INSERT INTO draft_lab VALUES ('alpha','d',1,'draft alpha'),('beta','d',1,'draft beta');
  `);
  const alpha = await db.transaction(async tx => {
    await tx.exec("SET LOCAL ROLE eco_app; SELECT set_config('eco.lab_tenant','alpha',true)");
    return (await tx.query("SELECT tenant,body FROM draft_lab ORDER BY tenant")).rows;
  });
  assert.deepEqual(alpha, [{tenant:"alpha",body:"draft alpha"}]);
  await db.transaction(async tx => {
    await tx.exec("SET LOCAL ROLE eco_app");
    assert.equal((await tx.query("SELECT COUNT(*)::int AS n FROM draft_lab")).rows[0].n,0);
  });
  await assert.rejects(db.transaction(async tx => {
    await tx.exec("SET LOCAL ROLE eco_app; SELECT set_config('eco.lab_tenant','alpha',true)");
    await tx.query("INSERT INTO draft_lab VALUES ($1,$2,1,$3)",["beta","new","bad scope"]);
  }), e => e.code === "42501");
  await assert.rejects(db.transaction(async tx => {
    await tx.exec("SET LOCAL ROLE eco_backup_probe");
    await tx.query("SELECT * FROM draft_lab");
  }), e => e.code === "42501");
  assert.equal((await db.query("SELECT COUNT(*)::int AS n FROM draft_lab")).rows[0].n,2);
  console.log("PASS tenant-scoped read; missing context sees zero; denied wrong-tenant write and ungranted role; no mutation");
  console.log("Scope: one WASM session, not network/pooling/concurrency/backup or service compromise");
  console.log("elapsed_ms="+Math.round(performance.now()-start));
} finally {
  await db.close();
}
