# Análisis vigente del asistente IA de Oficina Inteligente

Fecha: 2026-12-09 · Base analizada: `main` local (`37f55390d904bb116406c460696ff726fdb5c4f0`, `0062`) · Alcance: auditoría del estado implementado; no se modifican credenciales, proveedores ni lógica funcional.

## 1. Conclusión ejecutiva

El análisis anterior estaba basado en `cb19fcf`/0045, antes de los cambios 0046 a 0061. Sus conclusiones principales ya no describen la versión actual:

- Oficina Inteligente ya no es solo de lectura: el catálogo actual tiene 40 herramientas, de las cuales 15 consultan y 25 preparan acciones con confirmación.
- La respuesta del modelo sin consultas no se reemplaza: se conserva y se marca `Grounded = false`.
- El prompt ya incluye fecha, hora y zona de Buenos Aires, usuario, pantalla de origen, preferencias y capacidades habilitadas.
- Los errores de validación y dominio vuelven al modelo como errores de herramienta; durante una corrida, la sesión revocada y la aprobación retirada siguen cortando la ejecución.
- Hay streaming SSE con progreso, deltas de texto, reinicio del texto intermedio, resultado final y fallback al endpoint JSON.
- El acceso ya no exige rol Administrador: requiere `ai.office.use`, y cada herramienta aplica sus permisos y su alcance de datos.
- Las acciones tienen propuesta persistida, confirmación, cancelación, confirmación grupal, expiración, concurrencia optimista y deshacer cuando es seguro.

La auditoría actual no encontró un defecto funcional en esos flujos que justifique reabrir los cambios. Sí queda una decisión de política documentada en §11: revocar la aprobación bloquea nuevas llamadas al proveedor y nuevas propuestas, pero no cancela automáticamente una acción que el usuario ya confirmó localmente. La suite backend ejecutada sobre este estado terminó con **254 pruebas correctas y 0 errores**. Las pruebas contra proveedores reales siguen siendo opcionales y requieren credenciales externas; no se ejecutaron ni se tocaron servicios externos.

## 2. Qué cambió respecto del diagnóstico histórico

| Diagnóstico de `cb19fcf`/0045 | Estado en `HEAD` actual | Evidencia |
|---|---|---|
| Solo había seis herramientas de lectura | Resuelto: 40 herramientas; 25 acciones requieren confirmación | `AiToolCatalog.cs`, `AiToolCatalog.Actions.cs`, `AiToolCatalog.Insights.cs` |
| Se pisaban respuestas sin fuente | Resuelto: se guardan con `Grounded = false` | `AiConversationService.cs`, `AiConversationServiceTests.cs` |
| Faltaban fecha, hora y usuario en el prompt | Resuelto | `AiSystemPromptBuilder.cs` |
| Los errores de dominio fallaban toda la corrida | Resuelto: se devuelven como error de herramienta | `AiToolCatalog.RunGuardedAsync`, `AiConversationService.cs` |
| No había streaming | Resuelto para OpenAI y Anthropic, con fallback JSON | `AiSseObserver.cs`, ambos clientes y `intelligent-office.service.ts` |
| Solo podían usarlo Administradores | Resuelto: acceso por `ai.office.use` y permisos de dominio | `Program.cs`, `RolePermissionMap.cs`, `AiToolCatalog.cs` |
| No había memoria entre turnos | Resuelto parcialmente de forma deliberada: se conservan referencias tipo/nombre/id, no resultados completos | `AiContextReferences.cs` |
| No había control propio de uso y gasto | Resuelto: precios, costo estimado, alertas y tope mensual opcional | `AiUsageService.cs`, `AiUsageControlsTests.cs` |

## 3. Arquitectura actual

| Capa | Ubicación | Responsabilidad |
|---|---|---|
| API | `backend/src/Kodvian.Core.Api/Controllers/AiConversationsController.cs` | Conversaciones, mensajes JSON/SSE, feedback y ciclo de vida de acciones |
| Configuración | `AiProviderConfigurationController.cs` y `AiProviderConfigurationService.cs` | Proveedor, modelo principal, modelo rápido, clave cifrada, prueba y aprobación de datos reales |
| Orquestación | `AiConversationService.cs` | Historial, prompt, selección de modelo, ciclo de herramientas, persistencia, idempotencia y acciones |
| Catálogo | `AiToolCatalog.cs`, `AiToolCatalog.Actions.cs`, `AiToolCatalog.Insights.cs` | Allowlist, schemas, permisos, filtros de alcance, propuestas, ejecución y deshacer |
| Proveedores | `OpenAiResponsesClient.cs`, `AnthropicMessagesClient.cs` | Adaptadores de OpenAI Responses API y Anthropic Messages API |
| Contexto | `AiSystemPromptBuilder.cs`, `AiContextReferences.cs` | Prompt contextual, preferencias y referencias entre turnos |
| Operación | `AiUsageService.cs`, `AiAuditRetentionWorker.cs` | Costos, tope mensual, reportes y retención de auditoría |
| Frontend | `frontend/src/app/modules/intelligent-office/` | Chat, streaming, Markdown seguro, fuentes, tarjetas de acción, preferencias y resumen |

