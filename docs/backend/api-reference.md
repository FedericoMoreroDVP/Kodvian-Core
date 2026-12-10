# API Reference

Esta referencia lista los endpoints detectados en `backend/src/Kodvian.Core.Api/Controllers`.

## Auth

Controller: `backend/src/Kodvian.Core.Api/Controllers/AuthController.cs`

Base route: `/api/auth`

| Metodo | Ruta | Descripcion |
|---|---|---|
| POST | `/api/auth/login` | Login anonimo, rate-limited, crea cookie `auth_token`. |
| POST | `/api/auth/logout` | Cierra sesion y elimina cookie. |
| GET | `/api/auth/me` | Devuelve usuario actual y permisos. |

## Health

Controller: `backend/src/Kodvian.Core.Api/Controllers/HealthController.cs`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/health` | Readiness de API, PostgreSQL y storage; devuelve 503 si algún check falla. |
| GET | `/healthz/live` | Liveness del proceso, sin dependencias externas. |
| GET | `/healthz/ready` | Readiness de PostgreSQL y storage para Railway. |
| GET | `/healthz` | Alias de liveness por compatibilidad. |

## Dashboard

Controller: `backend/src/Kodvian.Core.Api/Controllers/DashboardController.cs`

Base route: `/api/dashboard`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/dashboard/overview` | KPIs, tareas prioritarias, cobranzas proximas y movimientos recientes. |

## Clients

Controller: `backend/src/Kodvian.Core.Api/Controllers/ClientsController.cs`

Base route: `/api/clients`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/clients` | Listado paginado de clientes. |
| GET | `/api/clients/{id}` | Detalle de cliente. |
| POST | `/api/clients` | Alta de cliente. |
| PUT | `/api/clients/{id}` | Edicion de cliente. |
| PATCH | `/api/clients/{id}/status` | Cambio de estado. |

## Projects

Controller: `backend/src/Kodvian.Core.Api/Controllers/ProjectsController.cs`

Base route: `/api/projects`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/projects` | Listado paginado de proyectos. |
| GET | `/api/projects/{id}` | Detalle de proyecto. |
| GET | `/api/projects/lookups` | Datos auxiliares para formularios. `responsibles` devuelve analistas activos con `developerId` remunerable. |
| POST | `/api/projects` | Alta de proyecto. |
| PUT | `/api/projects/{id}` | Edicion de proyecto. |
| GET | `/api/projects/document-types` | Tipos de documento de proyecto. |
| GET | `/api/projects/{id}/documents` | Documentos del proyecto. |
| POST | `/api/projects/{id}/documents` | Alta de documento con PDF. |
| POST | `/api/projects/{id}/documents/{documentId}/versions` | Nueva version de documento. |
| GET | `/api/projects/{id}/documents/{documentId}/versions` | Versiones de un documento. |
| GET | `/api/projects/{id}/documents/{documentId}` | Descarga version vigente. |
| GET | `/api/projects/{id}/documents/{documentId}/versions/{versionId}` | Descarga version especifica. |
| DELETE | `/api/projects/{id}/documents/{documentId}` | Baja logica de documento. |

## Tasks

Controller: `backend/src/Kodvian.Core.Api/Controllers/TasksController.cs`

Base route: `/api/tasks`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/tasks` | Listado paginado de tareas. |
| GET | `/api/tasks/{id}` | Detalle de tarea. |
| GET | `/api/tasks/kanban` | Tareas agrupadas para kanban. |
| GET | `/api/tasks/lookups` | Datos auxiliares para formularios. |
| POST | `/api/tasks` | Alta de tarea. |
| PUT | `/api/tasks/{id}` | Edicion de tarea. |
| PATCH | `/api/tasks/{id}/status` | Cambio de estado. |

## Meetings

Controller: `backend/src/Kodvian.Core.Api/Controllers/MeetingsController.cs`

Base route: `/api/meetings`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/meetings?from=&to=&projectId=&participantId=&priority=&status=` | Agenda visible para el usuario autenticado. |
| GET | `/api/meetings/lookups` | Proyectos disponibles y usuarios activos. |
| GET | `/api/meetings/{id}` | Detalle de reunión. |
| POST | `/api/meetings` | Alta de reunión. |
| PUT | `/api/meetings/{id}` | Edición o reprogramación de reunión. |
| PATCH | `/api/meetings/{id}/cancel` | Cancelación conservando historial. |

Las lecturas requieren `meetings.read`; las escrituras requieren `meetings.write`; cancelar requiere `meetings.cancel`.

## My Work

