# FUNC-001 — Consentimiento promocional en producción

Propuesta para aprobación del Product Owner. Las campañas promocionales deben
seguir exigiendo opt-in vigente. Los avisos operativos de Wallet quedan fuera
de ese permiso. Un alta, una tarjeta instalada o un teléfono informado no
constituyen evidencia de consentimiento.

## Experiencia del cliente

- **Alta nueva.** Ofrecer una opción desmarcada para recibir promociones en
  Wallet, con texto y política versionados. Permitir completar el alta y
  descargar el pase sin aceptar. Si el cliente acepta, confirmar la elección
  desde una sesión de registro de uso único vinculada al cliente y tenant.
- **Cliente existente.** Ofrecer un enlace «Preferencias de mensajes» en el
  portal del miembro y en los pases compatibles. Verificar posesión mediante un
  enlace de uso único a un canal previamente verificado o una sesión de miembro
  autenticada. Ofrecer un proceso equivalente para clientes sin teléfono.
  Nombre, serial, QR visible y número capturado por sí solos no autentican al
  titular.
- **Retiro.** Usar el mismo centro de preferencias. Confirmar el cambio de
  inmediato, registrar el retiro y mantener disponibles el pase y los avisos
  operativos. Los mensajes ya aceptados por Apple o Google podrían entregarse
  después del retiro.

## Cambios técnicos y operativos

- **Join y API.** Mantener el rechazo de `marketingConsentOptIn=true` del
  alta pública hasta incorporar verificación. Crear operaciones explícitas
  de consulta, aceptación y retiro derivando tenant y cliente de la sesión
  verificada. Usar expiración, uso único, límites de solicitudes y protección
  contra reenvíos. Nunca aceptar un ID de cliente o tenant suministrado por el
  navegador como prueba de identidad.
- **Auditoría.** Reutilizar `IMarketingConsentWriter`, la fila vigente y
  `CustomerMarketingConsentEvents`. Guardar ambos de forma atómica y validar
  escritura concurrente y reintentos. Registrar fuente, fecha, versión y
  evidencia de verificación con los datos mínimos necesarios.
- **Admin.** Mostrar estado y fecha en el detalle autorizado, con historial
  disponible para soporte. Permitir enviar un enlace de preferencias si hay
  un canal verificado. El operador no debe poder conceder permiso por el
  cliente. Mantener el resumen actual de elegibilidad.
- **Wallet y worker.** Enlazar a preferencias desde ambos proveedores cuando
  el tipo de pase lo permita. El enlace inicia verificación sin contener un
  secreto reutilizable. Revalidar permiso antes del intento al proveedor y al
  reintentar campañas programadas. Probar retiro entre vista previa, creación
  y envío, además de accesos cruzados y replays.

En producción, la función actual puede mostrar cero clientes elegibles sin
ofrecerles una forma de cambiarlo. También hay que revisar la frontera del
alta de clientes, cuyo comando interno acepta un indicador de opt-in, antes
de habilitar marketing comercial. La aprobación debería incluir texto de
consentimiento, evidencia aceptada, retención, atención de retiros y validación
en ambos proveedores. El modo QA de STG queda fuera de este flujo.
