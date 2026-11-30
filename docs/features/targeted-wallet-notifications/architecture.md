# Architecture

```mermaid
flowchart LR
  Admin[Admin audience picker] --> API[Signed Admin API]
  API --> Query[Tenant-scoped audience query]
  Query --> Preview[Count and fingerprint]
  API --> Command[Create campaign]
  Command --> Snapshot[Campaign and delivery snapshot in one transaction]
  Snapshot --> Worker[Existing notification worker]
  Worker --> Apple[Apple pass/APNs]
  Worker --> Google[Google loyaltyObject.addMessage]
```

`CustomNotificationAudienceReadService.Targeted.cs` performs database-side filtering and paging. `CreateCustomNotificationCampaignHandler` verifies preview freshness. `CustomCampaignSnapshotWriter` persists the campaign and per-card deliveries together; unique request ID and correlation ID protect duplicate submissions. `LoyaltyNotificationService` rechecks campaign cancellation and card eligibility before processing, plus current consent unless the explicit STG QA mode is effective. `LoyaltyNotificationRepository` claims work conditionally and retries transient provider failures with bounded attempts. A card with both providers has one notification and two deliveries.

`CustomerMarketingConsents` stores current consent and `CustomerMarketingConsentEvents` its audit history. Both are tenant scoped and preserved for future production opt-in/withdrawal. The STG QA mode does not write either table. Campaigns retain targeting JSON and signed operator ID. Provider acceptance is not proof of phone display or reading.
