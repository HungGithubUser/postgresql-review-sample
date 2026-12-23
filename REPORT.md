# PostgreSQL review of the order service: sample report

**This is a sample.** The service in `service/` was written for this report and its four problems were put in on purpose. It is not a client's system. AI tools were used to write the service, the tests and the first draft of this text. Every number was measured on one laptop: PostgreSQL 18 in Docker, .NET 10, EF Core 10, 2,000,000 seeded orders. `README.md` shows how to repeat it.

## Summary

Four problems. Each has a test that fails before the fix and passes after, and each fix is one small patch in `patches/`.

| # | What the customer notices | Before | After | Priority |
|---|---|---|---|---|
| 1 | More units sold than are in stock | 20 buyers got 10 units | 10 got them, 10 were told "out of stock" | High |
| 2 | Checkout fails when the payment provider is slow | 40 of 120 checkouts failed | 0 of 120 failed | High |
| 3 | Customers get the same message twice | 200 of 200 messages sent twice | 0 sent twice | Medium |
| 4 | "My orders" page gets slower as orders grow | 32 to 69 ms per request (median) | 1.0 to 1.6 ms | Medium |

Ranges are the lowest and highest of six runs, saved in `evidence/`. One number means all six runs gave it.

Two more payment risks are open and not fixed here: see "Not fixed".

Fix 1 and 2 first: they lose sales. Fix 3 before running a second instance. Effort figures are estimates.

## Finding 1: stock is oversold when buyers arrive together

**What the customer notices.** Two people buy the last item. Both get a confirmation. One cannot be shipped.

**Evidence.** `StockService.ReserveAsync` reads the stock, checks it in C#, then writes the new value. Overlapping requests all read the same number. Test `F1`: 10 units, 20 buyers at once. All 20 were confirmed, and the stock column still showed 8 or 9.

**Fix.** `patches/0001`: one `UPDATE ... SET stock = stock - 1 WHERE stock >= 1`. After: 10 confirmed, 10 refused, stock 0.

**Effort.** About 1 hour. **Risk.** Low. Any other code that changes stock needs the same pattern. An unknown product id used to give an error; it now gets "out of stock".

## Finding 2: a slow payment provider uses up every database connection

**What the customer notices.** On a busy day, checkout hangs for 15 seconds and then fails.

**Evidence.** `CheckoutService.PayAsync` opens a transaction, calls the payment provider, then commits. A database connection is held during the whole network call, and the pool has 20. Other requests share those 20; that was not tested. Test `F2`: 120 checkouts at once, provider answering in 4 seconds. 40 failed with "The connection pool has been exhausted", 80 were paid, and the run took 16.1 to 16.9 seconds.

**Fix.** `patches/0002`: read the order, call the provider with no connection held, then mark the order paid with one short statement. After: 0 failed, 120 paid, 4.1 to 4.8 seconds.

**Effort.** About 2 hours. **Risk.** Medium. The charge and the "paid" mark were never one unit: a database rollback cannot undo a charge. See "Not fixed".

## Finding 3: two instances send every message twice

**What the customer notices.** Two confirmations for one order.

**Evidence.** `ShipmentWorker` selects pending messages, sends them, then marks them sent. Two instances select the same rows. Test `F3`: 200 pending messages, two instances. 400 sends, every message twice.

**Fix.** `patches/0003`: select with `FOR UPDATE SKIP LOCKED` inside a transaction. After: 200 sends, none twice, none missed.

**Effort.** About 1 hour. **Risk.** Medium. The fix keeps one connection and transaction open while up to 20 messages are sent, the pattern finding 2 warns about. It is acceptable for one worker per instance, not for many. If an instance dies mid-batch, that batch is sent again later, so receivers should accept a repeat.

## Finding 4: the "my orders" page reads the whole orders table

**What the customer notices.** Nothing at first, then a slower page as orders pile up.

**Evidence.** There is no index on `orders.customer_id`. `EXPLAIN (ANALYZE, BUFFERS)` shows a parallel scan of all 2,000,000 rows: about 22,600 pages read to return 20 rows, 33.6 to 52.8 ms in the database.

**Fix.** `patches/0004`: an index on `(customer_id, created_at DESC)`, built with `CREATE INDEX CONCURRENTLY` so orders can still be written meanwhile. After: 26 pages read, 0.09 to 0.23 ms in the database.

**Effort.** About 30 minutes. **Risk.** Low. The index took 1.2 seconds to build here and uses 60 MB beside a 176 MB table. It adds some cost to writes, not measured. If the build fails, PostgreSQL leaves an invalid index that queries do not use. The next migrate then stops with "already exists" and does not record the migration as done. Run `DROP INDEX CONCURRENTLY ix_orders_customer_id_created_at` and migrate again. Tested by cancelling the build: `evidence/after-f4-failed-build.txt`.

## Checked and found fine

- An order, its lines and its confirmation message are saved in one transaction (read in the code). A test makes the second line fail and no order is left behind.
- Looking up an order by id, the lines of an order, and the pending messages all use an index.
- The database refuses negative stock with a CHECK constraint.
- Money is stored as whole cents, not as floating-point numbers.

## Not fixed

- **Double charge. Priority: high, about half a day.** Two pay requests for the same order at the same moment can both reach the payment provider, before and after fix 2. The cure is an idempotency key sent to the provider.
- **Charged but not marked paid. Priority: high, about a day.** If the service stops or the update fails after the charge, the order stays "pending". With fix 2 the update needs a free connection of its own, so a full pool can now cause this too. A job that compares orders with the provider is needed.
- **No index on `order_lines.product_id`. Priority: low, about 30 minutes.** Deleting one product took about 1.6 seconds here, because PostgreSQL reads all 3,000,000 order lines to check that none uses it. It matters only if products are deleted; blocking new orders for a product is usually the better way.

## Not checked

- Backups, replication, server settings, upgrades, monitoring.
- Security: roles, permissions, network access.
- Behaviour behind a connection pooler such as PgBouncer.
- Higher load, real server hardware, a real payment provider or mail service. The last two are stand-ins here.
