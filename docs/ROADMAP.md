# Roadmap

## Estado Actual

### QA móvil de Cashier y Mensajes

- **UX-019:** Puntos, Sellos y Gift Cards muestran una confirmación flotante
  inferior en Cashier MAUI. Los errores y las instrucciones de canjes
  pendientes siguen visibles en su contexto.
- **UX-020:** El historial y la selección de destinatarios de Mensajes
  personalizados de Admin se apilan con etiquetas en pantallas estrechas.
  La maqueta local con el CSS real se verificó a 320, 360, 390, 430 y 1280 px.
  Pendiente probar la página compilada en Safari móvil.
- **UX-021:** La página MAUI de Android respeta los insets del contenedor
  mediante `new SafeAreaEdges(SafeAreaRegions.Container)`. Pendiente comprobar ambas barras en
  Pixel 7 API 35 y revisar iOS como control.
- **UX-022:** Cashier muestra «Sumar puntos» y «Canjear recompensa» en un
  selector segmentado horizontal que comparte el estilo de «Puntos / Tarjeta
  de regalo». Pendiente la comprobación visual en pantallas estrechas.

### QA final de Admin y STG

- **UX-007 a UX-011:** Canje de Gift Cards según la regla vigente del tenant,
  controles de monto, confirmación con saldo y estados en español. Aviso
  compartido de Admin preparado para navegación mejorada y ventanas móviles.
- **UX-012 a UX-014:** Umbral de recompensa expresado en sellos, valor inicial
  de recompensa final y mejoras en la búsqueda y confirmación de Sellos.
- **STG-001:** Bicep configura el modo QA promocional de la API. Los scripts
  canónicos comprueban el ajuste y el despliegue conserva la configuración.
- **FUNC-001:** [Propuesta de consentimiento promocional](features/targeted-wallet-notifications/production-consent-proposal.md)
  pendiente de aprobación del Product Owner.

### 2026-12-04 — Concurrencia de EF Core en Admin

- **BUG-002:** La traza de STG identificó la lectura del programa en
  `MainLayout`. El layout ahora lee el programa en un scope por operación,
  inicializado con el tenant autenticado. Esto permite que la lectura del
  programa coincida con consultas de la página sin compartir el contexto.
- Admin devuelve HTTP 500 con un mensaje genérico ante errores no controlados
  del prerenderizado. Las rutas inexistentes conservan HTTP 404.
