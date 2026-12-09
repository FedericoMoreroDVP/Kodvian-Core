# Railway readiness — Kodvian Core

Checklist de pendientes e implementación para desplegar Kodvian Core en Railway.

**Arquitectura acordada**

- 1 servicio: la API .NET sirve el SPA Angular desde `wwwroot` (mismo origen).
- Archivos: object storage S3-compatible en Production; local en Development.
- Build: Dockerfile multi-stage en la raíz del repo.

## Estado

| # | Ítem | Estado | Notas |
|---|------|--------|-------|
| 1 | Empaquetado / Dockerfile / `.dockerignore` / `railway.toml` | Hecho | Multi-stage Node + .NET; entrypoint respeta `PORT` |
| 2 | SPA servido por la API (static + fallback) | Hecho | `wwwroot` + `MapFallbackToFile` |
| 3 | Proxy, HTTPS, CSP y cookies de auth | Parcial | Forwarded headers solo con proxies confiables explícitos |
| 4 | Storage S3-compatible | Hecho | Production rechaza storage local; readiness verifica S3 |
| 5 | Variables de entorno documentadas | Hecho | README + esta sección |
| 6 | Postgres + migraciones/seed | Parcial | Job controlado; no se migran ni seedean réplicas web automáticamente |
| 7 | Verificaciones packaging | Hecho (local) | Imagen `kodvian-core:local` con SPA en `/app/wwwroot` |

## 1. Empaquetado

- [x] `Dockerfile` multi-stage (Node 20 → Angular build → .NET publish → aspnet runtime)
- [x] `.dockerignore` (excluir `node_modules`, `bin`, `obj`, `.git`, etc.)
- [x] `railway.toml` con builder Dockerfile y healthcheck `/healthz/ready`
- [x] `docker-entrypoint.sh` setea `ASPNETCORE_URLS` con `PORT`
- Artefacto Angular: `frontend/dist/frontend/browser` → `/app/wwwroot`

## 2. SPA servido por la API

- [x] `UseDefaultFiles` + `UseStaticFiles`
- [x] `MapFallbackToFile("index.html")` después de controllers y health endpoints
- Los clients Angular ya usan paths relativos `/api/...` (sin cambios)

## 3. Proxy, HTTPS, CSP y cookies

- [x] `ForwardedHeaders` no procesa cabeceras por defecto
- [ ] Configurar `ForwardedHeaders__KnownProxies` solo con IPs confiables si el proveedor las publica
- [x] Production: no `UseHttpsRedirection` (TLS en Railway)
- [x] CSP compatible con SPA + Google Fonts / Material Icons
- [x] Cookie `auth_token` con `Secure=true` fuera de Development

## 4. Storage S3-compatible

- [x] Extender `StorageOptions` (`Provider`, bucket, creds, `ServiceUrl`, `Region`, `ForcePathStyle`)
- [x] `S3FileStorageService` + DI según `Storage:Provider`
- [x] Fail-fast al startup si `Provider=S3` y faltan settings
- [x] Development: `Local` + `App_Data/files`
- [x] Production: `Local` se rechaza durante el arranque

## 5. Variables de entorno

### Runtime

| Variable | Requerida | Descripción |
|----------|-----------|-------------|
| `ASPNETCORE_ENVIRONMENT` | Sí | `Production` |
| `ASPNETCORE_URLS` | Sí | `http://0.0.0.0:${PORT}` (el entrypoint también usa `PORT`) |
| `DATABASE_URL` | Sí | Connection string del plugin Postgres Railway |

### Auth / JWT

| Variable | Requerida | Descripción |
|----------|-----------|-------------|
| `Jwt__Issuer` | Sí | Emisor JWT |
| `Jwt__Audience` | Sí | Audiencia JWT |
| `Jwt__Key` | Sí | ≥32 caracteres; no usar placeholder `SET_` |
| `Jwt__ExpirationMinutes` | No | Default 30 |
| `AuthSeed__AdminEmail` | Sí (prod) | Email admin inicial |
| `AuthSeed__AdminPassword` | Sí (prod) | Password seguro (no `Admin123*`) |
| `AuthSeed__AdminFullName` | Sí (prod) | Nombre del admin |
| `Database__ApplyMigrationsOnStartup` | No | `false` en el servicio web permanente |
| `Database__SeedOnStartup` | No | `false`; habilitar solo durante un bootstrap controlado |

