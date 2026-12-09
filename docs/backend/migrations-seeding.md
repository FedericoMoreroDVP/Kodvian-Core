# Migraciones Y Seeding

Kodvian Core usa EF Core migrations para evolucionar el schema de PostgreSQL.

## Archivos principales

- `backend/src/Kodvian.Core.Infrastructure/Persistence/KodvianDbContext.cs`.
- `backend/src/Kodvian.Core.Infrastructure/Persistence/DbSeeder.cs`.
- `backend/src/Kodvian.Core.Infrastructure/Migrations/**`.
- `backend/src/Kodvian.Core.Api/Program.cs`.

## Migrations

Las migrations viven en Infrastructure.

En Development, `Program.cs` ejecuta cuando las opciones lo habilitan:

```csharp
await dbContext.Database.MigrateAsync();
```

`Database:ApplyMigrationsOnStartup=true` está habilitado en
`appsettings.Development.json`. En Production queda deshabilitado por defecto para evitar que
cada réplica intente migrar el schema durante el arranque.

## Seeding

Cuando `Database:SeedOnStartup=true`, se ejecutan:

- `DbSeeder.SeedAdminUserAsync`.
- `DbSeeder.SeedFinancialCategoriesAsync`.

Roles con IDs fijos estan definidos en `KodvianDbContext`:

- Administrator.
- Operative.
- ReadOnly.
- Analyst.
- Developer.

La migración `20260916205633_UserMultipleRoles` copia `Users.RoleId` a `UserRoles` antes de eliminar la columna original y agrega `SessionVersion`. El seed crea la relación con Administrador. El despliegue requiere un nuevo inicio de sesión para los usuarios existentes. El retroceso se bloquea si una cuenta tiene múltiples roles, evitando perder esas asignaciones.

## Produccion

En Production el seed no corre por defecto. Para un job controlado de bootstrap se puede habilitar
temporalmente `Database__SeedOnStartup=true` en una única instancia, con las variables seguras:

- `AuthSeed__AdminEmail`.
- `AuthSeed__AdminPassword`.
- `AuthSeed__AdminFullName`.

Tambien requiere JWT productivo valido:

- `Jwt__Issuer`.
- `Jwt__Audience`.
- `Jwt__Key`.

Después del bootstrap hay que volver a dejar `Database__SeedOnStartup=false`.

## Job controlado de migración

Antes de actualizar la API:

1. Crear y verificar un backup de PostgreSQL.
2. Revisar el SQL o la migration pendiente.
3. Ejecutar `dotnet ef database update` desde un runner autorizado con acceso a la base y los
   mismos secretos de diseño/runtime.
4. Verificar `/healthz/ready` antes de habilitar el tráfico.

Ejemplo desde `backend/`:

```bash
dotnet ef database update \
  --project src/Kodvian.Core.Infrastructure \
  --startup-project src/Kodvian.Core.Api
```

Para despliegues con mayores requisitos de revisión, generar primero un script idempotente y
aplicarlo mediante el proceso aprobado de DBA:

```bash
dotnet ef migrations script --idempotent \
  --project src/Kodvian.Core.Infrastructure \
  --startup-project src/Kodvian.Core.Api
```

## Cuidados

`20260922191843_PartnerPeopleLinks` agrega correo y vínculos opcionales de socios a
perfiles de Equipo o usuarios. Incluye índices únicos, claves foráneas restrictivas y
una restricción que impide ambos orígenes simultáneos. Conserva todas las fichas e
identificadores existentes como manuales. El retroceso se bloquea si perdería datos
de correo o asociaciones. La migración se genera/revisa sin aplicarla a una base real.

La migración `20260922161932_FinanceHistoryCurrencies` agrega historial financiero multimoneda y vinculación de pagos. Los movimientos históricos se conservan como ARS; las fechas efectivas copiadas quedan marcadas como provisionales. Los acuerdos y pagos antiguos conservan moneda nula hasta revisión y no se generan egresos retroactivos. El punto de partida queda sin configurar. Ver [Finanzas](../modules/finanzas.md).

- Revisar migrations antes de deployar si modifican datos o constraints.
- Evitar cambios destructivos sin plan de migracion.
- No habilitar migrations o seed automáticos en múltiples réplicas productivas.
- Mantener seeds idempotentes.
- No usar credenciales de desarrollo en produccion.

## Checklist al agregar entidades

1. Crear o modificar entidad en Domain.
2. Configurar relacion, indices, precision y constraints en `KodvianDbContext`.
3. Crear migration.
4. Revisar SQL generado.
5. Actualizar DTOs, servicios y controllers.
6. Actualizar documentacion de modelo de datos y modulo.