- La regresión cubre las tres rutas de Gift Cards y fuerza una consulta
  activa de EF Core durante el renderizado del layout. Build Release aprobado,
  1.253 pruebas aprobadas y EF Core sin cambios de modelo pendientes. En
  navegador local se comprobaron menú, recarga, carga directa y consulta de
  saldo. Queda pendiente la comprobación sobre STG según el
  [checklist](features/targeted-wallet-notifications/stg-qa-checklist.md#admin-qa-follow-up).

### 2026-12-03 — Seguimiento de QA en STG

- **BUG-001 / UX-004:** Mensajes muestra qué clientes pueden recibir la campaña,
  explica una audiencia vacía y distingue los resultados del procesamiento.
  La segmentación, el consentimiento y las métricas internas se conservan.
- **BUG-002:** Resumen y canje de Gift Cards tienen cobertura HTTP autenticada,
  consulta de una tarjeta emitida y verificación de canje parcial.
- **UX-001 / UX-002 / UX-003:** Se aclaró la unidad de canje, se unificaron
  confirmaciones de éxito y el reinicio del monto no vuelve a mostrar una
  validación roja antes de editar el campo.
- **UX-005 / UX-006:** Se simplificó el detalle de clientes y la vista previa
  de compras usa la misma regla de promos que la acreditación.
- Validación manual pendiente en Demo Puntos y Demo Sellos. Ver
  [checklist STG](features/targeted-wallet-notifications/stg-qa-checklist.md#admin-qa-follow-up).

### 2026-12-01 — .NET 10 LTS: implementado, validacion pendiente

- Estado mas reciente confirmado por developer: TODOS los proyectos backend
  compilan Release y Cashier Android compila Debug. Cambios de migracion subidos
  a feature/dotnet10-upgrade; sin comandos Git del agente. Los bloqueos de build
  narrados abajo son historicos. Tests/runtime pendientes; PR despues de QA STG.
- Fase 2 de STG completada. El perfil externo con secretos DPAPI y credenciales
  reales superó el preflight local. Ver [STAGING_SECRET_INPUT.md](STAGING_SECRET_INPUT.md).
  Wallet Apple/Google reales obligatorios; sin copia PROD ni recursos permanentes
  para preservar credenciales. Aprovisionamiento, carga segura y seed pendientes
  de su primera ejecución en STG.

- Frameworks de servidor, librerias, Tools y Tests migrados a net10.0; Cashier
  conserva su configuracion .NET 10 de Android/iOS/Windows y publicacion.
- EF Core/ASP.NET Core/Microsoft.Extensions actualizados, tooling EF local alineado.
- Sin cambios funcionales, de esquema o migraciones; el agente no ejecuto builds/tests.
- Pendientes: restore, compilacion, pruebas, comparacion del modelo EF, auditoria
  NuGet y regresion manual. No marcar esta fase como validada hasta recibir resultados.
- Developer confirmo restore correcto, conflicto Azure.Identity resuelto, auditoria
  NuGet.org limpia con ImageSharp 3.2.0 y builds Common/Domain/Application correctos.
- Infrastructure fallo por licencia requerida durante build de ImageSharp 3.2.0;
  API/Admin quedaron bloqueados. Se revierte SOLO ImageSharp a 3.1.11 por decision
  explicita; se conservan Azure.Identity 1.17.1 y los demas cambios de migracion.
- Los seis avisos de seguridad regresan intencionalmente, sin supresion. La auditoria
  limpia anterior no aplica al grafo actual. Remediacion separada en TODO.
- Developer confirmo tras rollback builds Release correctos de Common, Domain,
  Application, Infrastructure, API y Tools. Admin fallo RZ1015 en Scan.razor:16.
- Intento @_ fallo RZ1015/CS0103; se corrige la explicacion anterior y se usa la
  propiedad convencional DashboardReadService. No habia referencias a _ fuera de
  la directiva; tipo, registro y lifetime se conservan. Rebuild Admin confirmado.
- BL0008 Login:61/PlatformLogin:52: posible modelo de formulario null tras POST;
  documentado, sin cambios de login ni autenticacion en esta fase.
- Pendientes: auditoria con avisos ImageSharp esperados, pruebas,
  modelo EF y regresiones. Migracion NO validada completamente.
- Detalle y comandos: [NET10_MIGRATION.md](NET10_MIGRATION.md).
- Fase 3 de STG completada como definición Bicep modular y compilada localmente.
  Incluye Linux B1 compartido, API/Admin .NET 10, SQL Basic 5 DTU/2 GB, West US 3,
  Storage y Key Vault dedicados. Ver [STAGING_SETUP.md](STAGING_SETUP.md#phase-3--bicep-definition).
  Quedan pendientes el aprovisionamiento, la carga segura de secretos, las migraciones,
  la publicación y el QA de las integraciones remotas.
- Fase 4 de STG implementada en Tools con `initialize-stg-demo --confirm-stg`.
  Inicializa Demo Puntos y Demo Sellos con Admin y Cashier de forma transaccional
  e idempotente. SuperAdmin conserva su configuración existente. Ejecución y
  validación funcional pendientes en STG. Ver [STAGING_SETUP.md](STAGING_SETUP.md#phase-4--demo-initialization).
- Fase 5 de STG implementada en `scripts/azure`. Incluye creación, despliegue,
  consulta y eliminación protegida, con checkpoint DPAPI y recuperación explícita
  de Key Vault. Sintaxis y comprobaciones offline completadas. Primera ejecución
  en Azure, readiness funcional y QA pendientes. Ver
  [STAGING_SETUP.md](STAGING_SETUP.md#phase-5--stg-lifecycle-scripts).

LoyaltyCloud esta en RC1 / UAT real.

La base activa de produccion/UAT es `LoyaltyCloudFree`.

## DONE

- Apple Wallet firmado y descargable.
- APNs y Device Registration.
- Web Service PassKit `/v1/*`.
- Registro publico tenant-aware `/{tenantSlug}/join`.
- API publica `POST /api/public/{tenantSlug}/join`.
- Admin tenant-aware `/{tenantSlug}/login`.
- Platform Admin `/platform/login` y `/platform/tenants`.
- Multi-tenant foundation sin tenant KBeauty especial.
- Eliminacion del seed productivo de KBeauty.
- Provisioning de tenants desde Platform Admin.
- Tenant Admin por tenant.
- TenantContext en Blazor Interactive Server.
- Guardrail: `/platform/*` sin TenantContext.
- Hard delete tenant desde Platform Admin.
- Sesion Tenant Admin persistente de 168 horas con sliding expiration.
- Dashboard / Analytics.
- Reportes v1 con páginas independientes.
- Reportes avanzados tenant-aware con filtros independientes, KPIs, gráficas y detalle:
  - Clientes en riesgo (`/reports/inactive-customers`).
  - Recompensas más canjeadas (`/reports/top-rewards`).
  - Mejores clientes (`/reports/top-customers`).
  - Frecuencia de visita (`/reports/visit-frequency`).
  - Clientes nuevos y recurrentes (`/reports/returning-customers`).
  - Actividad mensual y tendencias (`/reports/activity-trends`).
  - Distribución actual por nivel (`/reports/level-distribution`).
- Indicadores reutilizables: clientes nuevos/activos, puntos emitidos/canjeados/vencidos, canjes, compras, monto registrado, total de clientes y saldo actual de puntos.
- Customer Detail.
- Customer Detail avanzado para auditoria de puntos.
- Sumar puntos con QR/camara.
- Canjear puntos con QR/camara.
- Canje directo de puntos por descuento en dinero.
- Reward Catalog API y Admin.
- Canjes, historial, confirmacion y cancelacion con restauracion FIFO.
- PointLots, FIFO, PointLotConsumptions y expiracion de puntos.
- Niveles dinamicos por tenant.
- Recalculo de niveles por tenant.
- Campanas de puntos.
- Producto del mes.
- Mensajes personalizados Apple Wallet.
- Mensajes personalizados con notificación corta y detalle largo para Apple Wallet y Google Wallet.
- Motor base de notificaciones.
- Notificaciones visibles Apple Wallet con `changeMessage`.
- LevelChanged, PointsAdded, PointsExpiring, MonthlyProductStarted, BirthdayBenefitStarted, PointCampaignStarted y Custom.
- Prioridad temporal de eventos visibles recientes.
- Scheduler de mantenimiento cada 12 horas.
- Processor de notificaciones cada 12 horas para control de costo Azure SQL Free.
- Quick Help `/quick-help`.
- QR imprimible de registro con QRCoder.
- Guardrail contra el hostname Admin retirado.
- Branding tenant-aware en Admin.
- Logo por tenant para Apple Wallet.
- Tamaño visual del logo de Apple Wallet configurable por tenant.
- Contenido principal configurable de Apple Wallet: nombre del cliente o imagen de portada.
- Fallback grafico neutral de Wallet sin texto `LC`.
- Wallet pass con fondo claro, valores negros y labels en PrimaryColor.
- Colores del pass en Google Wallet / Android usando branding tenant-aware.
- Google Wallet aprobado para produccion.
- Google Wallet Save Link validado en STG.
- Prevencion de clientes duplicados por telefono y recuperacion segura de tarjeta existente cuando nombre/apellido coinciden.
- Gift Cards con entrega por email mediante SMTP provider-neutral, enlace publico seguro y rotacion de token al reenviar.
- Phase 0 de autenticacion Cashier: roles tenant `Admin`/`Cashier`, policies base y Admin portal actual restringido a `Admin`.
- Phase 1 de autenticacion Cashier: login API movil seguro, bearer token de corta vida y autorizacion para operaciones de caja existentes.
- Administracion de Personal para crear Admin/Cashier, resetear password, activar/desactivar usuarios y proteger el ultimo Admin activo.
- Phase 2 de Cashier: UI mobile-first en `/cashier` para buscar cliente por QR/manual, sumar puntos por monto de compra, canjear descuento en dinero/recompensas de catalogo y cerrar sesion.
- Phase 3 de Cashier: canje de Gift Cards desde `/cashier` reutilizando reglas/servicios existentes y aislamiento tenant-aware.
- Cleanup UX de Cashier: selector segmentado con `Puntos` como modo default y `Tarjeta de regalo` como modo secundario.
- Cleanup UX de Gift Cards en Cashier: se elimino `Volver a caja` y `Otra Gift Card` aparece solo despues de resolver o canjear una tarjeta.
- Phase 4A de Cashier Mobile: fundacion .NET MAUI Blazor Hybrid con login real, token en SecureStorage, restauracion de sesion, logout y BaseUrl STG/PROD.
- Phase 4B de Cashier Mobile: scanner QR nativo, busqueda manual por ID del cliente, consulta de cliente y suma de puntos por monto de compra usando la API con bearer auth.

### Estado de Reportes

**Completado**

- Clientes en riesgo, recompensas más canjeadas, mejores clientes, frecuencia de visita, clientes recurrentes/nuevos, actividad mensual y distribución actual por nivel.

**Backend reutilizable disponible**

- Clientes nuevos y activos; puntos emitidos, canjeados y vencidos; cantidad de canjes; compras y monto registrado; total de clientes y saldo actual de puntos.

**Pendiente / evolución futura**

- Exportación CSV/PDF e históricos que requieran snapshots. No se presentan métricas como revenue, LTV o crecimiento sin una fuente suficiente.
## RC1 / UAT

- Crear tenants reales desde Platform Admin.
- Configurar KBeauty como tenant UAT, no como seed.
- Subir logo real de KBeauty desde Platform Admin.
- Validar alta publica, pass Wallet real, puntos, canjes y notificaciones en `LoyaltyCloudFree`.
- Validar deploy API Linux con ZIP creado por `tar -a`.
- Validar deploy Admin Windows con `Compress-Archive`.

## TODO

### Feature separada pendiente: seguridad y licenciamiento de ImageSharp

- Version actual 3.1.11, retenida para minimizar la migracion .NET 10.
- Avisos conocidos: GHSA-gwg2-r3hj-4w44, GHSA-j3p4-wp97-rph4,
  GHSA-j9gm-c75j-xc9q, GHSA-jjfr-hcj7-qf5w, GHSA-v76p-62qx-wwq2,
  GHSA-wmxv-xphr-5c9g. Mantener warnings visibles; no declarar grafo libre de vulnerabilidades.
- 3.2.0 excluye esos rangos, pero introdujo enforcement de licencia en build,
  confirmado por el developer. Revisar licenciamiento legitimo/entitlement,
  obligaciones existentes y configuracion soportada, o evaluar una biblioteca alternativa.
  No eludir controles de licencia ni reemplazar la biblioteca en esta fase.
- Validar Wallet Points/Stamps, branding/logos, QR, PNG/transparencia, dimensiones,
  variantes @2x/@3x, aspect ratio, resize/crop, calidad, check/grayscale de rewards,
  imagenes de passes y generacion/actualizacion de paquetes Apple Wallet.
- Criterios: decision de licencia/biblioteca aprobada, compilacion/auditoria y
  regresiones automatizadas/visuales satisfactorias, sin cambios economicos.

- Stamps: validar integracion/fisica Apple Wallet y uploads Blob antes de release. ProgramType/provisioning, configuracion versionada/ciclo/welcome, motor/API/idempotencia, Cashier Web/MAUI, identidad estable de recompensas, assets/Admin visual y proyeccion Apple productiva estan implementados en feature/stamps-wallet-prototype. Google Wallet Stamps, notificaciones automaticas y reportes siguen pendientes. /stamps separa reglas versionadas de imagenes actuales; Gift Cards sigue independiente. Migraciones aun no aplicadas a STG/PROD.
- Terminar pagos recurrentes
- Dashboard de valor
- Vista de clientes eliminados
- Restaurar cliente
- Hard delete permanente de cliente
- PWA/offline formal para caja
- Cashier Mobile siguientes fases: canjes, Gift Cards, validacion iOS/Android en dispositivo real y publicacion.
- Refresh/revocacion/dispositivos confiables para sesiones de caja

## DEFERRED

- Canales externos masivos: SMS, WhatsApp, mobile push.
- Historial avanzado de entrega de emails, reintentos en background y webhooks de proveedor.
- Plantillas por canal.
- A/B testing.
- Journeys automatizados.
- Exportación de reportes avanzados (CSV/PDF) y análisis históricos que requieran snapshots.
- Inventario/stock de recompensas.
- Sucursales/stores.

## Definiciones de Reportes

- **Visita:** día calendario único en el que un cliente tuvo una transacción de puntos o un canje no cancelado. Varias operaciones del mismo cliente el mismo día cuentan como una visita.
- **Cliente nuevo:** cliente cuya primera actividad registrada ocurrió dentro del periodo analizado.
- **Cliente recurrente:** cliente activo en el periodo cuya primera actividad ocurrió antes de ese periodo.
- **Nuevos vs recurrentes:** se integra en Clientes recurrentes para evitar duplicar análisis.
- **Distribución por nivel:** representa el estado actual; no se presenta histórico porque no existen snapshots de nivel.
- **Monto registrado:** suma de `PurchaseAmount` en transacciones reales de tipo compra; no se presenta como revenue ni LTV.

## Preparación del corte nocturno

- Ejecutar las puertas operativas del [runbook PROD](PRODUCTION_NIGHT_RUNBOOK.md). Incluye el historial SQL real, conciliación de cola, rollback en Linux, smoke del iOS publicado y prueba cerrada Android contra PROD.
- Mantener selección manual y filtros nuevos fuera de producción hasta resolver FUNC-001. Preservar mensajes personalizados existentes y la cola operativa. Confirmar los requisitos de consentimiento aplicables a cada audiencia existente antes del corte.
- Definir la retención de consentimiento antes de permitir el borrado definitivo de negocios con registros de consentimiento. La desactivación ordinaria de clientes conserva el historial.
