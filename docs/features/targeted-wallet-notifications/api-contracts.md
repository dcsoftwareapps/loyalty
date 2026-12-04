# API contracts

Targeted `/api/custom-notification-campaigns` routes use the signed Admin API contract and require tenant Admin access. No caller-supplied tenant ID is accepted.

- `POST /recipients/search`: `{ targeting, page, pageSize }`; pages have at most 100 rows. Returns real `marketingOptedIn` plus `consentBypassedForStaging` so Admin does not mislabel consent.
- `POST /preview`: selected or filtered audience, criteria and sample size. Returns eligible/excluded customers, Apple/Google card counts, fingerprint, warnings and `consentBypassedForStaging`. The latter is true only when the API is in explicit STG QA mode.
- `POST /`: campaign fields plus `targeting`, `expectedRecipients`, `expectedAudienceHash` and `requestId`. A targeted create must match a fresh preview and have at least one eligible card. Request IDs are unique per tenant.
- `GET /` and `GET /{id}`: include criteria, creator, optional audience summary and provider delivery summary. Older campaigns have null audience summary. Accepted requests are not device delivery/read metrics.
- `POST /api/public/{tenantSlug}/join`: original enrollment/recovery behavior. The optional legacy `marketingConsentOptIn` field is accepted only when false; true returns a clear 400 and never grants consent. There is no public withdrawal route in this MVP.
- `POST /api/notifications`: external callers may create only `Custom`; operational notifications originate from internal business flows. Consent applies unless the explicit STG QA mode is effective.