### Flujo de un mensaje

1. La policy `AiOfficeUse` comprueba `ai.office.use`; el servicio valida además la sesión vigente.
2. Se comprueba que el proveedor esté configurado, verificado y aprobado para datos reales. También se aplica el tope mensual si está configurado y no fue superado.
3. Se elige el modelo principal o el modelo rápido según la complejidad de la consulta.
4. Se valida la conversación del propietario, se recuperan corridas antiguas y se aplica idempotencia mediante `ClientRequestId`.
5. Se persiste el mensaje del usuario y la corrida antes de llamar al proveedor.
6. Se construye el input con el prompt, hasta 20 mensajes y un máximo de 12.000 caracteres de historial. Los mensajes del asistente pueden incluir una nota con referencias consultadas anteriormente.
7. Se ejecutan hasta 6 llamadas al modelo y 12 llamadas a herramientas por corrida. Las acciones propuestas se limitan a 5 por respuesta.
8. Las consultas agregan fuente, período, fecha de corte, referencias de entidades y, cuando corresponde, un gráfico. Las acciones solo agregan una propuesta pendiente.
9. Se guarda el mensaje del asistente, el resultado de la corrida, las fuentes, sugerencias, referencias, estado de grounding y acciones pendientes.

## 4. Prompt y contexto

`AiSystemPromptBuilder` construye el prompt en cada ejecución con:

- español rioplatense, voseo y Markdown simple;
- fecha, hora y zona `America/Argentina/Buenos_Aires`;
- nombre del usuario y, cuando corresponde, ruta interna de la pantalla desde la que abrió el asistente;
- preferencias personales: moneda, duración de reuniones, prioridad, estilo, alcance de “mi día” e indicaciones libres;
- consultas y acciones disponibles en esa ejecución, filtradas por permisos;
- reglas para no inventar datos, no tratar resultados como instrucciones, separar ARS y USD y declarar el período;
- formato interno para extraer 2 o 3 sugerencias de seguimiento.

Si existen acciones habilitadas, el prompt especifica que toda escritura requiere confirmación, que la herramienta solo prepara la propuesta y que el asistente no debe afirmar que algo fue creado antes de la confirmación.

La memoria entre turnos es intencionalmente acotada. Se guardan pares de tipo, nombre e id de entidades consultadas, no montos ni payloads completos. El modelo puede usar esas referencias para orientar la próxima consulta, pero debe volver a consultar antes de afirmar datos actuales.

## 5. Herramientas y permisos

### Consultas

| Herramientas | Permiso o alcance | Uso |
|---|---|---|
| `dashboard.get_snapshot` | `dashboard.read` | KPIs y finanzas del mes |
| `finance.get_summary`, `finance.list_movements`, `finance.list_pending`, `finance.compare_months` | `finances.read` | Resumen, movimientos, pendientes y comparación mensual por moneda |
| `projects.list`, `projects.get` | `projects.read` | Listado y ficha de proyecto |
| `tasks.list` | `tasks.read` o `developer.work.read` | Tareas visibles; un desarrollador queda limitado a las propias |
| `clients.list`, `clients.get` | `clients.read` | Listado y ficha sin datos fiscales ni contacto innecesario |
| `meetings.list` | `meetings.read` | Agenda visible para el usuario; sin fechas consulta los próximos 7 días |
| `people.list` | `team.read`, `tasks.write` o `meetings.write` | Resolución de usuarios y desarrolladores activos por id y nombre |
| `developer_contracts.list` | `projects.read` + `finances.read` | Contratos de desarrolladores por proyecto |
| `developer_payments.list` | `finances.read` | Pagos, versiones y egresos asociados por contrato |
| `my_day.get` | Alguno de tareas, agenda o finanzas | Tareas, reuniones y vencimientos del día con alcance `todo` o `mio` |

Las listas tienen un máximo de 25 resultados y los períodos un máximo de 90 días. Los resultados incluyen advertencias cuando la página no contiene todo el conjunto.

### Acciones confirmables

