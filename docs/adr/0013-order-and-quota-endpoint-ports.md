# ADR 0013: Provider-independent order and quota endpoints

## Problem

OrdersController injected EfTradingRepository and accepted an OrderEntity from the SQLite adapter project. SystemController injected MonthlyDocumentQuota even though startup initialized the selected IMonthlyDocumentQuota. A quota substitution could therefore leave the controller reading an uninitialized default SQLite table and return HTTP 500.

## Decision

OrdersController receives IOrderStore and exchanges TradingOrder, both in the provider-independent Trading library. TradingOrder preserves the eight existing HTTP fields, their types and defaults: Id, ClientOrderId, Symbol, Quantity, LimitPrice, Side, Status and CreatedUtc. JSON HTTP names, POST created responses, recent-order ordering and the 1–500 read limit remain unchanged.

IOrderStore.InsertOrderIntentAsync owns the joint order-intent/outbox commit. It accepts the order rather than arbitrary event JSON. EfTradingRepository implements the port, maps to/from its EF entity internally, and serializes the same OrderIntentCreated payload from the DTO. Validation, ClientOrderId uniqueness, duplicate false responses, failed-save rollback and cancellation semantics are retained. If a client explicitly supplies an empty Guid, EF still generates the stored identity as before; the outbox payload now uses that generated identity instead of retaining an empty Guid. OrderEntity remains inside the SQLite adapter and is not used as an HTTP input or result.

The composition root binds the default IOrderStore with TryAddSingleton, preserving a pre-registered adapter. Existing SQLite bootstrap, health and outbox dispatch use the configured EF factory. A replacement backend must provide the corresponding initialization/dispatch infrastructure; replacing only an order endpoint adapter does not migrate an outbox to a different database engine. The HTTP substitution test selects a real SQLite owner consistently for its port, initializer, health check and existing dispatcher.

SystemController receives IMonthlyDocumentQuota. Analysis, startup and operational usage reporting now resolve the same selected quota port. The limits response and reservation/accounting semantics are unchanged.

This increment does not alter order validation policy, broker integration, outbox leases or per-business startup isolation. No SQL migration or package is introduced.

## Verification

Three tests first fail on the original code: provider types leak through the order/system controller signatures, and the real authenticated limits endpoint fails when quota persistence is replaced. A further boundary test reproduces an empty-Guid event payload despite EF generating a nonempty order identity; it passes after using the actual assigned key in the event.

Thirteen new real-database cases cover the controller boundaries, an injected order adapter exercised through authenticated HTTP, default order field values and JSON shape, duplicate requests and restart, unchanged outbox dispatch on the selected owner, matching order/event payloads including EF-generated identities, rollback on an outbox insert failure followed by retry, invalid order rejection, canceled writes, descending reads with 1–500 bounds, and quota reporting across HTTP/restart. Upstream services are disabled or stubbed; database IO is not mocked.

Full Release/Debug builds, production formatting, all tests and unchanged global/changed-source 80% coverage gates remain required. A03/A04/A05/A07/A08 remain separate architecture findings.
