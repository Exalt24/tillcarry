DELIMITER $$

-- Closes one day: totals and payments by type for completed sales. Running it again replaces that day's rows.
-- It returns no result set, so the scheduled event can call it.
CREATE PROCEDURE sp_daily_close(IN p_day DATE)
BEGIN
  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    ROLLBACK;
    RESIGNAL;
  END;

  IF p_day IS NULL OR p_day > CURRENT_DATE THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'sp_daily_close needs a day that is not in the future';
  END IF;

  START TRANSACTION;

  DELETE FROM ops_daily_close WHERE close_day = p_day;

  INSERT INTO ops_daily_close (close_day, sales_count, line_count, net_revenue, cost, tax, closed_at)
  SELECT
    p_day,
    COUNT(DISTINCT s.sale_id),
    COUNT(li.sale_id),
    COALESCE(SUM(fn_line_total(li.quantity_purchased, li.item_unit_price, li.discount, li.discount_type)), 0),
    COALESCE(SUM(ROUND(li.quantity_purchased * li.item_cost_price, 2)), 0),
    (SELECT COALESCE(SUM(t.sale_tax_amount), 0)
       FROM ospos_sales s2
       JOIN ospos_sales_taxes t ON t.sale_id = s2.sale_id
      WHERE s2.sale_status = 0 AND s2.sale_time >= p_day AND s2.sale_time < p_day + INTERVAL 1 DAY),
    NOW()
  FROM ospos_sales s
  LEFT JOIN ospos_sales_items li ON li.sale_id = s.sale_id
  WHERE s.sale_status = 0 AND s.sale_time >= p_day AND s.sale_time < p_day + INTERVAL 1 DAY;

  INSERT INTO ops_daily_close_payments (close_day, payment_type, payments, amount)
  SELECT p_day, p.payment_type, COUNT(*), SUM(p.payment_amount - p.cash_refund)
  FROM ospos_sales s
  JOIN ospos_sales_payments p ON p.sale_id = s.sale_id
  WHERE s.sale_status = 0 AND s.sale_time >= p_day AND s.sale_time < p_day + INTERVAL 1 DAY
  GROUP BY p.payment_type;

  COMMIT;
END$$

-- What to order for one location: items whose stock is under the reorder level plus the sales expected over
-- p_cover_days, at the rate of the p_window_days before p_as_of. Orders are whole receiving packs.
CREATE PROCEDURE sp_reorder_report(IN p_location INT, IN p_as_of DATE, IN p_window_days INT, IN p_cover_days INT)
BEGIN
  IF p_window_days IS NULL OR p_window_days < 1 OR p_cover_days IS NULL OR p_cover_days < 0 OR p_as_of IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'sp_reorder_report needs a date, a window of 1 day or more and cover days of 0 or more';
  END IF;

  WITH sold AS (
    SELECT li.item_id, SUM(li.quantity_purchased) AS qty
    FROM ospos_sales s
    JOIN ospos_sales_items li ON li.sale_id = s.sale_id
    WHERE s.sale_status = 0
      AND s.sale_time >= p_as_of - INTERVAL p_window_days DAY
      AND s.sale_time < p_as_of
      AND li.item_location = p_location
    GROUP BY li.item_id
  ), stock AS (
    SELECT
      i.item_id,
      i.name,
      sp.company_name AS supplier,
      q.quantity AS on_hand,
      i.reorder_level,
      COALESCE(sold.qty, 0) AS sold_in_window,
      COALESCE(NULLIF(i.receiving_quantity, 0), 1) AS pack,
      i.reorder_level + GREATEST(COALESCE(sold.qty, 0), 0) * p_cover_days / p_window_days - q.quantity AS shortfall
    FROM ospos_item_quantities q
    JOIN ospos_items i ON i.item_id = q.item_id
    LEFT JOIN ospos_suppliers sp ON sp.person_id = i.supplier_id
    LEFT JOIN sold ON sold.item_id = i.item_id
    WHERE q.location_id = p_location AND i.deleted = 0 AND i.stock_type = 0
  )
  SELECT
    item_id,
    name,
    supplier,
    on_hand,
    reorder_level,
    sold_in_window,
    IF(sold_in_window > 0, ROUND(on_hand * p_window_days / sold_in_window, 1), NULL) AS days_of_cover,
    CEILING(shortfall / pack) * pack AS suggested_order
  FROM stock
  WHERE shortfall > 0
  ORDER BY days_of_cover IS NULL, days_of_cover, item_id;
END$$

