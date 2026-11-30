# Targeted Wallet notifications: STG MVP

Admin supports mass, selected-customer and filtered-customer campaigns with paging, a fresh audience preview, confirmation, an immutable per-card delivery snapshot and campaign history. Filters include birthdays, points, levels, stamps, rewards and inactivity. Apple APNs and Google Wallet calls are per eligible card/object. Tenant and recipient validation remain mandatory.

For controlled STG QA only, the API can include active test cards without recorded promotional consent when **both** `ASPNETCORE_ENVIRONMENT=Staging` and `TargetedNotifications__AllowUnconsentedRecipientsInStaging=true`. The default is false. A production process ignores the flag even if it is set true. The API returns the effective mode so Admin labels eligible QA cards and shows a warning in the preview. This mode does not create, change or infer consent records. Existing consent tables and audit history remain in the migration.

Public Join has its original card enrollment and recovery flow. The experimental consent checkbox and public withdrawal endpoint were removed; Join rejects an explicit `marketingConsentOptIn=true` request. Before production marketing campaigns are enabled, implement a verifiable customer opt-in and withdrawal experience and leave the STG bypass off. Operational Wallet updates remain independent of promotional consent.

The disposable LocalDB migration test and idempotent script generation passed. Apply `AddTargetedWalletNotifications` to STG through the normal deployment process before starting API, worker and Admin at the same revision. No remote migration or deployment was performed in this task. See [limitations](known-limitations.md), [validation](test-results.md) and [QA checklist](stg-qa-checklist.md).
