-- Closes yesterday every night at 00:10 in the time zone of the session that created the event (UTC here).
-- MySQL 8 runs the event scheduler by default. A night the server is down is not caught up: call
-- sp_daily_close for that day by hand.

CREATE EVENT ev_daily_close
ON SCHEDULE EVERY 1 DAY STARTS (CURRENT_DATE + INTERVAL 1 DAY + INTERVAL 10 MINUTE)
ON COMPLETION PRESERVE
DO CALL sp_daily_close(CURRENT_DATE - INTERVAL 1 DAY);
