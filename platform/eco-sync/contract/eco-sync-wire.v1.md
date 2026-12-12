# eco-sync wire contract v1.0

Authority: [`eco-sync-wire.v1.schema.json`](eco-sync-wire.v1.schema.json) (this page is its reading guide, not a second
source). Consumers implement the contract from the schema alone; none references server code.

| Call | Purpose |
|---|---|
| `GET /eco-sync/v1/info` | contract name/version and limits (no token) |
| `POST /eco-sync/v1/spaces/{space}/push` | one operation: `put` / `rekey` / `delete` of a record |
| `GET /eco-sync/v1/spaces/{space}/pull?cursor=&limit=&type=` | ordered, paged deltas after an opaque cursor |

Model: a **space** is an isolated stream owned by a tenant. A **record** is `(recordType, recordId)` with an opaque text
`body`, an optional case-insensitive unique `key`, and a client-chosen opaque `revision`. Writing requires the
`expectedRevision` the client last saw (null = new). Deleting leaves a tombstone: final, the id never returns.

Push outcomes (HTTP 200): `accepted` (receipt with `seq`), `duplicate` (same `opId` repeated: the original receipt),
`conflict` (receipt + `canonicalRevision`; nothing was written), `rejected` with `reason` `keyMismatch` (same `opId`,
different content), `tombstoned`, `keyCollision`, `invalid`. Repeating a decided `opId` always gives the same answer.

Pull: deltas in `seq` order (per space), `nextCursor` opaque, `hasMore`. A tombstone delta has `deleted: true`, no body.
`type` filters by record type; cursors are valid across filters of the same space.

Auth and isolation: `Authorization: Bearer <token>` resolved on every request. 401 token missing/unknown/revoked.
A space the principal was not granted answers **404** (the same as a non-existent one); a read-only grant pushing
answers **403**. Limits: body <= `maxBodyBytes` (413), pull `limit` <= `maxPullLimit` (400), ids/keys length-bounded (400).

Authorship (additive, optional): the server stamps every revision with the authenticated principal (`author` on pull deltas and on accepted/duplicate receipts), taken only from the bearer token. The request cannot carry it (unknown member, 400) and `replicaId` is a device label, never an identity. Idempotency receipts are scoped per principal, so another principal reusing a `replicaId`/`opId` can neither read nor poison them. Pull cursors beyond the space head answer 400 (restore from an older backup: restart without a cursor); a busy database answers 503 with `Retry-After` (retry the same op).

Compatibility: additive changes keep `1.x` and clients must ignore response members they do not know; the server refuses
unknown request members. Incompatible changes move the path to `/v2`.
