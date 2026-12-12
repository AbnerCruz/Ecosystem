import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { createInterface } from "node:readline";

const [dotnet, assembly, journal] = process.argv.slice(2);
const rs = "\u001e";
let p;
const overall = setTimeout(() => {
  console.error("FAIL global timeout");
  p?.kill("SIGKILL");
  process.exit(1);
}, 15000);
async function start() {
  p = spawn(dotnet, [assembly, journal], { stdio: ["ignore", "pipe", "inherit"] });
  const line = createInterface({input: p.stdout});
  const url = await Promise.race([
     once(line, "line").then(([x]) => x),
     once(p, "exit").then(([rc, sig]) => { throw Error(`server exited ${rc} (${sig})`); }),
  ]);
  assert.match(url, /^http:\/\/127\.0\.0\.1:[0-9]+$/);
  return url;
}
async function sse(url, cursor) {
  const response = await fetch(url + "/stream", {
    headers: {"Last-Event-ID": String(cursor)}, signal: AbortSignal.timeout(10000)
  });
  assert.equal(response.status, 200);
  assert.match(response.headers.get("Content-Type"), /^text\/event-stream/i);
  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
  let buf = "";
  return {
    async next() {
      while (!buf.includes("\n\n")) {
        const part = await reader.read();
        if (part.done) throw Error("Unexpected EOF");
        buf += part.value.replaceAll("\r\n","\n");
      }
      const end = buf.indexOf("\n\n");
      const frame = buf.slice(0,end);
      buf = buf.slice(end+2);
      const headers = frame.split("\n").map(x => x.split(/: (.*)/s).slice(0,2));
      const values = Object.fromEntries(headers);
      const item = JSON.parse(values.data);
      assert.equal(values.event, "advance");
      assert.equal(item.seq, Number(values.id));
      return item;
    },
    async cancel() { await reader.cancel(); }
  };
}
async function signalr(url) {
  const ws = new WebSocket(url.replace(/^http/, "ws") + "/notices");
  const queued = [];
  let resume;
  const push = () => { if (resume) { resume(); resume = null; } };
  let error;
  ws.addEventListener("message", evt => {
    for (const item of String(evt.data).split(rs).filter(Boolean)) queued.push(JSON.parse(item));
    push();
  });
  ws.addEventListener("error", evt => { error = evt.error ?? Error("WebSocket failure"); push(); });
  ws.addEventListener("close", () => { error = Error("SignalR WebSocket closed"); push(); });
  await new Promise((resolve, reject) => {
    ws.addEventListener("open", resolve, {once:true});
    ws.addEventListener("error", reject, {once:true});
  });
  const next = async () => {
    while (!queued.length) {
      if (error) throw error;
      await new Promise(resolve => { resume = resolve; });
    }
    const packet = queued.shift();
    return packet.type === 6 ? next() : packet;
  };
  const send = x => ws.send(JSON.stringify(x) + rs);
  send({protocol:"json",version:1});
  assert.deepEqual(await next(), {});
  send({type:1,invocationId:"1",target:"Ping",arguments:[]});
  assert.deepEqual(await next(), {type:3,invocationId:"1",result:"pong"});
  return { next, close: () => ws.close() };
}
async function append(url, value, seq) {
  const r = await fetch(url + "/events/" + encodeURIComponent(value), {
    method:"POST", signal:AbortSignal.timeout(3000)
  });
  assert.equal(r.status, 200);
  assert.deepEqual(await r.json(), {seq,payload:value});
}
async function notice(hub, seq) {
  const packet = await hub.next();
  assert.equal(packet.type, 1);
  assert.equal(packet.target, "advanced");
  assert.deepEqual(packet.arguments,[seq]);
}
async function delta(url, cursor) {
  const r = await fetch(url + "/events?after=" + cursor, { signal:AbortSignal.timeout(3000) });
  assert.equal(r.status, 200);
  return r.json();
}
async function stop(signal) {
  const old = p;
  const exited = once(old,"exit");
  old.kill(signal);
  assert.equal((await exited)[1], signal);
  p = undefined;
}

try {
  let url = await start();
  let hub = await signalr(url);
  const s0 = sse(url, 0);
  await append(url, "first", 1);
  let stream = await s0;
  const first = {seq:1,payload:"first"};
  assert.deepEqual(await stream.next(), first);
  await notice(hub, 1);
  assert.deepEqual(await delta(url, 0), [first]);
  console.log("PASS connected: SSE id/data 1; SignalR ping/pong + push 1, HTTP delta 1");

  // Hard process failure after the client confirms seq 1, both transports lose session.
  await stop("SIGKILL");
  await assert.rejects(() => hub.next(), /closed|failure/i);
  await assert.rejects(() => stream.next(), /terminated|EOF|aborted/i);
  url = await start();

  // Three changes committed while never connected to the second process.
  await append(url,"missed-a",2);
  await append(url,"missed-b",3);
  await append(url,"missed-c",4);
  const unseen = [
    {seq:2,payload:"missed-a"}, {seq:3,payload:"missed-b"}, {seq:4,payload:"missed-c"}
  ];
  stream = await sse(url, 1);
  assert.deepEqual([await stream.next(), await stream.next(), await stream.next()], unseen);
  console.log("PASS SSE: Last-Event-ID 1 replays exactly 2,3,4 after SIGKILL/restart");
  hub = await signalr(url);
  await append(url,"live-again",5);
  // The first notification isn't a buffered replay: latest 5, not missed entries 2–4.
  await notice(hub,5);
  assert.deepEqual(await stream.next(), {seq:5,payload:"live-again"});
  assert.deepEqual(await delta(url,1), [...unseen, {seq:5,payload:"live-again"}]);
  assert.deepEqual(await delta(url,5), []);
  console.log("PASS SignalR new session: first push is live 5, not replay. HTTP delta after 1 returns 2–5; after 5 empty.");
  hub.close();
  await stream.cancel();
  await stop("SIGKILL");
} finally {
  clearTimeout(overall);
  p?.kill("SIGKILL");
}
