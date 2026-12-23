-- The query EF Core sends for OrderService.LatestForCustomerAsync, with the parameters filled in.
EXPLAIN (ANALYZE, BUFFERS)
SELECT o.id, o.status, o.total_cents, o.created_at
FROM orders AS o
WHERE o.customer_id = 4242
ORDER BY o.created_at DESC
LIMIT 20;
