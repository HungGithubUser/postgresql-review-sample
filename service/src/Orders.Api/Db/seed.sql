-- Invented data for the sample. Fixed random seed, so every run seeds the same rows.
SELECT setseed(0.42);

INSERT INTO customers (name, city, created_at)
SELECT 'Customer ' || g,
       (ARRAY['Utrecht','Lyon','Porto','Graz','Aarhus','Gent','Turku','Brno'])[1 + (g % 8)],
       now() - (random() * interval '900 days')
FROM generate_series(1, 20000) g;

INSERT INTO products (sku, name, price_cents, stock)
SELECT 'SKU-' || lpad(g::text, 5, '0'), 'Product ' || g, 500 + (random() * 20000)::int, 100 + (random() * 900)::int
FROM generate_series(1, 2000) g;

INSERT INTO orders (customer_id, status, total_cents, created_at, paid_at, payment_reference)
SELECT 1 + floor(random() * 20000)::bigint,
       CASE WHEN g % 50 = 0 THEN 'cancelled' ELSE 'paid' END,
       1000 + (random() * 50000)::bigint,
       t.created_at,
       CASE WHEN g % 50 = 0 THEN NULL ELSE t.created_at + interval '2 minutes' END,
       CASE WHEN g % 50 = 0 THEN NULL ELSE 'seed-' || g END
FROM generate_series(1, 2000000) g,
     LATERAL (SELECT now() - ((random() + g * 0) * interval '730 days') AS created_at) t;

INSERT INTO order_lines (order_id, product_id, quantity, unit_price_cents)
SELECT 1 + floor(random() * 2000000)::bigint, 1 + floor(random() * 2000)::bigint, 1 + floor(random() * 4)::int, 500 + (random() * 20000)::int
FROM generate_series(1, 3000000) g;

INSERT INTO outbox_messages (order_id, kind, payload, created_at, sent_at)
SELECT g, 'order-confirmation', '{"orderId":' || g || '}', now() - interval '1 day', now() - interval '1 day'
FROM generate_series(1, 5000) g;
