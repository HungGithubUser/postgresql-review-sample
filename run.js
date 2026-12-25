#!/usr/bin/env node
// Reproduces the sample report: starts PostgreSQL, seeds it, measures the service before
// and after the six patches, and checks the numbers against expected-ranges.json.
//
//   node run.js          everything (up to ten minutes)
//   node run.js down     remove the database container and its data
//
// Needs: Docker, the .NET 10 SDK, git, Node 20 or later.
// If docker is not on PATH, set the environment variable DOCKER, for example to: wsl -d Ubuntu docker
const { spawnSync } = require('child_process');
const fs = require('fs');
const path = require('path');

const root = __dirname;
const docker = (process.env.DOCKER || 'docker').split(' ');
const container = 'pg-sample-report';
const port = process.env.PG_PORT || '55439';
const runs = 3;
const db = `Host=127.0.0.1;Port=${port};Database=orders;Username=orders;Password=local_sample_only;Maximum Pool Size=20`;
const evidence = path.join(root, 'evidence');
const work = path.join(root, '.work');

function sh(cmd, args, opts = {}) {
  const r = spawnSync(cmd, args, { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024, ...opts, env: { ...process.env, ORDERS_DB: db, ...(opts.env || {}) } });
  if (r.error) throw r.error;
  if (r.status !== 0 && !opts.allowFail) {
    throw new Error(`${cmd} ${args.join(' ')} failed (${r.status})\n${(r.stdout || '').slice(-2000)}\n${(r.stderr || '').slice(-2000)}`);
  }
  return r;
}
const dk = (args, opts) => sh(docker[0], [...docker.slice(1), ...args], opts);
const say = (m) => console.log(`[${new Date().toISOString().slice(11, 19)}] ${m}`);
const clean = (text) => text.split(root).join('.').split(root.replace(/\\/g, '/')).join('.');

function up() {
  dk(['rm', '-f', '-v', container], { allowFail: true });
  dk(['run', '-d', '--name', container, '-e', 'POSTGRES_USER=orders', '-e', 'POSTGRES_PASSWORD=local_sample_only',
    '-e', 'POSTGRES_DB=orders', '-p', `127.0.0.1:${port}:5432`, 'postgres:18']);
  for (let i = 0; i < 60; i++) {
    const ok = dk(['exec', container, 'psql', '-U', 'orders', '-d', 'orders', '-h', '127.0.0.1', '-c', 'select 1'], { allowFail: true });
    if (ok.status === 0) return;
    spawnSync(process.execPath, ['-e', 'setTimeout(()=>{},1000)']);
  }
  throw new Error('PostgreSQL did not start');
}

function copyService(to) {
  fs.rmSync(to, { recursive: true, force: true });
  fs.cpSync(path.join(root, 'service'), path.join(to, 'service'), {
    recursive: true, filter: (src) => !/[\\/](bin|obj)$/.test(src),
  });
}

function measure(phase, serviceDir) {
  const tests = path.join(serviceDir, 'tests', 'Orders.Tests');
  const api = path.join(serviceDir, 'src', 'Orders.Api');
  say(`${phase}: build`);
  sh('dotnet', ['build', tests, '-v', 'q', '--nologo']);
  say(`${phase}: migrate` + (phase === 'before' ? ' and seed (2,000,000 orders, about a minute)' : ''));
  sh('dotnet', ['run', '--no-build', '--project', api, '--', 'migrate']);
  if (phase === 'before') sh('dotnet', ['run', '--no-build', '--project', api, '--', 'seed']);

  const jsonl = path.join(evidence, `${phase}.jsonl`);
  fs.rmSync(jsonl, { force: true });
  for (let i = 1; i <= runs; i++) {
    say(`${phase}: test run ${i} of ${runs}`);
    const t = sh('dotnet', ['test', tests, '--no-build', '--nologo', '--logger', 'console;verbosity=normal'], { allowFail: true, env: { EVIDENCE_FILE: jsonl } });
    const lines = t.stdout.split(/\r?\n/).filter((l, i, all) => !l.startsWith('[xUnit') && (/Error Message:/.test(all[i - 1] || '') || /^\s*(Passed|Failed) |Total tests|^\s+(Passed|Failed):|Error Message|Assert\.|Expected:|Actual:|median /.test(l)));
    fs.writeFileSync(path.join(evidence, `${phase}-tests-run${i}.txt`),
      `$ dotnet test service/tests/Orders.Tests   (${phase} the patches, run ${i})\n` + clean(lines.join('\n')) + '\n');

    const sql = fs.readFileSync(path.join(root, 'service', 'sql', 'order-history.sql'), 'utf8');
    const e = dk(['exec', '-i', container, 'psql', '-U', 'orders', '-d', 'orders', '-X', '-q'], { input: sql });
    fs.writeFileSync(path.join(evidence, `${phase}-f4-explain-run${i}.txt`),
      `$ docker exec -i ${container} psql -U orders -d orders -X -q < service/sql/order-history.sql   (${phase} the patches, run ${i})\n` + e.stdout);
  }
  return fs.readFileSync(jsonl, 'utf8').trim().split('\n').map((l) => JSON.parse(l));
}