Controller: `backend/src/Kodvian.Core.Api/Controllers/MyWorkController.cs`

Base route: `/api/my-work`

Endpoints exclusivos para usuarios con rol `Desarrollador` y claim `developer_id`.

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/my-work/overview` | Resumen de proyectos y tareas asignadas al desarrollador autenticado. |
| GET | `/api/my-work/projects` | Proyectos asociados por contrato o tarea asignada. |
| GET | `/api/my-work/tasks` | Tareas asignadas al desarrollador autenticado. |
| GET | `/api/my-work/tasks/kanban` | Tareas propias agrupadas para tablero kanban. |
| GET | `/api/my-work/tasks/{id}` | Detalle de tarea propia. |
| PATCH | `/api/my-work/tasks/{id}/status` | Cambio de estado de tarea propia. |

## Financial Movements

Controller: `backend/src/Kodvian.Core.Api/Controllers/FinancialMovementsController.cs`

Base route: `/api/financial-movements`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/financial-movements` | Listado paginado de movimientos. |
| GET | `/api/financial-movements/{id}` | Detalle de movimiento. |
| GET | `/api/financial-movements/monthly-summary` | Resumen mensual financiero. |
| GET | `/api/financial-movements/lookups` | Datos auxiliares de finanzas. |
| POST | `/api/financial-movements` | Alta de movimiento. |
| PUT | `/api/financial-movements/{id}` | Edicion de movimiento. |
| GET | `/api/financial-movements/{id}/receipts` | Comprobantes del movimiento. |
| POST | `/api/financial-movements/{id}/receipts` | Upload de comprobante PDF. |
| GET | `/api/financial-movements/{id}/receipts/{receiptId}` | Descarga de comprobante. |
| DELETE | `/api/financial-movements/{id}/receipts/{receiptId}` | Eliminacion de comprobante. |

## Financial Categories

Controller: `backend/src/Kodvian.Core.Api/Controllers/FinancialCategoriesController.cs`

Base route: `/api/financial-categories`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/financial-categories` | Lista categorias financieras. |
| POST | `/api/financial-categories` | Alta de categoria. |
| PUT | `/api/financial-categories/{id}` | Edicion de categoria. |

## Providers

Controller: `backend/src/Kodvian.Core.Api/Controllers/ProvidersController.cs`

Base route: `/api/providers`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/providers` | Lista proveedores. |
| POST | `/api/providers` | Alta de proveedor. |
| PUT | `/api/providers/{id}` | Edicion de proveedor. |

## Developers

Controller: `backend/src/Kodvian.Core.Api/Controllers/DevelopersController.cs`

Base route: `/api/developers`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/developers` | Lista desarrolladores reales, incluyendo estado de acceso al sistema. Excluye perfiles remunerables de analistas. |
| GET | `/api/developers/{id}/contracts-summary` | Resumen anual de contratos por desarrollador. Solo administrador. |
| POST | `/api/developers` | Alta de desarrollador, opcionalmente con usuario de acceso. |
| PUT | `/api/developers/{id}` | Edicion de desarrollador y configuracion de acceso. |

## Team Users

Controller: `backend/src/Kodvian.Core.Api/Controllers/TeamUsersController.cs`

Base route: `/api/team/users`

Usuarios internos del modulo Equipo. Actualmente expone gestion de analistas y crea/sincroniza su perfil `Developer` remunerable.

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/team/users/analysts` | Lista usuarios con rol Analista, incluyendo `developerId` si tiene perfil remunerable. |
| POST | `/api/team/users/analysts` | Crea usuario Analista con contraseña inicial obligatoria y perfil remunerable asociado. |
| PUT | `/api/team/users/analysts/{id}` | Edita usuario Analista, permite cambiar contraseña y sincroniza/crea el perfil remunerable. |

## Developer Assignments

Controller: `backend/src/Kodvian.Core.Api/Controllers/ProjectDeveloperAssignmentsController.cs`

Base route: `/api`

Asignaciones operativas de equipo a proyecto, sin montos, porcentajes, modalidad de pago ni ledger.

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/projects/{projectId}/developer-assignments` | Equipo operativo asignado al proyecto. |
| POST | `/api/projects/{projectId}/developer-assignments` | Asigna un desarrollador al proyecto sin informacion economica. |
| DELETE | `/api/project-developer-assignments/{id}` | Baja logica de una asignacion operativa. |

## Developer Contracts

Controller: `backend/src/Kodvian.Core.Api/Controllers/ProjectDeveloperContractsController.cs`

Base route: `/api`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/projects/{projectId}/developer-contracts` | Contratos economicos de desarrolladores del proyecto. Solo administrador. |
| POST | `/api/projects/{projectId}/developer-contracts` | Alta de contrato. |
| PUT | `/api/developer-contracts/{id}` | Edicion de contrato. |
| GET | `/api/developer-contracts/{id}/ledger` | Ledger mensual del contrato. |

