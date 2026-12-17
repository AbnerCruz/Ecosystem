// Local disposable native PostgreSQL; real TCP, no application code or real data.
import assert from "node:assert/strict";
import {createRequire} from "node:module";
import {resolve} from "node:path";
import {performance} from "node:perf_hooks";
const {Client}=createRequire(resolve("package.json"))("pg");
const cfg={host:"127.0.0.1",port:17620,user:"eco_lab",database:"postgres",connectionTimeoutMillis:5000};
const a=new Client(cfg), b=new Client(cfg);
const begin=performance.now();
await a.connect();
await b.connect();
try {
  console.log((await a.query("SELECT version() v")).rows[0].v);
  await a.query("DROP TABLE IF EXISTS eco_lab_jobs; CREATE TABLE eco_lab_jobs(id int primary key, fence int not null default 0, state text not null); INSERT INTO eco_lab_jobs (id,state) VALUES (1,'queued'),(2,'queued')");
  const select="SELECT id FROM eco_lab_jobs WHERE state='queued' ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED";
  const lease="UPDATE eco_lab_jobs SET state='leased', fence=fence+1 WHERE id=$1 AND state='queued' RETURNING fence";
  await a.query("BEGIN");
  const aRows=(await a.query(select)).rows;
  assert.deepEqual(aRows, [{id:1}]);
  await b.query("BEGIN");
  assert.deepEqual((await b.query(select)).rows,[{id:2}]);
  const first=(await a.query(lease,[1])).rows[0].fence;
  assert.equal(first,1);
  assert.equal((await b.query(lease,[2])).rowCount,1);
  await a.query("COMMIT");
  await b.query("COMMIT");
  await b.query("UPDATE eco_lab_jobs SET state='queued' WHERE id=1 AND fence=1");
  const second=(await b.query(lease,[1])).rows[0].fence;
  assert.equal(second,2);
  const finish="UPDATE eco_lab_jobs SET state='done' WHERE id=$1 AND fence=$2 AND state='leased' RETURNING id";
  assert.equal((await a.query(finish,[1,first])).rowCount,0);
  assert.equal((await b.query(finish,[1,second])).rowCount,1);
  assert.equal((await b.query(finish,[1,second])).rowCount,0);
  console.log("PASS two TCP sessions claim different jobs; expired fence denied; a retry does not re-complete");
  console.log("elapsed_ms="+Math.round(performance.now()-begin));
} finally {
  await Promise.all([a.end(),b.end()]);
}
