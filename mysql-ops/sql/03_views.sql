-- Reporting views. sale_status 0 is a completed sale, 1 suspended, 2 cancelled.

-- One row per sale. The totals are sub-selects, so a filter on sale_id or sale_time reaches the base table index.
CREATE VIEW v_sale_totals AS
SELECT
  s.sale_id,
  s.sale_time,
  s.sale_status,
  fn_sale_total(s.sale_id) AS net_total,
  (SELECT COALESCE(SUM(t.sale_tax_amount), 0) FROM ospos_sales_taxes t WHERE t.sale_id = s.sale_id) AS tax,
  (SELECT COALESCE(SUM(p.payment_amount - p.cash_refund), 0) FROM ospos_sales_payments p WHERE p.sale_id = s.sale_id) AS paid
FROM ospos_sales s;

-- Completed sales by day. Good for a dashboard over recent days; for one day use sp_daily_close,
-- which filters on the sale_time index before it groups.
CREATE VIEW v_daily_sales AS
SELECT
  DATE(s.sale_time) AS sale_day,
  COUNT(DISTINCT s.sale_id) AS sales_count,
  COUNT(*) AS line_count,
  SUM(fn_line_total(li.quantity_purchased, li.item_unit_price, li.discount, li.discount_type)) AS net_revenue,
  SUM(ROUND(li.quantity_purchased * li.item_cost_price, 2)) AS cost
FROM ospos_sales s
JOIN ospos_sales_items li ON li.sale_id = s.sale_id
WHERE s.sale_status = 0
GROUP BY DATE(s.sale_time);

-- Completed sales by month and item, the grain a dashboard ranks items and categories on.
CREATE VIEW v_item_monthly_sales AS
SELECT
  CAST(DATE_FORMAT(s.sale_time, '%Y-%m-01') AS DATE) AS sale_month,
  i.item_id,
  i.name,
  i.category,
  SUM(li.quantity_purchased) AS quantity,
  SUM(fn_line_total(li.quantity_purchased, li.item_unit_price, li.discount, li.discount_type)) AS net_revenue,
  SUM(ROUND(li.quantity_purchased * li.item_cost_price, 2)) AS cost
FROM ospos_sales s
JOIN ospos_sales_items li ON li.sale_id = s.sale_id
JOIN ospos_items i ON i.item_id = li.item_id
WHERE s.sale_status = 0
GROUP BY sale_month, i.item_id, i.name, i.category;

CREATE VIEW v_stock_status AS
SELECT
  i.item_id,
  i.name,
  i.category,
  q.location_id,
  l.location_name,
  q.quantity,
  i.reorder_level,
  q.quantity <= i.reorder_level AS at_or_below_reorder_level
FROM ospos_item_quantities q
JOIN ospos_items i ON i.item_id = q.item_id
JOIN ospos_stock_locations l ON l.location_id = q.location_id
WHERE i.deleted = 0 AND i.stock_type = 0;
