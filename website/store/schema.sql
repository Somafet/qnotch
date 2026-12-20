-- One row per pack in a paid Paddle transaction. Apply with:
-- npx wrangler d1 execute qnotch-store --remote --file schema.sql
CREATE TABLE IF NOT EXISTS orders (
  txn TEXT NOT NULL,               -- Paddle transaction ID, txn_…
  item TEXT NOT NULL,              -- qnotch_item from the price's custom data, a key of ITEMS in worker.js
  token TEXT NOT NULL UNIQUE,      -- the private part of the download link
  customer_id TEXT,                -- Paddle customer ID, ctm_…
  email TEXT,                      -- where the link was sent
  created_at TEXT NOT NULL,
  emailed_at TEXT,
  refunded_at TEXT,                -- set by an approved refund or chargeback: the link stops working
  downloads INTEGER NOT NULL DEFAULT 0,
  last_download_at TEXT,
  PRIMARY KEY (txn, item)
);

CREATE INDEX IF NOT EXISTS orders_email ON orders (email);
