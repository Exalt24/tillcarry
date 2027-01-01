-- The till indexes sale_time alone. Reports here ask for completed sales in a date range, so status leads and the
-- range follows; sale_type is added and InnoDB appends sale_id, so the sales side is answered from the index.

CREATE INDEX ops_sales_status_time ON ospos_sales (sale_status, sale_time, sale_type);