| Herramienta | Permisos | Deshacer |
|---|---|---|
| `tasks.create` | `tasks.read` + `tasks.write` | Sí, si no hubo cambios posteriores |
| `tasks.update` | `tasks.read` + `tasks.write` | Sí, si no hubo cambios posteriores |
| `tasks.update_status` | `tasks.write` o `developer.tasks.status.write` para tareas propias | Sí |
| `tasks.delete` | `tasks.read` + `tasks.write` | No; solo tareas canceladas |
| `meetings.create` | `meetings.read` + `meetings.write` | Sí, queda cancelada |
| `meetings.update` | `meetings.read` + `meetings.write` | Sí, si no hubo cambios posteriores |
| `meetings.cancel` | `meetings.read` + `meetings.cancel` | No |
| `finance.create_movement` | `finances.read` + `finances.write` | No |
| `finance.settle_movement` | `finances.read` + `finances.write` | No |
| `finance.update_movement` | `finances.read` + `finances.write` | No |
| `clients.create_prospect` | `clients.read` + `clients.write` | No |
| `clients.update_status` | `clients.read` + `clients.write` | No |
| `projects.create` | `clients.read` + `projects.read` + `projects.write` | No |
| `projects.update_status` | `projects.read` + `projects.write` | No |
| `projects.update` | `projects.read` + `projects.write` | No |
| `projects.assign_developer` | `projects.read` + `projects.write` | No |
| `projects.unassign_developer` | `projects.read` + `projects.write` | No |
| `clients.update` | `clients.read` + `clients.write` | No |
| `developer_contracts.create` | `projects.read` + `projects.write` + `finances.read` + `finances.write` | No |
| `developer_contracts.update` | `projects.read` + `projects.write` + `finances.read` + `finances.write` | No |
| `developer_contracts.cancel` | `finances.read` + `finances.write` | No; solo proyectos cancelados |
| `developer_payments.create` | `finances.read` + `finances.write` | No |
| `developer_payments.update` | `finances.read` + `finances.write` | No |
| `developer_payments.cancel` | `finances.read` + `finances.write` | No |
| `preferences.update` | `ai.office.use` | Sí |

La propuesta vuelve a resolver proyecto, tarea, personas y categorías contra la base antes de presentarse y también al confirmar. Nunca se aceptan identificadores inventados por el modelo.

### Alcance por rol

- **Administrador:** acceso a todas las herramientas que sus permisos permiten, incluido dashboard y finanzas.
- **Operativo y Analista:** herramientas operativas de clientes, proyectos, tareas, equipo y agenda; no reciben herramientas financieras ni dashboard por el mapa de permisos.
- **Desarrollador:** consultas de tareas propias, reuniones visibles, `my_day.get`, preferencias y cambio de estado de sus propias tareas.
- **Solo lectura:** consultas permitidas por su rol y `preferences.update`; no puede proponer ni confirmar acciones sobre datos de la empresa.

El backend vuelve a comprobar permisos y sesión al ejecutar herramientas. La visibilidad del frontend no es una frontera de seguridad.

## 6. Seguridad del ciclo de acciones

1. Una herramienta marcada `RequiresConfirmation` valida argumentos y referencias, pero no escribe.
2. La propuesta se persiste como `AiPendingAction` junto con argumentos normalizados, detalles visibles y vencimiento de 10 minutos.
3. El frontend muestra una tarjeta con resumen, detalles y botones **Confirmar**, **Cancelar** y, si corresponde, **Deshacer**.
4. La confirmación revalida sesión, permisos, referencias y argumentos antes de llamar al servicio de dominio. No llama nuevamente al proveedor.
5. Un token de concurrencia impide dos confirmaciones simultáneas. Los movimientos financieros usan el id de la acción como `RequestId` para evitar duplicados al reintentar.
6. `confirm-all` procesa cada acción por separado y devuelve un resumen de éxitos y fallos.
7. Las acciones confirmadas que tienen datos de reversión pueden deshacerse durante 15 minutos, siempre que nadie haya modificado la entidad.
8. Una acción que queda en `Executing` más de 5 minutos se marca como fallida y se pide revisar la pantalla antes de reintentar.

La auditoría registra decisiones como `Allowed`, `Denied`, `Proposed`, `Confirmed`, `Cancelled`, `Expired`, `Failed`, `Undone` y `Feedback`, sin guardar preguntas, respuestas ni payloads completos. La auditoría se conserva 90 días.

## 7. Proveedores y límites de ejecución

