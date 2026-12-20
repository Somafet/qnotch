# Theme pack delivery

A Cloudflare Worker on `qnot.ch/store/*` that hands out theme packs bought through Paddle, the merchant of record. Paddle takes the payment; this Worker gives the buyer the file.

1. Checkout on qnot.ch ends at `/thanks/#txn_…` (`src/pages/thanks.astro`).
2. Paddle sends `transaction.completed` to `POST /store/paddle`. The Worker checks the signature, finds the packs by the `qnotch_item` in each price's custom data (`ITEMS` in `worker.js`), and stores one order per pack with a random download token in D1. It looks up the buyer's email with the Paddle API and sends the links through Resend from hello@qnot.ch.
3. The thank-you page asks `GET /store/order?txn=…` every few seconds until the order exists, then shows the download button. It shows the link for one day; after that the link is only in the email.
4. `GET /store/d/<token>` streams the pack from the private R2 bucket and counts the download. An approved refund or chargeback (`adjustment.created` / `adjustment.updated`) turns the link off with 410; a reversed chargeback turns it on again.

Every webhook step is safe to repeat. A failure answers 500, so Paddle delivers the event again, and Resend's idempotency key keeps a retry from emailing twice. A Paddle event for any other product is acknowledged and ignored.

The link only keeps the file off the open web. The pack itself is not copy protected.

## Resources

| What | Name | Binding |
| --- | --- | --- |
| Worker | `qnotch-store`, route `qnot.ch/store/*` | |
| D1 database | `qnotch-store` (`schema.sql`) | `DB` |
| R2 bucket, private | `qnotch-packs` | `PACKS` |
| Paddle notification destination | `https://qnot.ch/store/paddle`: `transaction.completed`, `adjustment.created`, `adjustment.updated` | |
| Resend domain | qnot.ch, eu-west-1 | |

Secrets, set with `npx wrangler secret put <NAME>` and never written anywhere else:

| Secret | What |
| --- | --- |
| `PADDLE_WEBHOOK_SECRET` | The notification destination's secret key |
| `PADDLE_API_KEY` | A live Paddle API key with customer read access |
| `RESEND_API_KEY` | A Resend key with sending access to qnot.ch only |

## Deploy and change

```bash
cd website/store
npx wrangler deploy                      # CLOUDFLARE_ACCOUNT_ID in the environment
npx wrangler d1 execute qnotch-store --remote --file schema.sql
npx wrangler r2 object put qnotch-packs/theme-pack-1.qnotchpack --remote --file <pack> --content-type application/octet-stream
```

To sell a new pack, add a price in Paddle with `{"qnotch_item": "<id>"}` in its custom data, add the same id to `ITEMS` with its R2 file name, upload the file, and deploy. Replacing a pack's file in R2 updates it for everyone who already bought it.

`tests/repository/website-store.test.mjs` runs the Worker against an in-memory store, R2 and fake Paddle and Resend APIs: `npm test` from the repository root.
