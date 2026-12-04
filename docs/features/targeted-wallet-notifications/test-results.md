# Local test record

## Admin QA follow-up

The complete suite passed **1,251 of 1,251**, with zero failures and zero
skipped. The six focused regression cases also passed independently. They cover audience feedback,
authenticated Gift Card routes and partial redemption, and purchase estimates
with and without an active campaign. The .NET 10 build completed with zero
errors and 65 existing warnings. EF Core 10.0.15 reported no pending model
changes. The STG HTTP 500s and Wallet delivery remain open for
[manual validation](stg-qa-checklist.md#admin-qa-follow-up).

## .NET 10 staging integration

The follow-up addressed six failures from the first complete integration run
(1,238 passed, 6 failed). The Gift Card navigation assertions now follow the
current menu and authenticated landing rule. The SVG test decodes the QR
payload from an axis-aligned raster. The branded PNG centers the logo without
changing its proportions. The Google Wallet test scopes idempotency to the
registered customer, including registrations without a phone. The STG birthday
test freezes a UTC instant whose date differs from the tenant's local date and
checks both inclusion and exclusion.

The focused selection passed **49/49**. The complete suite passed
**1,245 of 1,245** with zero failures and zero skipped. The additional test
comes from separating the mass-audience and birthday cases. The .NET 10 solution
built with zero errors, and EF Core 10.0.15 reported no pending model changes.
Test providers and disposable local databases were used for validation.

## Original feature-branch validation

The final focused targeted, birthday, Google campaign, migration and STG consent-mode selection passed **38/38**. The tenant provisioning, isolation and Stamp context regression selection passed **103/103**. These tests use fake providers and do not notify real devices. The STG mode tests cover explicit enablement, default-off and Production/Development denial, historical consent remaining unchanged, selected and unselected cards, tenant isolation, mass sends, birthdays and rejection of a crafted public Join opt-in request. The earlier focused audience, birthday, Join, Google campaign and tenant-level selection passed **45/45** before the STG mode adjustment.

The final full suite completed with **1,166 passed, 31 failed, 0 skipped (1,197 total)**. The exact base `c4a4017` completed with **1,126 passed, 36 failed, 0 skipped (1,162 total)** using the same local SDK and infrastructure. The base test project needed the same test-only `ApnServiceTests` options-registration compile fix as the feature. Comparing `TestResults/staging-mvp-final2.trx` with the base TRX by exact test name confirmed **all 31 feature failures also fail on the base**, with zero feature-only failures. Five base failures pass on the feature. See [the individual classification](test-failure-comparison.md).

During stabilization, one new UI label collided with an existing routing assertion, and a scheduler fixture lacked the consent then required for its synthetic custom message. The label was clarified and the fixture given explicit consent; both original assertions passed **3/3** together with the disposable LocalDB migration test. The final build has **0 errors and 8 existing dependency advisory warnings**; test rebuilds also report 3 existing xUnit analyzer warnings in the APN test. Migration from the prior schema passed locally, and `dotnet ef migrations script --idempotent --no-build` produced an idempotent SQL script for review without touching a remote database.
