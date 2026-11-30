# Known limitations and production gates

- **STG only:** disabling the consent gate is permitted exclusively for authorized synthetic tenants/cards. The API requires environment `Staging` plus `TargetedNotifications:AllowUnconsentedRecipientsInStaging=true`; the default and all other environments require recorded opt-in. Remove the flag before any production promotion.
- **Before production:** a verified customer-controlled opt-in and withdrawal flow is required. Name and phone alone do not prove phone ownership. Public Join currently presents no promotional consent UI, rejects attempted opt-in, and exposes no withdrawal endpoint. Existing consent rows and audit events are preserved, without automatic grants.
- Provider acceptance proves only that APNs or Google Wallet API accepted a request. It does not prove installation, display or reading.
- Gift Cards are excluded from customer-targeted campaigns. A Points available-reward filter is not exposed because there is no trustworthy persisted value. Filtered campaigns are capped at 10,000 cards, manual selection at 500 and search pages at 100.
- The Google per-card 24-hour guard can race between simultaneous campaigns. Send STG campaigns sequentially and observe provider limits; distributed reservations are deferred.
- A lost Google response could leave acceptance uncertain despite a deterministic message ID. Test retries on devices before production.
- Targeted campaigns are send-now only. Legacy mass scheduling is unchanged. No automatic birthday campaign or persistent segment is implemented.
- New targeted campaigns retain audience exclusions and provider request/failure counts. Old campaigns have no invented audience summary. Exclusions and provider delivery failures are different events.
- Automated tests use fake providers. STG device checks and realistic volume measurements remain necessary.
