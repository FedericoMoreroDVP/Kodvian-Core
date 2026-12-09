# Riesgos Operativos Backend

Este documento lista riesgos tecnicos conocidos para considerar al implementar mejoras.

## Autorizacion parcial

Muchos controllers usan `[Authorize]` sin policies finas por permiso.

Riesgo:

- Usuarios autenticados podrian acceder a operaciones que deberian estar limitadas por modulo si no se agrega control adicional.

Mitigacion:

- Agregar policies o checks de permisos para nuevos endpoints sensibles.
- No confiar en que el frontend oculte botones.

## Migraciones y seed controlados

Production deja deshabilitados `Database:ApplyMigrationsOnStartup` y
`Database:SeedOnStartup`. Development los habilita explícitamente.

Riesgo:

- Un job mal configurado podría ejecutar una migration destructiva sin revisión.
- El seed de bootstrap podría competir si se habilita en más de una réplica.

Mitigacion:

- Revisar migrations antes del deploy.
- Ejecutar un job único con backup previo, revisión de SQL y verificación de readiness.

## Storage local en contenedores

Development usa storage local.

Riesgo:

- En Railway o contenedores, el disco local puede ser efimero.

Mitigacion:

- Usar `Storage__Provider=S3` en produccion.
- Verificar upload/download post-deploy.

## Validacion de PDFs basica

El backend valida content type, tamano y magic header.

Riesgo:

- No reemplaza antivirus, sanitizacion ni analisis profundo de PDF.

Mitigacion:

- Si se aceptan archivos externos no confiables, agregar scanning o procesamiento seguro.

## Healthchecks y readiness

`/healthz/live` (y su alias `/healthz`) valida disponibilidad del proceso.
`/healthz/ready` y `/api/health` comprueban PostgreSQL y el storage configurado.

Riesgo:

- El check de S3 requiere permisos suficientes para consultar el bucket.

Mitigacion:

- Configurar Railway con `/healthz/ready` y probar la respuesta con PostgreSQL/S3 fuera de servicio.

## Concurrencia de escrituras

Tareas, reuniones, proyectos y versiones de documentos exponen `updatedAt` y aceptan
`expectedUpdatedAt`. EF Core usa `FechaActualizacion` como token de concurrencia; mientras ese
campo histórico sea nulo se usa `FechaCreacion`, y los conflictos devuelven `409 Conflict`.

Riesgo:

- Clientes antiguos que no envíen el token no reciben detección de conflicto y pueden sobrescribir
  cambios que ocurrieron antes de iniciar la solicitud.

Mitigacion:

- Actualizar el frontend y cualquier cliente externo para reenviar `updatedAt`.
- Tratar `409` como una orden de recargar y revisar antes de guardar nuevamente.

## Rate limiting

Las políticas de login e IA están particionadas por IP o usuario, pero sus contadores viven en
memoria del proceso.

Riesgo:

- Con múltiples réplicas, el límite efectivo se multiplica.

Mitigacion:

- Mantener una sola réplica o aplicar límites equivalentes en gateway/WAF hasta disponer de un
  limitador distribuido.

## CORS opcional

Si `Cors:AllowedOrigins` no esta configurado, no se registra policy CORS.

Riesgo:

- Correcto para SPA mismo origen, pero bloquea clientes externos.

Mitigacion:

- Configurar origins cuando el frontend viva en otro dominio.

## Secretos y seed productivo

Produccion requiere JWT y admin seed validos.

Riesgo:

- Faltantes causan fail-fast al iniciar.
- Valores debiles comprometen seguridad.

Mitigacion:

- Setear variables antes del primer deploy.
- No usar placeholders ni passwords por defecto.
