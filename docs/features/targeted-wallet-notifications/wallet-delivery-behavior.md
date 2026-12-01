# Wallet delivery

Apple uses the existing per-card pass update and registered-device APNs processor. During processing, the selected card's pass may read its own custom message before APNs has completed; this avoids a fetch race after the push. Other cards cannot read it. A failed or cancelled message is no longer visible on a later pass fetch. Google uses `loyaltyObject.addMessage` with `TEXT_AND_NOTIFY` on each eligible object's ID; no class-wide message or new class is created. Multiple Apple devices remain one card delivery with device counters. Successful provider calls mean accepted requests, not confirmed display or reading.

Google HTTP 429 and 5xx are transient; `Retry-After` is stored on the delivery. The worker claims pending work conditionally, retries transient failures with bounded backoff and does not resend a successful provider delivery when another provider needs retry. A promotional Google card is limited to one accepted custom message in 24 hours. This is a local application guard; simultaneous campaigns for the same card can still race, so campaigns should be sent sequentially until a provider-wide reservation exists. Provider quotas remain external.

Gift Card Wallet and Points/Stamps financial operations are outside this feature. Their existing rendering and transactions are not modified.
