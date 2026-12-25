# Sample PostgreSQL report for a .NET service

Start with [REPORT.md](REPORT.md). The service it belongs to: [PostgreSQL help for .NET teams](https://hunggithubuser.github.io/reliable-backend/postgresql.html).

| # | What the customer notices | Before | After |
|---|---|---|---|
| 1 | More units sold than are in stock | 20 buyers got 10 units | 10 got them, 10 were told "out of stock" |
| 2 | Checkout fails when the payment provider is slow | 40 of 120 checkouts failed | 0 of 120 failed |
| 3 | Customers get the same message twice | 200 of 200 messages sent twice | 0 sent twice |
| 4 | "My orders" page gets slower as orders grow | 41 to 391 ms per page query (median) | 0.7 to 7.4 ms |
| 5 | One message that cannot be sent stops the service | Stopped at 3 of 3 starts, 9 customers got the message 3 times | 0 stops, the other 19 got it once |
| 6 | Customers who close the page while paying are charged, but the order stays unpaid | 10 of 10 | 0 of 10 |

This repository is a sample of the work, not a client project. `service/` is a small order service
written for this sample. Problems 1 to 4 were put in on purpose. Problems 5 and 6 were not: a later
check of the sample found them. `REPORT.md` is the report a client would receive. The numbers in the tables can be reproduced with the commands below. The report says where something was checked only once by hand.
AI tools were used to write the service, the tests and the first draft of the report.

## What is here

| Path | What |
|---|---|
| `REPORT.md` | The report: six findings, what was checked and fine, what was not checked |
| `service/` | ASP.NET Core (.NET 10), EF Core 10, Npgsql, PostgreSQL 18. The state before the fixes |
| `patches/` | One small patch per finding |
| `evidence/` | Saved output: test results and `EXPLAIN (ANALYZE, BUFFERS)`, three runs before and three after. `after-f4-index.txt` has the build time and size of the new index, `after-f4-failed-build.txt` shows what happens when that build fails. `evidence/earlier-run/` and `evidence/earlier-run-2/` are earlier full runs, made before two small corrections in patch 0005. Each run used a fresh clone of this repository. The ranges in the texts cover all three |
| `run.js` | Runs everything and checks the numbers against `expected-ranges.json` |

## Reproduce everything

Needs Docker, the .NET 10 SDK, git and Node 20 or later. Port 55439 must be free
(for `node run.js` you can set `PG_PORT` instead). Took eight to eleven minutes here on a busy laptop,
and about five on a GitHub machine.

```
node run.js
```

It starts PostgreSQL 18 in a container named `pg-sample-report`, creates the tables, seeds
20,000 customers, 2,000,000 orders and 3,000,000 order lines, then:

1. runs the tests three times on the service as it is (7 of 12 fail: two for finding 5, one for each other finding),
2. copies the service to `.work/after`, applies the six patches and the two new migrations,
3. runs the tests three times again (all 12 pass),
4. saves the query plan for finding 4 each time,
5. makes the index build of patch 0004 fail, and checks that the next migrate does not record it as done,
6. writes `evidence/summary.md`.

The run replaces the saved output in `evidence/`; `git checkout evidence` brings it back.

The last line is `RESULT: PASS` when every number is inside `expected-ranges.json`.
Remove the container afterwards with `node run.js down`.

If Docker runs inside WSL on Windows, set `DOCKER` first:

- PowerShell: `$env:DOCKER="wsl -d Ubuntu docker"; node run.js`
- cmd: `set "DOCKER=wsl -d Ubuntu docker"`, then `node run.js`
- bash: `DOCKER="wsl -d Ubuntu docker" node run.js`

## The same steps by hand

These commands work in cmd, PowerShell and bash. Start in the folder of this README.

Start the database, build, create the tables and seed them:

```
docker run -d --name pg-sample-report -e POSTGRES_USER=orders -e POSTGRES_PASSWORD=local_sample_only -e POSTGRES_DB=orders -p 127.0.0.1:55439:5432 postgres:18
docker cp service/sql/order-history.sql pg-sample-report:order-history.sql
cd service
dotnet build tests/Orders.Tests
dotnet run --no-build --project src/Orders.Api -- migrate
dotnet run --no-build --project src/Orders.Api -- seed
```

Run the tests and show the query plan for finding 4. Seven tests fail: F1, F2, F3, F4, F5 (two) and F6.

```
dotnet test tests/Orders.Tests --no-build
docker exec pg-sample-report psql -U orders -d orders -f order-history.sql
```

Apply the patches:

```
cd ..
git apply patches/0001-stock-reserve-atomic-update.patch
git apply patches/0002-checkout-no-connection-during-payment-call.patch
git apply patches/0003-outbox-skip-locked.patch
git apply patches/0004-orders-customer-index.patch
git apply patches/0005-outbox-one-message-at-a-time.patch
git apply patches/0006-checkout-finish-after-closed-page.patch
```

Build again, run the new migrations and repeat the tests. All 12 pass.

```
cd service
dotnet build tests/Orders.Tests
dotnet run --no-build --project src/Orders.Api -- migrate
dotnet test tests/Orders.Tests --no-build
docker exec pg-sample-report psql -U orders -d orders -f order-history.sql
```

Run one test from `service/` with `dotnet test tests/Orders.Tests --filter F1` (or F2 to F6).

When you are done, remove the database with `docker rm -f -v pg-sample-report` (`-v` also deletes its data volume).

If you downloaded this folder without git and it sits inside another git repository, `git apply` skips
the patches without an error. Run `git init` in this folder first.

Patches 0001 to 0004 can each be applied on their own. 0005 needs 0003 first, and 0006 needs 0002 first.

## Limits of this sample

- The service was written for the sample. A real system is larger and its
  problems are not labelled.
- The database runs on one laptop in Docker, and the laptop was busy with other work. Timings on a server will differ; the plans
  should not. Failure counts can move a little on a busy machine: in one later run, not saved here,
  180 to 200 of the 200 messages were sent twice.
- The payment provider and the message sender are stand-ins that wait and return.
