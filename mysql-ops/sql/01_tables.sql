-- Tables this layer adds next to the OSPOS schema. Every name starts ops_ so nothing of the till's is altered.

CREATE TABLE ops_price_audit (
  audit_id BIGINT NOT NULL AUTO_INCREMENT,
  item_id INT NOT NULL,
  old_cost_price DECIMAL(15,2) NOT NULL,
  new_cost_price DECIMAL(15,2) NOT NULL,
  old_unit_price DECIMAL(15,2) NOT NULL,
  new_unit_price DECIMAL(15,2) NOT NULL,
  changed_by VARCHAR(288) NOT NULL,
  changed_at DATETIME(6) NOT NULL,
  PRIMARY KEY (audit_id),
  KEY ops_price_audit_item (item_id, changed_at)
) ENGINE=InnoDB;

CREATE TABLE ops_daily_close (
  close_day DATE NOT NULL,
  sales_count INT NOT NULL,
  line_count INT NOT NULL,
  net_revenue DECIMAL(15,2) NOT NULL,
  cost DECIMAL(15,2) NOT NULL,
  margin DECIMAL(15,2) AS (net_revenue - cost) STORED,
  tax DECIMAL(15,2) NOT NULL,
  closed_at DATETIME NOT NULL,
  PRIMARY KEY (close_day)
) ENGINE=InnoDB;

CREATE TABLE ops_daily_close_payments (
  close_day DATE NOT NULL,
  payment_type VARCHAR(40) NOT NULL,
  payments INT NOT NULL,
  amount DECIMAL(15,2) NOT NULL,
  PRIMARY KEY (close_day, payment_type),
  CONSTRAINT ops_daily_close_payments_day FOREIGN KEY (close_day) REFERENCES ops_daily_close (close_day) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE ops_repair_run (
  run_id BIGINT NOT NULL AUTO_INCREMENT,
  started_at DATETIME(6) NOT NULL,
  applied TINYINT NOT NULL,
  PRIMARY KEY (run_id)
) ENGINE=InnoDB;

-- One row per problem found. row_copy keeps the whole row before it is deleted, so a repair can be undone by hand.
CREATE TABLE ops_repair_finding (
  finding_id BIGINT NOT NULL AUTO_INCREMENT,
  run_id BIGINT NOT NULL,
  check_name VARCHAR(40) NOT NULL,
  sale_id INT NULL,
  item_id INT NULL,
  line INT NULL,
  location_id INT NULL,
  payment_id INT NULL,
  tax_name VARCHAR(255) NULL,
  tax_percent DECIMAL(15,4) NULL,
  found_value DECIMAL(15,4) NULL,
  expected_value DECIMAL(15,4) NULL,
  row_copy JSON NULL,
  repairable TINYINT NOT NULL DEFAULT 1,
  repaired TINYINT NOT NULL DEFAULT 0,
  PRIMARY KEY (finding_id),
  KEY ops_repair_finding_run (run_id, check_name),
  CONSTRAINT ops_repair_finding_run_fk FOREIGN KEY (run_id) REFERENCES ops_repair_run (run_id)
) ENGINE=InnoDB;
