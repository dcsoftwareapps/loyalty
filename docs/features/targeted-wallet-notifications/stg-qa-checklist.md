# STG QA checklist

## Setup

1. Back up the STG database. Apply `AddTargetedWalletNotifications` via the normal migration process, then deploy API, worker and Admin from this PR revision. Do not migrate production.
2. **STG-001:** Verify that the canonical `Get-StagingStatus.ps1` reports the promotional QA setting enabled. Bicep configures it on the API/worker only. Run a preview with an authorized synthetic Apple Wallet card and confirm it displays «Modo de QA en STG». Do not enable the setting in Production.
3. Use only an authorized test tenant and test cards. Prepare two iPhones (A1, A2), two Android phones (G1, G2), and a dual-provider card if available. Prepare a second tenant for isolation. Never broadcast to real customers.

## Send and check

4. Search A1, select only A1 and send. Check its iPhone. Check A2, G1, G2 and the other tenant as negative controls: none should show that targeted message, including after a pass refresh.
5. Select A1 and G1 across pages, preview the two recipients and send. Verify one Apple and one Google provider attempt and no message on A2/G2. Repeat with a dual-provider test card where available.
6. Choose the test tenant's **Todos los clientes** audience, preview its count and send sequentially. Confirm both provider types receive only the test broadcast. Do not run concurrent Google campaigns within 24 hours.
7. Filter by birthdays today, week, month and day/month range; include customers inside and outside the period. Check Feb 29 behavior in nonleap and leap years. Then test points, levels, stamps, available rewards and inactivity, both alone and combined. Verify preview counts match the intended cards before confirming.
8. Try an empty selection and an invalid/foreign tenant customer ID. Neither may send or silently expand to a broadcast. Double click confirmation; only one campaign should persist.
9. Open history and inspect eligible cards, accepted provider requests and pending or failed deliveries. Compare exclusions in server diagnostics when needed. Confirm display separately on the device.
10. Check normal Points, Stamps, Gift Cards and operational Wallet updates. Record redacted card IDs, screenshots and timestamps of selected and negative-control cards. Stop QA on any cross-tenant or unselected delivery.

## Before enabling targeted campaigns in production

Remove the STG flag and build a verified customer opt-in/withdrawal flow. Revalidate the production consent gate and Google frequency behavior before a production rollout.

## Admin QA follow-up

- **UX-022:** En Cashier Android, carga un cliente de Puntos y alterna entre
  «Sumar puntos» y «Canjear recompensa». En una pantalla estrecha y con texto
  ampliado, verifica que ambas etiquetas sigan legibles, que solo una se
  muestre seleccionada y que el acento principal distinga «Agregar puntos»
  y «Elegir». Comprueba que un canje pendiente mantiene sus bloqueos.

- **UX-019:** En Cashier Android, desplázate hasta la acción y completa un
  caso de Puntos, Sellos y Gift Cards. Comprueba que el aviso queda visible
  abajo sin mover el contenido, desaparece y no se acumula con otro. Fuerza
  una validación y un error para comprobar que siguen junto a su flujo.
- **UX-020:** En Mensajes personalizados, revisa a 320, 360, 390 y 430 px
  el encabezado, filtros, selección de clientes, historial, métricas y
  acciones. Abre el detalle de proveedores. Comprueba que la página no se
  desplaza horizontalmente y que la tabla sigue en columnas en escritorio.
- **UX-021:** En Pixel 7 API 35, revisa «Puntos» y «Salir» bajo la barra de
  estado. Repite con gestos y con tres botones, en vertical y horizontal, y
  con teclado visible. Comprueba el contraste de ambas barras y la
  separación inferior del aviso. Compara el layout en iOS.

- **UX-007 a UX-010:** Test one card with partial redemption disabled in the
  tenant settings. Enable it for a second test. Verify the amount and button state before
  submitting, try a rapid double click, then compare the confirmation, balance
  and history. Check Spanish statuses in the list, detail and lookup.
- **UX-008 / UX-011:** On desktop and mobile, scroll before saving Gift Card
  settings and stamp rules. Verify the success notice, manual close and
  automatic dismissal. Force a validation error and check that feedback stays
  beside the form without a success notice.
- **UX-012 a UX-014:** Add the final reward to a five-stamp program and check
  that it starts at five. Type a customer ID without blurring. Confirm the
  Lookup button changes immediately. Redeem a test reward and check button
  separation and duplicate protection.

- **BUG-001 / UX-004:** Preview an audience with zero eligible recipients and
  verify the explanation next to the send button. Send and schedule a message
  with eligible test cards. Double-click confirm and verify a single history
  entry. Verify device delivery separately and check that excluded Wallet
  counts are absent from the owner UI.
- **BUG-002:** With Gift Cards enabled, open `/giftcards`, `/giftcards/cards`
  and `/giftcards/redeem` in Demo Puntos. Use the sidebar to switch between
  the three routes, refresh each, and open each URL directly in a new tab.
  Verify the summary, card list and code/QR lookup. Redeem part of an issued
  test card and compare its balance, movement and Wallet pass.
- Repeat with a second test tenant that has a different set of cards.
  Verify each tenant sees only its own list, balances and lookup results.
  Open and refresh **Mensajes personalizados** and check the audience and
  campaign history. Verify Gift Cards stays unavailable for a tenant with
  the feature disabled. Leave STG email settings as configured.
- Check Admin logs for EF Core concurrency exceptions and exception-handler
  404s during the test window. For a failure, record the route, UTC time,
  navigation method and original Admin stack trace.
- **UX-001 / UX-003:** Verify the point conversion label and redeem 20 out of
  60 points at 10 points per peso. Confirm the resulting 40-point balance,
  the toast, and that validation resumes only after editing the amount.
- **UX-002:** On a narrow and a desktop viewport, scroll before saving and
  verify the toast stays visible, closes manually and disappears after five
  seconds. Check points, rewards, levels, messages, stamps and Gift Cards.
- **UX-005:** Open customer detail in both programs. Check birthday editing,
  message labels, point progress and the absence of audit data in the UI.
- **UX-006:** Preview and confirm a normal purchase and one during a double
  points campaign. Compare the estimate with the recorded movement. Cashier
  mobile has no pre-purchase estimate, so verify its confirmed totals.
