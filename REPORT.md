# PostgreSQL review of the order service: sample report

**This is a sample.** The service in `service/` was written for this report. Problems 1 to 4 were put in on purpose. Problems 5 and 6 were not: a later check of the sample found them. It is not a client's system. AI tools were used to write the service, the tests and the first draft of this text. Every number was measured on one laptop: PostgreSQL 18 in Docker, .NET 10, EF Core 10, 2,000,000 seeded orders. `README.md` shows how to repeat it.

## Summary

Six problems. Each has a test that fails before the fix and passes after, and each fix is one patch in `patches/`.

| # | What the customer notices | Before | After | Priority |
|---|---|---|---|---|
| 1 | More units sold than are in stock | 20 buyers got 10 units | 10 got them, 10 were told "out of stock" | High |
| 2 | Checkout fails when the payment provider is slow | 40 of 120 checkouts failed | 0 of 120 failed | High |
| 3 | Customers get the same message twice | 200 of 200 messages sent twice | 0 sent twice | Medium |
| 4 | "My orders" page gets slower as orders grow | 41 to 391 ms per page query (median) | 0.7 to 7.4 ms | Medium |
| 5 | One message that cannot be sent stops the service | Stopped at 3 of 3 starts, 9 customers got the message 3 times | 0 stops, the other 19 got it once | High |
| 6 | Customers who close the page while paying are charged, but the order stays unpaid | 10 of 10 | 0 of 10 | High |

Ranges are the lowest and highest of nine runs before the fixes and nine after, saved in `evidence/`. One number means all nine runs gave it. The laptop was busy with other work, so the times are longer and vary more than on a quiet machine.

Three more payment risks are open and not fixed here: see "Not fixed".

Start with 3 and 5 together: one bad address takes the whole service down, and patch 0005 builds on 0003. Then 1, 2 and 6 (0006 builds on 0002): these problems oversell stock, lose sales or take money for an order that stays unpaid. Effort figures are estimates.

**Putting it live.** Fixes 1, 3 and 5 work fully only when no instance with the old code is running: an old instance can still oversell or send a message twice. Stop the old instances first, or expect some repeats during the change. To go back, deploy the old code: the new index and columns can stay (read in the code, not tested).

## Finding 1: stock is oversold when buyers arrive together

**What the customer notices.** Two people buy the last item. Both get a confirmation. One cannot be shipped.

**Evidence.** `StockService.ReserveAsync` reads the stock, checks it in C#, then writes the new value. Overlapping requests all read the same number. Test `F1`: 10 units, 20 buyers at once. All 20 were confirmed, and the stock column still showed 9.

**Fix.** `patches/0001`: one `UPDATE ... SET stock = stock - 1 WHERE stock >= 1`. After: 10 confirmed, 10 refused, stock 0.

**Effort.** About 1 hour. **Risk.** Low. Any other code that changes stock needs the same pattern. An unknown product id used to give an error; it now gets "out of stock".

## Finding 2: a slow payment provider uses up every database connection

**What the customer notices.** On a busy day, checkout hangs for 15 seconds and then fails.

**Evidence.** `CheckoutService.PayAsync` opens a transaction, calls the payment provider, then commits. A database connection is held during the whole network call, and the pool has 20. Other requests share those 20; that was not tested. Test `F2`: 120 checkouts at once, provider answering in 4 seconds. 40 failed with "The connection pool has been exhausted", 80 were paid, and the run took 16.0 to 16.4 seconds.

**Fix.** `patches/0002`: read the order, call the provider with no connection held, then mark the order paid with one short statement. After: 0 failed, 120 paid, 4.1 to 4.5 seconds.

**Effort.** About 2 hours. **Risk.** Medium. The charge and the "paid" mark were never one unit: a database rollback cannot undo a charge. See "Not fixed".

## Finding 3: two instances send every message twice

**What the customer notices.** Two confirmations for one order.

**Evidence.** `ShipmentWorker` selects pending messages, sends them, then marks them sent. Two instances select the same rows. Test `F3`: 200 pending messages and two workers at once, as two instances would have. 400 sends, every message twice.

**Fix.** `patches/0003`: select with `FOR UPDATE SKIP LOCKED` inside a transaction. After: 200 sends, none twice, none missed.

**Effort.** About 1 hour. **Risk.** Medium. The fix keeps one connection and transaction open while up to 20 messages are sent, the pattern finding 2 warns about. It is acceptable for one worker per instance, not for many. If an instance dies mid-batch, that batch is sent again later. Fix 5 changes both: it holds the transaction for one message at a time, so at most one message repeats.

## Finding 4: the "my orders" page reads the whole orders table

**What the customer notices.** Nothing at first, then a slower page as orders pile up.

**Evidence.** There is no index on `orders.customer_id`. `EXPLAIN (ANALYZE, BUFFERS)` shows a parallel scan of all 2,000,000 rows: about 22,600 pages read to return 20 rows, 35 to 253 ms in the database.

**Fix.** `patches/0004`: an index on `(customer_id, created_at DESC)`, built with `CREATE INDEX CONCURRENTLY` so orders can still be written meanwhile. After: 26 pages read, 0.11 to 1.5 ms in the database.

