# Security and privacy

Signed Admin API requests bind method, path, timestamp, tenant, operator and body. Targeted endpoints require an active tenant Admin. Queries verify selected IDs belong to the current tenant; empty or invalid selections never become mass campaigns. Snapshot recipients are frozen, claimed conditionally and retried without expanding the audience.

Consent records and audit events are retained but public Join does not grant or revoke them in this MVP. The Join API rejects `marketingConsentOptIn=true`. Outside the explicit STG QA mode, absent or withdrawn consent excludes a card at preview, creation and provider attempt. The generic notification endpoint accepts only `Custom`, preventing operational-type spoofing.

The STG exception requires `ASPNETCORE_ENVIRONMENT=Staging` and `TargetedNotifications__AllowUnconsentedRecipientsInStaging=true` on the API/worker process. Its default is false. Setting the flag in Production or Development does not enable it. Admin displays the effective mode returned by the API. Do not set the flag in production, and do not use real customers while it is enabled.

No real provider calls occur in automated tests. Provider acceptance is not proof of phone display. Keep credentials outside the repository. Customer verification, opt-in and withdrawal must be implemented before production promotional sending.
