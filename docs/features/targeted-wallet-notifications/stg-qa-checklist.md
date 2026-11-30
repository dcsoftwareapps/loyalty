# STG QA checklist

## Setup

1. Back up the STG database. Apply `AddTargetedWalletNotifications` via the normal migration process, then deploy API, worker and Admin from this PR revision. Do not migrate production.
2. On the **API/worker only**, set `ASPNETCORE_ENVIRONMENT=Staging` and `TargetedNotifications__AllowUnconsentedRecipientsInStaging=true`. Restart and verify Admin preview explicitly says "Modo QA de STG". The flag is absent/false by default; do not enable it in production.
3. Use only an authorized test tenant and test cards. Prepare two iPhones (A1, A2), two Android phones (G1, G2), and a dual-provider card if available. Prepare a second tenant for isolation. Never broadcast to real customers.

## Send and check

4. Search A1, select only A1 and send. Check its iPhone. Check A2, G1, G2 and the other tenant as negative controls: none should show that targeted message, including after a pass refresh.
5. Select A1 and G1 across pages, preview the two recipients and send. Verify one Apple and one Google provider attempt and no message on A2/G2. Repeat with a dual-provider test card where available.
6. Choose the test tenant's **Todos los clientes** audience, preview its count and send sequentially. Confirm both provider types receive only the test broadcast. Do not run concurrent Google campaigns within 24 hours.
7. Filter by birthdays today, week, month and day/month range; include customers inside and outside the period. Check Feb 29 behavior in nonleap and leap years. Then test points, levels, stamps, available rewards and inactivity, both alone and combined. Verify preview counts match the intended cards before confirming.
8. Try an empty selection and an invalid/foreign tenant customer ID. Neither may send or silently expand to a broadcast. Double click confirmation; only one campaign should persist.
9. Open history: inspect audience exclusions, Apple/Google cards, accepted provider requests, pending/failed deliveries and reasons. Accepted does not mean displayed on a phone.
10. Check normal Points, Stamps, Gift Cards and operational Wallet updates. Record redacted card IDs, screenshots and timestamps of selected and negative-control cards. Stop QA on any cross-tenant or unselected delivery.

## Before production

Remove the STG flag and build a verified customer opt-in/withdrawal flow. Revalidate the production consent gate and Google frequency behavior before a production rollout.