**Effort.** About 30 minutes. **Risk.** Low here. On a much larger table, first check the free disk space (the index and its temporary sort files), build at a quiet hour, and look for long-running transactions: the build waits for them, though orders can still be written. Do not put a time limit on the build. The index took 1.1 to 2.6 seconds to build here and uses 60 MB beside a 176 MB table. It adds some cost to writes, not measured. If the build fails, PostgreSQL leaves an invalid index that queries do not use. The next migrate then stops with "already exists" and does not record the migration as done. Run `DROP INDEX CONCURRENTLY ix_orders_customer_id_created_at` and migrate again. Tested by cancelling the build: `evidence/after-f4-failed-build.txt`.

## Finding 5: one message that cannot be sent stops the service

**What the customer notices.** The shop goes down. Some customers get the same confirmation again and again, others get none.

**Evidence.** `ShipmentWorker` marks a batch as sent only after the last message. If one send fails, the marks of the messages before it are lost. The error also leaves `OutboxPump`, and .NET then [stops the whole service](https://learn.microsoft.com/dotnet/core/compatibility/core-libraries/6.0/hosting-exception-handling). Test `F5` runs the whole service with 20 waiting messages, and the provider refuses the tenth. The service stopped at each of 3 starts. Messages 1 to 9 went out 3 times each, messages 11 to 20 never. A second test drops the database connections once during a batch: the service stopped, and all 20 messages went out twice. Fix 3 alone does not change either result.

**Fix.** `patches/0005`, on top of 0003: take, send and save one message at a time. A failed message is tried again after 1, 2, 4 and more minutes, ten times at most, with the error saved in the row (these waiting times and the limit were checked once by hand, not by a test in this repository). An error in the loop is logged and the loop goes on. After: 0 stops, the other 19 messages sent once each. With the lost connection, only the message being sent at that moment went out twice.

**Effort.** About half a day. **Risk.** Medium. It adds three columns to `outbox_messages`; run the migration before the new code starts. That is quick, but it needs the table for itself for a moment. If it has to wait for a worker that is sending, new orders wait too, so it gives up after 2 seconds and can be run again. The tenth try comes about 8.5 hours after the first. After that the message stays unsent, so somebody must watch for those rows, above all after a long outage at the mail provider. Receivers should still accept a repeat. The transaction stays open while one message is sent, so give the real mail client a time limit of a few seconds: a send that hangs would stop all messages of that instance, without an error in the log.

## Finding 6: closing the page during payment leaves a charged order unpaid

**What the customer notices.** The payment is slow, so they close the page. The money is gone and the order still says "pending". They may pay again.

**Evidence.** When the page closes, ASP.NET Core cancels the request's `CancellationToken`. `CheckoutService.PayAsync` passes that token to the charge and to the update after it. So the code stops waiting for the provider's answer and never marks the order paid. Test `F6` sends 10 payments over real connections to a provider that charges at once and answers after 1 second, and closes the connections in between. 10 charged, 0 marked paid. Fix 2 alone does not change this.

**Fix.** `patches/0006`, on top of 0002: the charge and the update no longer stop when the page closes. After: 10 charged, 10 marked paid.

**Effort.** About 1 hour. **Risk.** Low. The charge no longer ends with the request, so the real provider client needs its own time limit.

## Checked and found fine

- An order, its lines and its confirmation message are saved in one transaction (read in the code). A test makes the second line fail and no order is left behind.
- Looking up an order by id, the lines of an order, and the pending messages all use an index.
- The database refuses negative stock with a CHECK constraint.
- Money is stored as whole cents, not as floating-point numbers.

## Not fixed

- **The caller sets the price. Priority: high, about half a day.** `POST /orders` takes `UnitPriceCents` from the request, and `OrderService.CreateAsync` stores it and adds up the total from it. Nothing compares it with `products.price_cents`, and `order_lines` has no rule against a negative price. Anyone who can send that request can order at any price. The cure: read the prices from `products` on the server, and add a CHECK constraint. Add it with `NOT VALID` and a short `lock_timeout`, then run `VALIDATE CONSTRAINT` as a separate step: a plain `ADD CONSTRAINT` blocks the table while it checks every row. Validation fails if a negative price is already stored, so look for those first. Read in the code, not tested.
- **Double charge. Priority: high, about half a day.** Two pay requests for the same order at the same moment can both reach the payment provider, before and after fix 2. The cure is an idempotency key sent to the provider. Fix 6 does not prevent this: a customer who closes the page and pays again at once can still pay twice.
- **Charged but not marked paid. Priority: high, about a day.** If the service stops or the update fails after the charge, the order stays "pending". Fix 6 covers only the closed page. With fix 2 the update needs a free connection of its own, so a full pool can now cause this too. A job that compares orders with the provider is needed.
- **No index on `order_lines.product_id`. Priority: low, about 30 minutes.** Deleting one product took 1.6 seconds here (measured once), because PostgreSQL reads all 3,000,000 order lines to check that none uses it. It matters only if products are deleted; blocking new orders for a product is usually the better way. If you add the index, build it with `CONCURRENTLY`, as in finding 4.

## Not checked

- Backups, replication, server settings, upgrades, monitoring.
- Security: roles, permissions, network access.
- Behaviour behind a connection pooler such as PgBouncer.
- Higher load, real server hardware, a real payment provider or mail service. The last two are stand-ins here.