## Developer Payments

Controller: `backend/src/Kodvian.Core.Api/Controllers/DeveloperPaymentsController.cs`

Base route: `/api`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/developer-contracts/{contractId}/payments` | Pagos de un contrato. Solo administrador. |
| POST | `/api/developer-contracts/{contractId}/payments` | Alta de pago. |
| GET | `/api/developer-payments/{paymentId}/receipts` | Comprobantes de pago. |
| POST | `/api/developer-payments/{paymentId}/receipts` | Upload de comprobante PDF. |
| GET | `/api/developer-payments/{paymentId}/receipts/{receiptId}` | Descarga de comprobante. |
| DELETE | `/api/developer-payments/{paymentId}/receipts/{receiptId}` | Eliminacion de comprobante. |

## Locations

Controller: `backend/src/Kodvian.Core.Api/Controllers/LocationsController.cs`

Base route: `/api/locations`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/locations/countries` | Lista paises. |
| GET | `/api/locations/regions` | Lista regiones por pais. |
| GET | `/api/locations/cities` | Lista ciudades por pais y region. |

## Users

Controller: `backend/src/Kodvian.Core.Api/Controllers/UsersController.cs`

Base route: `/api/users`

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/users` | Listado paginado con `pageNumber`, `pageSize` y `search` por nombre/correo. Solo administradores. |
| GET | `/api/users/roles` | Catálogo de roles admitidos. Solo administradores. |
| PUT | `/api/users/{id}/roles` | Reemplaza los roles con `{ roles, expectedVersion }`. Solo administradores; conserva perfiles y asignaciones e invalida sesiones anteriores. |

## AI Provider Configuration

Controller: `backend/src/Kodvian.Core.Api/Controllers/AiProviderConfigurationController.cs`

Base route: `/api/ai/provider-configuration`

Todas las rutas requieren `AdministratorOnly`. La clave API nunca se devuelve.

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/ai/provider-configuration` | Estado del proveedor, modelo, clave enmascarada y versión de configuración. |
| PUT | `/api/ai/provider-configuration` | Guarda OpenAI o Anthropic, el modelo principal, el modelo rápido opcional y la clave; requiere `{ provider, model, fastModel?, apiKey, version }`. Clave vacía conserva la existente. |
| POST | `/api/ai/provider-configuration/test` | Prueba el modelo configurado: OpenAI usa una solicitud mínima a Responses API y Anthropic consulta Models API. |
| DELETE | `/api/ai/provider-configuration?expectedVersion=...` | Quita la configuración y la credencial cifrada. |
| POST | `/api/ai/provider-configuration/approve-live-data` | Registra la aprobación del Administrador con `{ acknowledgeTerms: true, termsVersion }`; requiere conexión verificada y `requiredLiveDataApprovalTermsVersion` vigente devuelta por GET. |
| DELETE | `/api/ai/provider-configuration/approve-live-data` | Revoca la aprobación; nuevas consultas quedan bloqueadas. |

## AI Conversations

Controller: `backend/src/Kodvian.Core.Api/Controllers/AiConversationsController.cs`

Base route: `/api/ai/conversations`

