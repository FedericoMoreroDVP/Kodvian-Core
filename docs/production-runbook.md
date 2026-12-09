# Runbook de producción

## Antes del deploy

- Configurar `DATABASE_URL` y confirmar que el backup automático de PostgreSQL está activo.
- Crear o verificar un bucket S3-compatible privado, con versionado y permisos mínimos para la API.
- Configurar `Storage__Provider=S3`, bucket, endpoint/región y credenciales desde el gestor de
  secretos.
- Configurar `Jwt__Issuer`, `Jwt__Audience` y una `Jwt__Key` aleatoria de al menos 32 caracteres.
- Configurar `AuthSeed__AdminEmail`, `AuthSeed__AdminPassword` y `AuthSeed__AdminFullName`
  con valores seguros; Production los valida al arrancar. El seed solo los utiliza cuando
  `Database__SeedOnStartup=true`.
- Provisionar `AiEncryption__CertificateBase64` y `AiEncryption__CertificatePassword` y guardar
  un respaldo seguro del PFX.
- Mantener `Database__ApplyMigrationsOnStartup=false` y `Database__SeedOnStartup=false` en el
  servicio web permanente.

## Migraciones y bootstrap

1. Crear un backup y registrar el identificador del backup.
2. Revisar la migration y, si corresponde, generar un script idempotente.
3. Aplicar la migración desde un job o runner único.
4. Ejecutar el seed inicial en una única instancia, si todavía no existe el admin.
5. Desactivar nuevamente el seed y desplegar las réplicas web.

El detalle y los comandos están en [Migraciones y seeding](backend/migrations-seeding.md).

## Proxies y límites

- Habilitar `ForwardedHeaders` solo con una lista explícita de IPs de proxies confiables.
- Si el proveedor no ofrece IPs estables, mantenerlo deshabilitado y validar manualmente OAuth,
  cookies y URLs externas; no limpiar `KnownProxies` para confiar en cualquier origen.
- Los rate limits son locales al proceso. Antes de escalar horizontalmente, añadir límites por
  IP/cuenta en Railway, gateway o WAF.

## Smoke test post-deploy

- `GET /` devuelve el SPA.
- `GET /healthz/live` devuelve 200.
- `GET /healthz/ready` devuelve 200 y muestra PostgreSQL/storage saludables.
- `GET /api/health` devuelve `200` solo cuando los checks de readiness están saludables.
- Login, logout y revocación de sesión funcionan detrás del dominio HTTPS.
- Upload, descarga y eliminación de un PDF funcionan contra S3.
- Una edición concurrente produce `409 Conflict` y no pierde el cambio previo.
- Google Calendar y el proveedor IA funcionan solo si sus secretos fueron configurados.

## Backups y recuperación

- Definir y registrar RPO/RTO para PostgreSQL y S3.
- Probar restauración de PostgreSQL y de un objeto del bucket al menos periódicamente.
- Mantener una política de limpieza para archivos huérfanos tras fallos entre storage y base de
  datos.
- Registrar el resultado de cada prueba de restauración, no solo la existencia del backup.
