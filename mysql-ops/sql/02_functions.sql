-- Stored functions. fn_line_total follows the rule OSPOS 3.3.9 itself applies (Sale_lib::get_item_discount):
-- discount_type 0 is a percent off the line, 1 a fixed amount off each unit; the discount is rounded to the cent.

DELIMITER $$

CREATE FUNCTION fn_line_total(p_qty DECIMAL(15,3), p_price DECIMAL(15,2), p_discount DECIMAL(15,2), p_discount_type TINYINT)
RETURNS DECIMAL(15,2)
DETERMINISTIC NO SQL
RETURN ROUND(p_qty * p_price - ROUND(p_qty * IF(p_discount_type = 0, p_price * p_discount / 100, p_discount), 2), 2)$$

CREATE FUNCTION fn_sale_total(p_sale_id INT)
RETURNS DECIMAL(15,2)
READS SQL DATA
RETURN (
  SELECT COALESCE(SUM(fn_line_total(quantity_purchased, item_unit_price, discount, discount_type)), 0)
  FROM ospos_sales_items
  WHERE sale_id = p_sale_id
)$$

CREATE FUNCTION fn_stock_on_hand(p_item_id INT, p_location_id INT)
RETURNS DECIMAL(15,3)
READS SQL DATA
RETURN COALESCE((SELECT quantity FROM ospos_item_quantities WHERE item_id = p_item_id AND location_id = p_location_id), 0)$$

DELIMITER ;