Requiere `AiOfficeUse` (`ai.office.use`; lo tienen todos los roles). La configuración del proveedor y el tablero de uso sí son exclusivos de Administrador. Las consultas verifican propiedad, sesión, permisos de dominio y allowlist; las acciones vuelven a verificar herramienta, permisos, sesión, referencias y argumentos al confirmar y deshacer.

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/ai/conversations?pageNumber=&pageSize=` | Lista conversaciones del propietario autenticado. |
| PATCH | `/api/ai/conversations/{id}` | Renombra o fija una conversación propia. |
| POST | `/api/ai/conversations` | Crea conversación privada. |
| GET | `/api/ai/conversations/{id}` | Lee mensajes de una conversación propia. |
| POST | `/api/ai/conversations/{id}/messages` | Envía consulta con respuesta JSON; máximo 10 solicitudes por minuto por usuario autenticado. |
| POST | `/api/ai/conversations/{id}/messages/stream` | Envía consulta por SSE con estados, deltas de texto, reinicio de texto intermedio, resultado final o error. Tiene el envío JSON como respaldo. |
| POST | `/api/ai/conversations/{id}/messages/{messageId}/feedback` | Guarda o quita una valoración `1`, `-1` o `0`. |
| POST | `/api/ai/conversations/{id}/actions/{actionId}/confirm` | Confirma una acción pendiente y ejecuta el servicio de dominio. |
| POST | `/api/ai/conversations/{id}/messages/{messageId}/actions/confirm-all` | Confirma por separado todas las acciones pendientes de un mensaje. |
| POST | `/api/ai/conversations/{id}/actions/{actionId}/cancel` | Cancela una acción pendiente sin ejecutarla. |
| POST | `/api/ai/conversations/{id}/actions/{actionId}/undo` | Deshace una acción confirmada cuando todavía es reversible. |
| DELETE | `/api/ai/conversations/{id}` | Elimina conversación, mensajes y ejecuciones; conserva auditoría saneada por 90 días. |

## AI Briefing, preferencias y uso

| Metodo | Ruta | Descripcion |
|---|---|---|
| GET | `/api/ai/briefing` | Obtiene el resumen del día y alertas según los permisos, sin llamar al modelo. |
| GET | `/api/ai/preferences` | Obtiene las preferencias personales del asistente. |
| PUT | `/api/ai/preferences` | Guarda preferencias personales; requiere `ai.office.use`. |
| GET | `/api/ai/usage?days=30` | Devuelve uso, tokens, costos estimados, herramientas, errores, acciones y valoraciones; solo Administrador. |
| PUT | `/api/ai/usage/settings` | Configura precios por modelo y tope mensual; solo Administrador. |

## Situación financiera y monedas

Rutas exclusivas de administradores:

- `GET /api/finance/overview?from=&to=`: histórico/período, configuración e indicadores ARS/USD. Incluye `recordedCashBalance` acumulado hasta el corte y `categoryId` en gastos por categoría. Se consulta desde Visión financiera.
- `GET /api/financial-movements/monthly-summary`: indicadores reducidos por moneda; no carga el análisis histórico. El campo `finance` del dashboard utiliza `FinancePeriodSummaryDto` (from, to, currencies) para el mismo resumen mensual.
- `PUT /api/finance/setup`: punto de partida opcional, saldos por moneda, historial completo y versión esperada.
- `GET/POST /api/finance/partners`, `PUT /api/finance/partners/{id}`: socios.
- `GET /api/finance/partners/people?search=&pageNumber=&pageSize=`: personas activas de Equipo y cuentas sin perfil, sin repetir usuarios vinculados a perfiles; informa si ya son socios.

Los socios devuelven `source` (Manual, Developer o User), `personId` y `email` además
de sus campos originales. El alta/edición acepta esos campos para asociar una persona
existente o crear una ficha manual. Vincular una ficha manual conserva su historial;
se rechazan duplicados de una identidad ya vinculada y el cambio de identidad de un socio vinculado.
- `POST /api/finance/exchanges`, `DELETE /api/finance/exchanges/{id}`: cambios de moneda emparejados.
- `GET /api/finance/team-obligations?year=&pageNumber=&pageSize=`: saldos de contratos separados de los egresos pendientes.
- `PUT /api/developer-payments/{id}` y `DELETE /api/developer-payments/{id}?expectedVersion=...`: corrección/anulación coordinada con Finanzas.

Los movimientos agregan moneda, clasificación, financiación, socio y fecha efectiva; su alta usa requestId y su edición expectedVersion.
Los pagos agregan monedas real/aplicada, importe aplicado, requestId y existingMovementId opcional; los históricos requieren vincular un egreso existente.
Los importes escalares antiguos de resúmenes representan solo ARS; usar `currencies` para la información completa.

Detalles: [Finanzas](../modules/finanzas.md).

Visión financiera utiliza `GET /api/financial-movements` con `view`, `currency`, `partnerId`,
`categoryId` y fechas para consultar los movimientos de cada indicador. El listado añade
`indicatorAmount` (impacto con signo) y mantiene paginación. Las vistas permitidas y sus
reglas están en [Visión financiera](../modules/vision-financiera.md).
El ledger de contratos devuelve `year` para mantener el contexto del detalle.

## Notas de seguridad (aplicables a todas las rutas)

- Los controllers principales usan policies por modulo.
- El rol Desarrollador aislado consume `/api/my-work`; al combinarlo con otros roles obtiene la unión de sus permisos.
- El rol Analista aislado no accede a finanzas, contratos económicos, pagos ni ledger. Sí puede hacerlo una cuenta que también incluya Administrador.
- Para nuevos endpoints sensibles, agregar policy backend aunque el frontend oculte botones.