// Patch 0004: a build that fails must not be recorded as done by the next migrate.
function failedIndexBuild(serviceDir) {
  const index = 'ix_orders_customer_id_created_at', file = '002_orders_customer_index.sql';
  const psql = (sql) => dk(['exec', container, 'psql', '-U', 'orders', '-d', 'orders', '-X', '-q', '-A', '-t', '-c', sql]).stdout.trim();
  const out = [], states = [];
  const migrate = (title, connection) => {
    const r = sh('dotnet', ['run', '--no-build', '--project', path.join(serviceDir, 'src', 'Orders.Api'), '--', 'migrate'], { allowFail: true, env: { ORDERS_DB: connection } });
    const error = (r.stderr.match(/PostgresException[^:]*: (.*)/) || [])[1];
    const valid = psql(`SELECT coalesce((SELECT CASE WHEN indisvalid THEN 'valid' ELSE 'invalid' END FROM pg_index WHERE indexrelid = to_regclass('${index}')), 'missing')`);
    const recorded = psql(`SELECT count(*) FROM schema_migrations WHERE name = '${file}'`) === '1';
    states.push(`${r.status === 0 ? 'ok' : 'failed'}, ${valid}, ${recorded ? 'recorded' : 'not recorded'}`);
    out.push(title, `  migrate: ${r.status === 0 ? 'ok' : 'failed: ' + error}`, `  index: ${valid}`, `  migration recorded as applied: ${recorded ? 'yes' : 'no'}`, '');
  };
  psql(`DROP INDEX ${index}`);
  psql(`DELETE FROM schema_migrations WHERE name = '${file}'`);
  migrate('1. The build is cancelled after 0.3 seconds (statement_timeout)', db + ';Options=-c statement_timeout=300');
  migrate('2. Migrate again', db);
  psql(`DROP INDEX CONCURRENTLY ${index}`);
  migrate(`3. DROP INDEX CONCURRENTLY ${index}, then migrate again`, db);
  fs.writeFileSync(path.join(evidence, 'after-f4-failed-build.txt'), 'Patch 0004 when the index build fails\n\n' + out.join('\n'));
  return states.join(' / ') === 'failed, invalid, not recorded / failed, invalid, not recorded / ok, valid, recorded';
}

