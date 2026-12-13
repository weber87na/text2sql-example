-- =======================
-- 資料表說明（Dynamic 探索時會讀進 prompt）
-- =======================

COMMENT ON TABLE employees IS
'公司員工，包含個人資料、職稱、薪資與在職狀態';

COMMENT ON TABLE projects IS
'各部門負責的專案，包含預算與生命週期資訊';

COMMENT ON TABLE orders IS
'客戶採購訂單，包含總金額與訂單狀態';

-- =======================
-- 欄位說明
-- =======================

COMMENT ON COLUMN employees.status IS
'員工在職狀態。可能的值：ACTIVE（在職）、EXITED（已離職）';

COMMENT ON COLUMN employees.salary IS
'員工月薪（當地貨幣）';

COMMENT ON COLUMN projects.budget IS
'專案核准的總預算';

COMMENT ON COLUMN orders.total_amount IS
'訂單總金額';

COMMENT ON COLUMN invoices.status IS
'發票付款狀態，例如 PAID（已付）、UNPAID（未付）或 OVERDUE（逾期）';
