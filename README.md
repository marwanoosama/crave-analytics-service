# Crave Analytics Service

A read-only reporting read model built from order-service events. It never calls
order-service on dashboard reads and does not sit on the checkout path.

**Stack:** .NET 10 · RabbitMQ · MongoDB

## System design

```mermaid
sequenceDiagram
    participant O as order-service
    participant PG as regional PostgreSQL
    participant W as outbox worker
    participant MQ as RabbitMQ
    participant C as analytics consumer
    participant M as MongoDB

    O->>PG: domain change + outbox row in one transaction
    W->>PG: claim unpublished rows (SKIP LOCKED)
    W->>MQ: publish persistent order.events message
    MQ->>C: deliver — manual acknowledgement
    C->>M: insert event_id (unique index)
    C->>M: upsert restaurant/day counters
    C-->>MQ: acknowledge after handler
```

The queue binds `order.#` and `payment.#`, but v1 registers only `order.placed` — other
matching event types are acknowledged and ignored until a handler exists.

## Read model

One MongoDB document per `(restaurantId, UTC date)`, updated with an atomic increment
upsert. Counters: order count and `subtotal` in integer minor units (delivery and service
fees excluded). Additive counters keep every update a small upsert instead of a scan over
operational orders — analytics scales independently of the order database.

The read API is `GET /api/analytics/restaurants/{restaurantId}/days` (plus
`GET /api/health`). It verifies the core-issued JWT, enforces restaurant ownership and the
`analytics:read` permission (fetched from core on cache miss), and reads MongoDB.
`system_admin` bypasses the restaurant permission check.

## Delivery semantics — the honest trade-off

- Durable topic exchange/queue, manual acknowledgements. Malformed or failed messages go
  to a dead-letter queue; unknown event types are acknowledged.
- A unique MongoDB index on `event_id` suppresses duplicate deliveries; a seven-day TTL
  bounds dedupe storage — no Redis added just for dedupe.
- This is **not strict exactly-once processing**: the consumer records `event_id` and then
  upserts the aggregate as separate writes. A crash between them can lose an aggregate
  update; replaying a DLQ message requires removing its dedupe record first, and replays
  after the TTL can double-apply an already-counted event. A Mongo transaction or an
  atomic inbox/projection design would close the gap, at added operational cost.

## Run

```bash
cd backend && docker compose up -d     # mongo :27018 · rabbitmq :5675/15675

# from the repo root
cp .env.example .env                   # shared ACCESS_SECRET (HS256, ≥32 bytes),
set -a; source .env; set +a            # MONGO_*, RABBITMQ_*, CORE_SERVICE_* + API key

cd backend
dotnet run --project src/Crave.Analytics.Api    # API on :5000
```

Local smoke tests live in `scripts/`: `test-local.sh` (fake core double + documented
scenarios), `mint-dev-tokens.js`, `publish-test-event.sh` (consumer path),
`fake-core.js`.

## Docs

[System design](docs/system-design.md) · [API contracts](docs/api-contracts.md) ·
[Folder structure](docs/folder-structure.md)