function summarise(all) {
  const expected = JSON.parse(fs.readFileSync(path.join(root, 'expected-ranges.json'), 'utf8'));
  let ok = true;
  const out = ['# Measured in this run', '', `${runs} runs before the patches and ${runs} runs after.`, '',
    '| Finding | Measure | Before | After | Inside expected bounds |', '|---|---|---|---|---|'];
  const range = (vals) => {
    const u = [...new Set(vals)];
    if (u.length === 1) return String(u[0]);
    return typeof u[0] === 'number' ? `${Math.min(...u)} to ${Math.max(...u)}` : u.join(', ');
  };
  const inside = (vals, b) => !b || vals.every((v) => (typeof v === 'boolean' ? v === b[0] : v >= b[0] && v <= b[1]));
  for (const f of ['F1', 'F2', 'F3', 'F4', 'F5a', 'F5b', 'F6']) {
    const keys = [...new Set([...Object.keys(expected.before[f]), ...Object.keys(expected.after[f])])];
    for (const k of keys) {
      const vb = all.before.filter((m) => m.finding === f).map((m) => m.measurement[k]);
      const va = all.after.filter((m) => m.finding === f).map((m) => m.measurement[k]);
      const good = vb.length === runs && va.length === runs && inside(vb, expected.before[f][k]) && inside(va, expected.after[f][k]);
      ok = ok && good;
      out.push(`| ${f} | ${k} | ${range(vb)} | ${range(va)} | ${good ? 'yes' : 'NO'} |`);
    }
  }
  const tests = (phase) => {
    const r = [];
    for (let i = 1; i <= runs; i++) {
      const t = fs.readFileSync(path.join(evidence, `${phase}-tests-run${i}.txt`), 'utf8');
      r.push(`${(t.match(/^\s*Passed:\s*(\d+)/m) || [0, 0])[1]} passed, ${(t.match(/^\s*Failed:\s*(\d+)/m) || [0, 0])[1]} failed`);
    }
    return r;
  };
  const tb = tests('before'), ta = tests('after');
  const testsOk = tb.every((x) => x === '5 passed, 7 failed') && ta.every((x) => x === '12 passed, 0 failed');
  ok = ok && testsOk && all.indexRetryOk;
  out.push('', `Tests before the patches: ${tb.join(' / ')} (expected 5 passed, 7 failed).`,
    `Tests after the patches: ${ta.join(' / ')} (expected 12 passed, 0 failed).`,
    `A failed index build is not recorded as done, and works after the drop: ${all.indexRetryOk ? 'yes' : 'NO'}.`, '', ok ? 'RESULT: PASS' : 'RESULT: FAIL', '');
  fs.writeFileSync(path.join(evidence, 'summary.md'), out.join('\n'));
  console.log(out.join('\n'));
  return ok;
}

function main() {
  if (process.argv[2] === 'down') { dk(['rm', '-f', '-v', container], { allowFail: true }); return; }
  fs.mkdirSync(evidence, { recursive: true });
  say('start PostgreSQL 18 in Docker');
  up();
  dk(['exec', container, 'psql', '-U', 'orders', '-d', 'orders', '-X', '-q', '-t', '-c', 'select version()'], {});

  copyService(path.join(work, 'before'));
  const before = measure('before', path.join(work, 'before', 'service'));

  copyService(path.join(work, 'after'));
  for (const p of fs.readdirSync(path.join(root, 'patches')).sort()) {
    say(`apply ${p}`);
    // GIT_CEILING_DIRECTORIES: without it, git skips the patch when this folder sits inside another repository.
    const opts = { cwd: path.join(work, 'after'), env: { GIT_CEILING_DIRECTORIES: work } };
    sh('git', ['apply', '--ignore-whitespace', path.join(root, 'patches', p)], opts);
    sh('git', ['apply', '--ignore-whitespace', '--check', '-R', path.join(root, 'patches', p)], opts); // fails if it was not applied
  }
  const after = measure('after', path.join(work, 'after', 'service'));

  say('index build time and size');
  const index = 'ix_orders_customer_id_created_at';
  const sql = ['\\timing on', `DROP INDEX ${index};`,
    `CREATE INDEX CONCURRENTLY ${index} ON orders (customer_id, created_at DESC);`, '\\timing off',
    `SELECT pg_size_pretty(pg_relation_size('${index}')) AS index_size, pg_size_pretty(pg_relation_size('orders')) AS table_size;`].join('\n');
  const built = dk(['exec', '-i', container, 'psql', '-U', 'orders', '-d', 'orders', '-X', '-v', 'ON_ERROR_STOP=1'], { input: sql + '\n' });
  fs.writeFileSync(path.join(evidence, 'after-f4-index.txt'), 'Index of patch 0004, dropped and built again after the tests\n' + built.stdout);

  say('make the index build fail, then migrate again');
  const indexRetryOk = failedIndexBuild(path.join(work, 'after', 'service'));

  process.exitCode = summarise({ before, after, indexRetryOk }) ? 0 : 1;
}

main();