### CORS (opcional con mismo origen)

| Variable | Requerida | Descripción |
|----------|-----------|-------------|
| `Cors__AllowedOrigins` | No | Orígenes separados por coma |

### Storage

| Variable | Requerida | Descripción |
|----------|-----------|-------------|
| `Storage__Provider` | Sí (prod) | `S3` en Railway |
| `Storage__Bucket` | Si S3 | Nombre del bucket |
| `Storage__AccessKey` | Si S3 | Access key |
| `Storage__SecretKey` | Si S3 | Secret key |
| `Storage__ServiceUrl` | Si S3 | Endpoint (R2/MinIO/S3) |
| `Storage__Region` | Si S3 | Región (ej. `auto` en R2) |
| `Storage__ForcePathStyle` | Recomendado | `true` para R2/MinIO |
| `Storage__MaxPdfSizeMb` | No | Default 10 |

### Protección de credenciales del proveedor IA

La migración de configuración IA requiere estas variables runtime en el servicio API antes del deploy en Production:

| Variable | Requerida | Descripción |
|----------|-----------|-------------|
| `AiEncryption__CertificateBase64` | Sí | Certificado PFX con clave privada, codificado en Base64; protege el anillo Data Protection persistido en PostgreSQL. |
| `AiEncryption__CertificatePassword` | Sí | Contraseña del PFX. |

### Forwarded headers

| Variable | Requerida | Descripción |
|----------|-----------|-------------|
| `ForwardedHeaders__Enabled` | No | `true` solo si se dispone de proxies confiables |
| `ForwardedHeaders__KnownProxies` | Si se habilita | IPs separadas por coma; no usar un valor comodín |

Provisionar ambos valores en Railway, nunca en Dockerfile, código o repositorio. Proteger también un respaldo seguro del PFX y contraseña: sin ellos no se pueden descifrar las claves API almacenadas. Cambiar el certificado requiere una rotación coordinada; ver [configuración IA](backend/ai-provider-configuration.md).

## 6. Postgres + migraciones / seed

- [x] Parseo de `DATABASE_URL` en Infrastructure
- [x] `DATABASE_URL` se valida al arrancar
- [x] Production rechaza storage local y secretos JWT conocidos
- [x] Migrations y seed controlados por `Database__*`
- [ ] En Railway: adjuntar plugin Postgres (inyecta `DATABASE_URL`) — **paso manual al deployar**
- [ ] Setear `AuthSeed__*` y `Jwt__*` **antes** del primer deploy — **paso manual**
- [ ] Ejecutar migration job con backup previo — **paso manual**
- Nota: Development no crea un admin por defecto; configurar `AuthSeed__*` localmente

## 7. Verificaciones

### Packaging local (hecho)

- [x] `docker build -t kodvian-core:local .` exitoso
- [x] Imagen contiene `/app/wwwroot/index.html` y `Kodvian.Core.Api.dll`
- [x] Fail-fast de JWT en Production (placeholder / key corta)
- [x] Readiness profundo de PostgreSQL y storage

### Post-deploy en Railway (manual)

- [ ] `GET /` → SPA (index.html)
- [ ] `GET /healthz/live` → 200
- [ ] `GET /healthz/ready` → 200 con PostgreSQL y S3 disponibles
- [ ] `GET /api/health` → success
- [ ] Login con el admin de `AuthSeed`
- [ ] Navegación de módulos principales
- [ ] Upload de PDF (documento/recibo) contra S3

## Fuera de alcance (después)

- CI/CD GitHub → Railway
- Custom domain / CDN detallado
- Migración de archivos ya existentes en disco local → S3
- Backups de bucket / multi-región
- Tests automatizados específicos de `S3FileStorageService`
