-- The till's own "Items summary" report for one month, kept as the before measurement. These statements are what
-- OSPOS 3.3.9 builds at run time in application/models/reports/Summary_report.php and Summary_items.php with its
-- default settings (filter on DATE(sale_time), tax not included in prices, 2 decimals, completed sales, all
-- locations). MIT licence, see ../../NOTICE. Two temporary tables, then the report; each one filters on
-- DATE(sale_time), which hides the column from its index.

DROP TEMPORARY TABLE IF EXISTS ospos_sales_items_taxes_temp, ospos_sales_payments_temp;

CREATE TEMPORARY TABLE ospos_sales_items_taxes_temp (INDEX (sale_id), INDEX (item_id)) ENGINE=MEMORY
(
  SELECT sales_items_taxes.sale_id AS sale_id,
         sales_items_taxes.item_id AS item_id,
         sales_items_taxes.line AS line,
         SUM(ROUND(sales_items_taxes.item_tax_amount, 2)) AS tax
  FROM ospos_sales_items_taxes AS sales_items_taxes
  INNER JOIN ospos_sales AS sales ON sales.sale_id = sales_items_taxes.sale_id
  INNER JOIN ospos_sales_items AS sales_items
    ON sales_items.sale_id = sales_items_taxes.sale_id AND sales_items.line = sales_items_taxes.line
  WHERE DATE(sale_time) BETWEEN '2026-06-01' AND '2026-06-30'
  GROUP BY sale_id, item_id, line
);

CREATE TEMPORARY TABLE ospos_sales_payments_temp (PRIMARY KEY (sale_id), INDEX (sale_id))
(
  SELECT payments.sale_id AS sale_id,
         SUM(CASE WHEN payments.cash_adjustment = 0 THEN payments.payment_amount ELSE 0 END) AS sale_payment_amount,
         SUM(CASE WHEN payments.cash_adjustment = 1 THEN payments.payment_amount ELSE 0 END) AS sale_cash_adjustment,
         SUM(payments.cash_refund) AS sale_cash_refund,
         GROUP_CONCAT(CONCAT(payments.payment_type, ' ', (payments.payment_amount - payments.cash_refund)) SEPARATOR ', ') AS payment_type
  FROM ospos_sales_payments AS payments
  INNER JOIN ospos_sales AS sales ON sales.sale_id = payments.sale_id
  WHERE DATE(sale_time) BETWEEN '2026-06-01' AND '2026-06-30'
  GROUP BY sale_id
);

SELECT
  MAX(items.name) AS name,
  MAX(items.category) AS category,
  MAX(items.cost_price) AS cost_price,
  MAX(items.unit_price) AS unit_price,
  SUM(sales_items.quantity_purchased) AS quantity_purchased,
  IFNULL(ROUND(SUM(CASE WHEN sales_items.discount_type = 0
      THEN sales_items.quantity_purchased * sales_items.item_unit_price - ROUND(sales_items.quantity_purchased * sales_items.item_unit_price * sales_items.discount / 100, 2)
      ELSE sales_items.quantity_purchased * (sales_items.item_unit_price - sales_items.discount) END), 2) + IFNULL(SUM(payments.sale_cash_adjustment), 0), 0) AS subtotal,
  IFNULL(SUM(sales_items_taxes.tax), 0) AS tax,
  ROUND(SUM(CASE WHEN sales_items.discount_type = 0
      THEN sales_items.quantity_purchased * sales_items.item_unit_price - ROUND(sales_items.quantity_purchased * sales_items.item_unit_price * sales_items.discount / 100, 2)
      ELSE sales_items.quantity_purchased * (sales_items.item_unit_price - sales_items.discount) END), 2)
    + IFNULL(SUM(sales_items_taxes.tax), 0) + IFNULL(SUM(payments.sale_cash_adjustment), 0) AS total,
  SUM(sales_items.item_cost_price * sales_items.quantity_purchased) AS cost,
  (ROUND(SUM(CASE WHEN sales_items.discount_type = 0
      THEN sales_items.quantity_purchased * sales_items.item_unit_price - ROUND(sales_items.quantity_purchased * sales_items.item_unit_price * sales_items.discount / 100, 2)
      ELSE sales_items.quantity_purchased * (sales_items.item_unit_price - sales_items.discount) END), 2) + IFNULL(SUM(payments.sale_cash_adjustment), 0))
    - SUM(sales_items.item_cost_price * sales_items.quantity_purchased) AS profit
FROM ospos_sales_items AS sales_items
INNER JOIN ospos_sales AS sales ON sales_items.sale_id = sales.sale_id
LEFT OUTER JOIN ospos_sales_items_taxes_temp AS sales_items_taxes
  ON sales_items.sale_id = sales_items_taxes.sale_id AND sales_items.item_id = sales_items_taxes.item_id AND sales_items.line = sales_items_taxes.line
LEFT OUTER JOIN ospos_sales_payments_temp AS payments ON sales.sale_id = payments.sale_id
INNER JOIN ospos_items AS items ON sales_items.item_id = items.item_id
WHERE DATE(sales.sale_time) BETWEEN '2026-06-01' AND '2026-06-30'
  AND sales.sale_status = 0
  AND (sales.sale_type = 0 OR sales.sale_type = 1 OR sales.sale_type = 4)
GROUP BY items.item_id
ORDER BY name, items.item_id;
