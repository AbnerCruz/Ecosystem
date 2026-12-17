import assert from 'node:assert/strict';
import * as A from '@automerge/automerge';
import {readFileSync} from 'node:fs';

const version = JSON.parse(readFileSync(new URL('./node_modules/@automerge/automerge/package.json', import.meta.url))).version;
assert.equal(version, '3.2.0');
const actorA = "a1";
const actorB = "b1";

function pair(initial, changeA, changeB) {
  const seed = A.save(A.from(initial));
  const left = A.change(A.load(seed,{actor:actorA}),changeA);
  const right = A.change(A.load(seed,{actor:actorB}),changeB);
  const l = A.save(left), r = A.save(right);
  // Both independent replicas go through serialize/reload before merging both ways.
  return [
    A.merge(A.load(l,{actor:actorA}),A.load(r,{actor:actorB})),
    A.merge(A.load(r,{actor:actorB}),A.load(l,{actor:actorA})),
  ];
}

let [a,b] = pair({text:'AB'},
  d=>{A.splice(d,['text'],1,0,'x')},
  d=>{A.splice(d,['text'],1,0,'y')});
assert.equal(a.text,b.text);
assert.match(a.text,/^A(xy|yx)B$/);
console.log(`PASS automerge ${version}: concurrent insertion at same character boundary converged to ${a.text}; both insertions kept`);

[a,b] = pair({value:0},d=>{d.value=1},d=>{d.value=2});
assert.equal(a.value,b.value);
assert.deepEqual(Object.values(A.getConflicts(a,'value')).sort(),[1,2]);
console.log('PASS scalar: deterministic visible winner, both alternatives available when application asks');

[a,b] = pair({value:0},d=>{delete d.value},d=>{d.value=2});
assert.equal(a.value,2);
assert.equal(b.value,2);
console.log('PASS semantic contrast: generic map merge retains concurrent update over delete; domain tombstone needs separate policy');