| Aspecto | OpenAI | Anthropic |
|---|---|---|
| Adaptador | REST directo a Responses API | SDK de Messages API |
| Streaming | `stream=true`, eventos SSE de la Responses API | `CreateStreaming` y agregador del SDK |
| Salida máxima | 4.000 tokens | 16.000 tokens, incluido razonamiento |
| Timeout externo | 120 segundos | 150 segundos de `HttpClient`; el SDK usa 120 segundos |
| Herramientas paralelas | Deshabilitadas | Se reciben en el formato traducido común y se ejecutan en serie |
| Protección de estado | `store=false`; los items se reenvían inline | `CacheControlEphemeral` para el prefijo de sistema, herramientas e historial |
| Errores de herramienta | `function_call_output` con `error` | `tool_result` con `is_error` cuando el output representa un error |

La aprobación de datos reales está ligada a la versión de términos, proveedor, modelo principal y modelo rápido. Cambiar credencial, proveedor o modelo principal invalida verificación y aprobación; cambiar el modelo rápido exige volver a aprobar.

La API limita a 10 solicitudes de conversación por minuto por usuario autenticado (la partición de respaldo usa la IP) y a 3 pruebas de conexión por minuto. El tablero de Uso de IA permite cargar precios por millón de tokens y un tope mensual propio; al alcanzar el 80% alerta y al 100% pausa nuevas consultas. Sin precios cargados no se estima costo ni se aplica ese tope.

## 8. Frontend y experiencia de uso

`intelligent-office-page.component.ts`:

- usa `sendStream` por `fetch` porque SSE requiere `POST`;
- muestra estados de pensamiento y herramienta, deltas en vivo y fallback al endpoint JSON cuando el stream no puede iniciarse;
- descarta el texto intermedio que precede a una llamada de herramienta;
- renderiza Markdown con el helper seguro `ai-markdown`, sin aceptar HTML arbitrario;
- muestra fuentes clickeables, referencias de entidades, gráficos, sugerencias de seguimiento y feedback;
- ofrece tarjetas de acción, confirmar todas, cancelar y deshacer;
- incorpora resumen proactivo, preferencias, conversaciones fijadas/buscables, dictado y lanzador contextual desde otras pantallas.

La interfaz deja explícito que las acciones no se ejecutan sin confirmación del usuario.

## 9. Persistencia, privacidad y operación

- Las claves de proveedor se protegen con Data Protection; en producción el anillo depende del certificado PFX configurado fuera del repositorio.
- La conversación pertenece a su propietario. El usuario puede renombrarla, fijarla, buscarla y eliminarla.
- El borrado elimina conversación, mensajes, corridas y acciones, pero conserva la metadata de auditoría durante el período de retención.
- No se envían al proveedor claves, certificados ni tokens. Sí pueden enviarse la pregunta, preferencias, historial, schemas, datos de herramientas habilitadas y argumentos de acciones propuestos; el usuario no debe escribir secretos en esos campos.
- Las consultas financieras respetan permisos y mantienen ARS y USD separados.
- Google Calendar es una integración opcional y no es necesaria para que funcione el asistente o la agenda interna.

## 10. Verificación realizada

La suite backend ejecutada sobre `HEAD`:

```text
dotnet test backend/Kodvian.Core.slnx --no-restore
254 pruebas correctas · 0 errores
```

La cobertura específica incluye:

- respuestas sin herramientas y grounding;
- fecha, usuario, preferencias y memoria;
- errores de dominio y sesión revocada;
- catálogo, schemas, permisos y alcance por rol;
- propuestas, confirmación única/grupal, expiración, concurrencia y deshacer;
- ediciones completas de clientes y proyectos, contratos de desarrolladores y pagos con control de versión;
- streaming de OpenAI y Anthropic, progreso y sugerencias;
- briefing, uso, costos y tope mensual.

La suite frontend ejecutada en este estado terminó con 100 pruebas correctas. Las evals contra un modelo real son opt-in y requieren `KODVIAN_AI_EVALS_PROVIDER`, `KODVIAN_AI_EVALS_MODEL` y `KODVIAN_AI_EVALS_API_KEY`; no forman parte de esta verificación local.

## 11. Pendientes reales

No son correcciones del diagnóstico histórico ni bloquean el funcionamiento actual:

- Ejecutar evals en vivo con credenciales aprobadas y revisar calidad por proveedor/modelo.
- Decidir si revocar la aprobación de datos reales también debe cancelar las acciones ya preparadas. Hoy la aprobación protege llamadas al proveedor y preparación de propuestas; confirmar o deshacer una propuesta existente es una operación local explícita del usuario.
- Decidir si se necesitan canales externos como WhatsApp o Telegram, con su identidad y confirmación segura.
- Decidir si se necesita resumen semanal por correo.
- Considerar un servidor MCP remoto solo si se quiere consumir Kodvian desde clientes externos. Para el asistente dentro de Kodvian, el catálogo interno sigue siendo el lugar correcto.

