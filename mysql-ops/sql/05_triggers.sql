-- Price change audit, and stock movement when a sale is rung up, changed, voided, completed or cancelled.
-- Stock moves only for completed sales (sale_status 0) of items that carry stock (stock_type 0). A return has a
-- negative quantity, so it puts stock back through the same path.

DELIMITER $$

CREATE TRIGGER trg_items_price_audit AFTER UPDATE ON ospos_items
FOR EACH ROW
BEGIN
  IF NOT (OLD.cost_price <=> NEW.cost_price AND OLD.unit_price <=> NEW.unit_price) THEN
    INSERT INTO ops_price_audit (item_id, old_cost_price, new_cost_price, old_unit_price, new_unit_price, changed_by, changed_at)
    VALUES (NEW.item_id, OLD.cost_price, NEW.cost_price, OLD.unit_price, NEW.unit_price, COALESCE(@app_user, USER()), NOW(6));
  END IF;
END$$

CREATE PROCEDURE sp_move_stock(IN p_sale_id INT, IN p_item_id INT, IN p_location_id INT, IN p_delta DECIMAL(15,3), IN p_employee_id INT)
BEGIN
  IF p_delta <> 0 AND EXISTS (SELECT 1 FROM ospos_items WHERE item_id = p_item_id AND stock_type = 0) THEN
    INSERT INTO ospos_item_quantities (item_id, location_id, quantity)
    VALUES (p_item_id, p_location_id, p_delta)
    ON DUPLICATE KEY UPDATE quantity = quantity + p_delta;

    INSERT INTO ospos_inventory (trans_items, trans_user, trans_date, trans_comment, trans_location, trans_inventory)
    VALUES (p_item_id, p_employee_id, NOW(), CONCAT('POS ', p_sale_id), p_location_id, p_delta);
  END IF;
END$$

CREATE TRIGGER trg_sales_items_insert AFTER INSERT ON ospos_sales_items
FOR EACH ROW
BEGIN
  DECLARE v_status INT;
  DECLARE v_employee INT;
  SELECT sale_status, employee_id INTO v_status, v_employee FROM ospos_sales WHERE sale_id = NEW.sale_id;
  IF v_status = 0 THEN
    CALL sp_move_stock(NEW.sale_id, NEW.item_id, NEW.item_location, -NEW.quantity_purchased, v_employee);
  END IF;
END$$

CREATE TRIGGER trg_sales_items_delete AFTER DELETE ON ospos_sales_items
FOR EACH ROW
BEGIN
  DECLARE v_status INT;
  DECLARE v_employee INT;
  SELECT sale_status, employee_id INTO v_status, v_employee FROM ospos_sales WHERE sale_id = OLD.sale_id;
  IF v_status = 0 THEN
    CALL sp_move_stock(OLD.sale_id, OLD.item_id, OLD.item_location, OLD.quantity_purchased, v_employee);
  END IF;
END$$

CREATE TRIGGER trg_sales_items_update AFTER UPDATE ON ospos_sales_items
FOR EACH ROW
BEGIN
  DECLARE v_status INT;
  DECLARE v_employee INT;
  IF OLD.sale_id <> NEW.sale_id OR OLD.item_id <> NEW.item_id OR OLD.item_location <> NEW.item_location
     OR OLD.quantity_purchased <> NEW.quantity_purchased THEN
    SELECT sale_status, employee_id INTO v_status, v_employee FROM ospos_sales WHERE sale_id = OLD.sale_id;
    IF v_status = 0 THEN
      CALL sp_move_stock(OLD.sale_id, OLD.item_id, OLD.item_location, OLD.quantity_purchased, v_employee);
    END IF;
    SELECT sale_status, employee_id INTO v_status, v_employee FROM ospos_sales WHERE sale_id = NEW.sale_id;
    IF v_status = 0 THEN
      CALL sp_move_stock(NEW.sale_id, NEW.item_id, NEW.item_location, -NEW.quantity_purchased, v_employee);
    END IF;
  END IF;
END$$

-- Completing a suspended sale takes the stock; cancelling or suspending a completed one puts it back.
CREATE TRIGGER trg_sales_status AFTER UPDATE ON ospos_sales
FOR EACH ROW
BEGIN
  DECLARE v_sign INT;
  IF (OLD.sale_status = 0) <> (NEW.sale_status = 0) THEN
    SET v_sign = IF(NEW.sale_status = 0, -1, 1);

    INSERT INTO ospos_inventory (trans_items, trans_user, trans_date, trans_comment, trans_location, trans_inventory)
    SELECT li.item_id, NEW.employee_id, NOW(), CONCAT('POS ', NEW.sale_id), li.item_location, v_sign * li.quantity_purchased
    FROM ospos_sales_items li
    JOIN ospos_items i ON i.item_id = li.item_id
    WHERE li.sale_id = NEW.sale_id AND i.stock_type = 0 AND li.quantity_purchased <> 0;

    INSERT INTO ospos_item_quantities (item_id, location_id, quantity)
    SELECT * FROM (
      SELECT li.item_id, li.item_location, v_sign * SUM(li.quantity_purchased) AS delta
      FROM ospos_sales_items li
      JOIN ospos_items i ON i.item_id = li.item_id
      WHERE li.sale_id = NEW.sale_id AND i.stock_type = 0
      GROUP BY li.item_id, li.item_location
    ) AS d
    ON DUPLICATE KEY UPDATE ospos_item_quantities.quantity = ospos_item_quantities.quantity + d.delta;
  END IF;
END$$

DELIMITER ;