-- The till's "Items summary" report for a date range, both days included. Same columns, rows and cents as
-- sql/report_before.sql: a plain range on sale_time so an index can serve it, no temporary tables built by hand,
-- and lines and taxes each summed per item once before the item names are joined.
CREATE PROCEDURE sp_item_summary_report(IN p_from DATE, IN p_to DATE)
BEGIN
  SELECT
    i.name,
    i.category,
    i.cost_price,
    i.unit_price,
    t.quantity_purchased,
    IFNULL(ROUND(t.price, 2) + t.cash_adjustment, 0) AS subtotal,
    IFNULL(x.tax, 0) AS tax,
    ROUND(t.price, 2) + IFNULL(x.tax, 0) + t.cash_adjustment AS total,
    t.cost,
    (ROUND(t.price, 2) + t.cash_adjustment) - t.cost AS profit
  FROM (
    SELECT
      li.item_id,
      SUM(li.quantity_purchased) AS quantity_purchased,
      SUM(CASE WHEN li.discount_type = 0
          THEN li.quantity_purchased * li.item_unit_price - ROUND(li.quantity_purchased * li.item_unit_price * li.discount / 100, 2)
          ELSE li.quantity_purchased * (li.item_unit_price - li.discount) END) AS price,
      SUM(li.item_cost_price * li.quantity_purchased) AS cost,
      IFNULL(SUM(a.amount), 0) AS cash_adjustment
    FROM ospos_sales s
    JOIN ospos_sales_items li ON li.sale_id = s.sale_id
    LEFT JOIN (
      SELECT p.sale_id, SUM(p.payment_amount) AS amount
      FROM ospos_sales s
      JOIN ospos_sales_payments p ON p.sale_id = s.sale_id
      WHERE s.sale_status = 0 AND s.sale_type IN (0, 1, 4)
        AND s.sale_time >= p_from AND s.sale_time < p_to + INTERVAL 1 DAY
        AND p.cash_adjustment = 1
      GROUP BY p.sale_id
    ) AS a ON a.sale_id = s.sale_id
    WHERE s.sale_status = 0 AND s.sale_type IN (0, 1, 4)
      AND s.sale_time >= p_from AND s.sale_time < p_to + INTERVAL 1 DAY
    GROUP BY li.item_id
  ) AS t
  JOIN ospos_items i ON i.item_id = t.item_id
  LEFT JOIN (
    SELECT li.item_id, SUM(ROUND(tx.item_tax_amount, 2)) AS tax
    FROM ospos_sales s
    JOIN ospos_sales_items li ON li.sale_id = s.sale_id
    JOIN ospos_sales_items_taxes tx ON tx.sale_id = li.sale_id AND tx.item_id = li.item_id AND tx.line = li.line
    WHERE s.sale_status = 0 AND s.sale_type IN (0, 1, 4)
      AND s.sale_time >= p_from AND s.sale_time < p_to + INTERVAL 1 DAY
    GROUP BY li.item_id
  ) AS x ON x.item_id = t.item_id
  ORDER BY i.name, i.item_id;
END$$
-- Finds five kinds of inconsistency and, with p_apply = 1, repairs them in one transaction:
--   stock_drift          on hand differs from the sum of the item's stock movements (the movements are kept)
--   missing_stock_row    movements exist for an item and location with no on-hand row
--   orphan_line_tax      a tax row for a sale line that does not exist (the till's own key allows this)
--   orphan_payment       a payment for a sale that does not exist
--   tax_header_mismatch  the sale's tax total differs from the sum of its line taxes, to the cent
-- Deleted rows are copied into ops_repair_finding.row_copy first. A stock row with no movements at all is left alone.
CREATE PROCEDURE sp_repair_data(IN p_apply TINYINT)
BEGIN
  DECLARE v_run BIGINT;
  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    ROLLBACK;
    RESIGNAL;
  END;

  START TRANSACTION;

  INSERT INTO ops_repair_run (started_at, applied) VALUES (NOW(6), IF(p_apply = 1, 1, 0));
  SET v_run = LAST_INSERT_ID();

  INSERT INTO ops_repair_finding (run_id, check_name, item_id, location_id, found_value, expected_value)
  SELECT v_run, 'stock_drift', q.item_id, q.location_id, q.quantity, m.total
  FROM ospos_item_quantities q
  JOIN (SELECT trans_items, trans_location, SUM(trans_inventory) AS total
          FROM ospos_inventory GROUP BY trans_items, trans_location) AS m
    ON m.trans_items = q.item_id AND m.trans_location = q.location_id
  WHERE q.quantity <> m.total;

  INSERT INTO ops_repair_finding (run_id, check_name, item_id, location_id, expected_value)
  SELECT v_run, 'missing_stock_row', m.trans_items, m.trans_location, m.total
  FROM (SELECT trans_items, trans_location, SUM(trans_inventory) AS total
          FROM ospos_inventory GROUP BY trans_items, trans_location) AS m
  JOIN ospos_items i ON i.item_id = m.trans_items
  LEFT JOIN ospos_item_quantities q ON q.item_id = m.trans_items AND q.location_id = m.trans_location
  WHERE q.item_id IS NULL AND m.total <> 0;

  INSERT INTO ops_repair_finding (run_id, check_name, sale_id, item_id, line, found_value, row_copy)
  SELECT v_run, 'orphan_line_tax', t.sale_id, t.item_id, t.line, t.item_tax_amount,
         JSON_OBJECT('sale_id', t.sale_id, 'item_id', t.item_id, 'line', t.line, 'name', t.name, 'percent', t.percent,
                     'tax_type', t.tax_type, 'rounding_code', t.rounding_code, 'cascade_sequence', t.cascade_sequence,
                     'item_tax_amount', t.item_tax_amount, 'sales_tax_code_id', t.sales_tax_code_id,
                     'jurisdiction_id', t.jurisdiction_id, 'tax_category_id', t.tax_category_id)
  FROM ospos_sales_items_taxes t
  LEFT JOIN ospos_sales_items li ON li.sale_id = t.sale_id AND li.item_id = t.item_id AND li.line = t.line
  WHERE li.sale_id IS NULL;

  INSERT INTO ops_repair_finding (run_id, check_name, sale_id, payment_id, found_value, row_copy)
  SELECT v_run, 'orphan_payment', p.sale_id, p.payment_id, p.payment_amount,
         JSON_OBJECT('payment_id', p.payment_id, 'sale_id', p.sale_id, 'payment_type', p.payment_type,
                     'payment_amount', p.payment_amount, 'cash_refund', p.cash_refund, 'cash_adjustment', p.cash_adjustment,
                     'employee_id', p.employee_id, 'payment_time', p.payment_time, 'reference_code', p.reference_code)
  FROM ospos_sales_payments p
  LEFT JOIN ospos_sales s ON s.sale_id = p.sale_id
  WHERE s.sale_id IS NULL;

  -- Only a sale with a single header row for that tax can be rewritten; with several, it is reported for a person.
  INSERT INTO ops_repair_finding (run_id, check_name, sale_id, tax_name, tax_percent, found_value, expected_value, repairable)
  SELECT v_run, 'tax_header_mismatch', h.sale_id, h.name, h.tax_rate, h.amount, ROUND(l.amount, 2), h.header_rows = 1
  FROM (SELECT sale_id, name, tax_rate, SUM(sale_tax_amount) AS amount, COUNT(*) AS header_rows
          FROM ospos_sales_taxes GROUP BY sale_id, name, tax_rate) AS h
  JOIN (SELECT t.sale_id, t.name, t.percent, SUM(t.item_tax_amount) AS amount
          FROM ospos_sales_items_taxes t
          JOIN ospos_sales_items li ON li.sale_id = t.sale_id AND li.item_id = t.item_id AND li.line = t.line
         GROUP BY t.sale_id, t.name, t.percent) AS l
    ON l.sale_id = h.sale_id AND l.name = h.name AND l.percent = h.tax_rate
  WHERE ROUND(h.amount, 2) <> ROUND(l.amount, 2);

  IF p_apply = 1 THEN
    UPDATE ospos_item_quantities q
    JOIN ops_repair_finding f ON f.item_id = q.item_id AND f.location_id = q.location_id
     SET q.quantity = f.expected_value
    WHERE f.run_id = v_run AND f.check_name = 'stock_drift';

    INSERT INTO ospos_item_quantities (item_id, location_id, quantity)
    SELECT item_id, location_id, expected_value FROM ops_repair_finding
    WHERE run_id = v_run AND check_name = 'missing_stock_row';

    DELETE t FROM ospos_sales_items_taxes t
    JOIN ops_repair_finding f ON f.sale_id = t.sale_id AND f.item_id = t.item_id AND f.line = t.line
    WHERE f.run_id = v_run AND f.check_name = 'orphan_line_tax';

    DELETE p FROM ospos_sales_payments p
    JOIN ops_repair_finding f ON f.payment_id = p.payment_id
    WHERE f.run_id = v_run AND f.check_name = 'orphan_payment';

    UPDATE ospos_sales_taxes h
    JOIN ops_repair_finding f ON f.sale_id = h.sale_id AND f.tax_name = h.name AND f.tax_percent = h.tax_rate
     SET h.sale_tax_amount = f.expected_value
    WHERE f.run_id = v_run AND f.check_name = 'tax_header_mismatch' AND f.repairable = 1;

    UPDATE ops_repair_finding SET repaired = 1 WHERE run_id = v_run AND repairable = 1;
  END IF;

  COMMIT;

  SELECT v_run AS run_id, check_name, COUNT(*) AS found, SUM(repaired) AS repaired
  FROM ops_repair_finding
  WHERE run_id = v_run
  GROUP BY check_name
  ORDER BY check_name;
END$$

DELIMITER ;
