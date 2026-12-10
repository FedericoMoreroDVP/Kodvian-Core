using System.Globalization;
using System.Net.Mail;
using System.Text.Json.Nodes;
using Kodvian.Core.Application.Ai;
using Kodvian.Core.Application.Ai.Dtos;
using Kodvian.Core.Application.Clients.Requests;
using Kodvian.Core.Application.Common.Security;
using Kodvian.Core.Application.Developers.Requests;
using Kodvian.Core.Application.Finances.Dtos;
using Kodvian.Core.Application.Finances.Requests;
using Kodvian.Core.Application.Meetings.Requests;
using Kodvian.Core.Application.Projects.Requests;
using Kodvian.Core.Application.Tasks.Requests;
using Kodvian.Core.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using DomainTaskStatus = Kodvian.Core.Domain.Enums.TaskStatus;

namespace Kodvian.Core.Infrastructure.Services;

/// <summary>
/// Acciones adicionales con confirmación (gestión de proyectos, clientes y tareas,
/// reprogramar o cancelar reuniones, registrar movimientos y preferencias) y el
/// "deshacer" de las acciones que se pueden revertir con seguridad.
/// </summary>
public sealed partial class AiToolCatalog
{
    private sealed class DeveloperContractSnapshot
    {
        public Guid Id { get; init; }
        public Guid ProjectId { get; init; }
        public string ProjectName { get; init; } = string.Empty;
        public ProjectStatus ProjectStatus { get; init; }
        public Guid DeveloperId { get; init; }
        public string DeveloperName { get; init; } = string.Empty;
        public string PaymentMode { get; init; } = string.Empty;
        public decimal? Percentage { get; init; }
        public decimal? AgreedAmount { get; init; }
        public string? Currency { get; init; }
        public DateOnly StartDate { get; init; }
        public DateOnly? EndDate { get; init; }
        public string? Notes { get; init; }
        public bool IsActive { get; init; }
        public bool HasPayments { get; init; }
        public int ActivePaymentCount { get; init; }
        public DateTime UpdatedAt { get; init; }
    }

    private sealed class DeveloperPaymentSnapshot
    {
        public Guid Id { get; init; }
        public Guid ContractId { get; init; }
        public string ProjectName { get; init; } = string.Empty;
        public string DeveloperName { get; init; } = string.Empty;
        public string ContractPaymentMode { get; init; } = string.Empty;
        public string? ContractCurrency { get; init; }
        public DateOnly PaymentDate { get; init; }
        public decimal Amount { get; init; }
        public string? Currency { get; init; }
        public string? AppliedCurrency { get; init; }
        public decimal? AppliedAmount { get; init; }
        public Guid? FinancialMovementId { get; init; }
        public Guid Version { get; init; }
        public bool IsActive { get; init; }
        public int PeriodYear { get; init; }
        public int PeriodMonth { get; init; }
        public string? Reference { get; init; }
        public string? Notes { get; init; }
        public string? MovementDescription { get; init; }
    }

    private Task<AiActionProposalDto> PrepareExtendedActionAsync(string toolName, AiExecutionContext actor, JsonObject args, DateTime now, CancellationToken ct) => toolName switch
    {
        "tasks.update" => PrepareTaskUpdateAsync(args, ct),
        "meetings.update" => PrepareMeetingUpdateAsync(actor, args, ct),
        "meetings.cancel" => PrepareMeetingCancelAsync(actor, args, ct),
        "finance.create_movement" => PrepareMovementAsync(actor, args, now, ct),
        "clients.create_prospect" => PrepareProspectAsync(args, ct),
        "clients.update_status" => PrepareClientStatusAsync(args, ct),
        "clients.update" => PrepareClientUpdateAsync(args, ct),
        "projects.create" => PrepareProjectCreateAsync(args, ct),
        "projects.update_status" => PrepareProjectStatusAsync(args, ct),
        "projects.update" => PrepareProjectUpdateAsync(args, ct),
        "projects.assign_developer" => PrepareProjectAssignDeveloperAsync(args, ct),
        "projects.unassign_developer" => PrepareProjectUnassignDeveloperAsync(args, ct),
        "developer_contracts.create" => PrepareDeveloperContractCreateAsync(args, now, ct),
        "developer_contracts.update" => PrepareDeveloperContractUpdateAsync(args, ct),
        "developer_contracts.cancel" => PrepareDeveloperContractCancelAsync(args, ct),
        "developer_payments.create" => PrepareDeveloperPaymentCreateAsync(args, now, ct),
        "developer_payments.update" => PrepareDeveloperPaymentUpdateAsync(args, ct),
        "developer_payments.cancel" => PrepareDeveloperPaymentCancelAsync(args, ct),
        "finance.settle_movement" => PrepareSettleMovementAsync(args, now, ct),
        "finance.update_movement" => PrepareMovementUpdateAsync(args, now, ct),
        "preferences.update" => PreparePreferencesAsync(actor, args, ct),
        _ => throw new AiToolRejectedException("La acción solicitada no está habilitada.")
    };

    private async Task<AiActionProposalDto> PreparePreferencesAsync(AiExecutionContext actor, JsonObject args, CancellationToken ct)
    {
        var current = await AiPreferencesService.LoadAsync(dbContext, actor.UserId, ct);
        var clear = GetBool(args, "clearNotes") ?? false;
        var requested = new AiUserPreferencesDto
        {
            PreferredCurrency = GetString(args, "preferredCurrency", 3) ?? current.PreferredCurrency,
            DefaultMeetingMinutes = GetInt(args, "defaultMeetingMinutes") ?? current.DefaultMeetingMinutes,
            DefaultTaskPriority = GetString(args, "defaultTaskPriority", 20) ?? current.DefaultTaskPriority,
            ResponseStyle = GetString(args, "responseStyle", 20) ?? current.ResponseStyle,
            DefaultScope = GetString(args, "defaultScope", 10) ?? current.DefaultScope,
            Notes = clear ? null : GetString(args, "notes", AiPreferenceRules.MaxNotesLength) ?? current.Notes
        };
        AiUserPreferencesDto normalized;
        try { normalized = AiPreferenceRules.Normalize(requested); }
        catch (ArgumentException exception) { throw new AiToolRejectedException(exception.Message); }

        var details = new List<AiActionDetailDto>();
        void Changed(string label, string? before, string? after)
        {
            if (!string.Equals(before, after, StringComparison.Ordinal)) details.Add(Detail(label, $"{before ?? "sin preferencia"} → {after ?? "sin preferencia"}"));
        }
        Changed("Moneda", current.PreferredCurrency, normalized.PreferredCurrency);
        Changed("Duración de reuniones", current.DefaultMeetingMinutes?.ToString(CultureInfo.InvariantCulture), normalized.DefaultMeetingMinutes?.ToString(CultureInfo.InvariantCulture));
        Changed("Prioridad de tareas", current.DefaultTaskPriority, normalized.DefaultTaskPriority);
        Changed("Estilo de respuesta", current.ResponseStyle, normalized.ResponseStyle);
        Changed("Alcance", current.DefaultScope, normalized.DefaultScope);
        Changed("Indicaciones", current.Notes, normalized.Notes);
        if (details.Count == 0) throw new AiToolRejectedException("Esas preferencias ya están guardadas.");

        var arguments = new JsonObject();
        if (normalized.PreferredCurrency is not null) arguments["preferredCurrency"] = normalized.PreferredCurrency;
        if (normalized.DefaultMeetingMinutes is not null) arguments["defaultMeetingMinutes"] = normalized.DefaultMeetingMinutes;
        if (normalized.DefaultTaskPriority is not null) arguments["defaultTaskPriority"] = normalized.DefaultTaskPriority;
        if (normalized.ResponseStyle is not null) arguments["responseStyle"] = normalized.ResponseStyle;
        if (normalized.DefaultScope is not null) arguments["defaultScope"] = normalized.DefaultScope;
        if (normalized.Notes is not null) arguments["notes"] = normalized.Notes;
        else arguments["clearNotes"] = true;
        return new AiActionProposalDto { ToolName = "preferences.update", Title = "Guardar preferencias", Summary = "Recordar estas preferencias para las próximas respuestas.", Details = details, Arguments = arguments };
    }

    private static JsonObject PreferencesSnapshot(AiUserPreferencesDto preferences) => new()
    {
        ["preferredCurrency"] = preferences.PreferredCurrency, ["defaultMeetingMinutes"] = preferences.DefaultMeetingMinutes,
        ["defaultTaskPriority"] = preferences.DefaultTaskPriority, ["responseStyle"] = preferences.ResponseStyle,
        ["defaultScope"] = preferences.DefaultScope, ["notes"] = preferences.Notes
    };

    private static AiUserPreferencesDto PreferencesFromSnapshot(JsonObject snapshot) => new()
    {
        PreferredCurrency = snapshot["preferredCurrency"]?.GetValue<string>(), DefaultMeetingMinutes = snapshot["defaultMeetingMinutes"]?.GetValue<int>(),
        DefaultTaskPriority = snapshot["defaultTaskPriority"]?.GetValue<string>(), ResponseStyle = snapshot["responseStyle"]?.GetValue<string>(),
        DefaultScope = snapshot["defaultScope"]?.GetValue<string>(), Notes = snapshot["notes"]?.GetValue<string>()
    };

    private async Task<AiActionProposalDto> PrepareTaskUpdateAsync(JsonObject args, CancellationToken ct)
    {
        var taskId = GetGuid(args, "taskId") ?? throw new AiToolRejectedException("Falta la tarea. Buscala con tasks.list.");
        var task = await dbContext.Tasks.AsNoTracking().Where(x => x.Id == taskId && x.Activo)
            .Select(x => new
            {
                x.Titulo, x.FechaInicio, x.FechaVencimiento, x.Prioridad, x.DeveloperId, x.ResponsableId, x.Estado,
                Developer = x.Developer != null ? x.Developer.FullName : null, Responsible = x.Responsable != null ? x.Responsable.FullName : null,
                Project = x.Proyecto != null ? x.Proyecto.Nombre : null
            }).SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("La tarea indicada no existe o no está activa. Buscala con tasks.list.");
        if (task.Estado is DomainTaskStatus.Finalizada or DomainTaskStatus.Cancelada)
            throw new AiToolRejectedException("La tarea está finalizada o cancelada; cambiá primero su estado.");

        var title = GetString(args, "title", 200)?.Trim();
        var startDate = GetDate(args, "startDate");
        var dueDate = GetDate(args, "dueDate");
        var priority = NormalizeOption(GetEnum(args, "priority", Priorities), Priorities);
        var developerId = GetGuid(args, "developerId");
        var responsibleUserId = GetGuid(args, "responsibleUserId");
        if (developerId.HasValue && responsibleUserId.HasValue)
            throw new AiToolRejectedException("Asigná la tarea a un desarrollador o a un usuario responsable, no a ambos.");
        if (title is not null && title.Length == 0) throw new AiToolRejectedException("El título no puede quedar vacío.");
        if (title is null && startDate is null && dueDate is null && priority is null && developerId is null && responsibleUserId is null)
            throw new AiToolRejectedException("Indicá qué querés cambiar de la tarea (fechas, prioridad, título o asignación).");

        var finalStart = startDate ?? task.FechaInicio;
        var finalDue = dueDate ?? task.FechaVencimiento;
        if (finalStart.HasValue && finalDue.HasValue && finalDue < finalStart)
            throw new AiToolRejectedException("La fecha de vencimiento no puede ser anterior a la fecha de inicio.");

        var details = new List<AiActionDetailDto> { Detail("Tarea", task.Titulo) };
        if (task.Project is not null) details.Add(Detail("Proyecto", task.Project));
        if (title is not null && title != task.Titulo) details.Add(Detail("Título", $"{task.Titulo} → {title}"));
        if (startDate.HasValue) details.Add(Detail("Inicio", $"{FormatOptionalDate(task.FechaInicio)} → {FormatDate(startDate.Value)}"));
        if (dueDate.HasValue) details.Add(Detail("Vence", $"{FormatOptionalDate(task.FechaVencimiento)} → {FormatDate(dueDate.Value)}"));
        if (priority is not null) details.Add(Detail("Prioridad", $"{task.Prioridad} → {priority}"));

        var currentAssignee = task.Developer ?? task.Responsible ?? "sin asignar";
        if (developerId.HasValue)
        {
            var name = await dbContext.Developers.AsNoTracking().Where(x => x.Id == developerId && x.Activo).Select(x => x.FullName).SingleOrDefaultAsync(ct)
                ?? throw new AiToolRejectedException("El desarrollador indicado no existe o no está activo. Buscalo con people.list.");
            details.Add(Detail("Asignada a", $"{currentAssignee} → {name}"));
        }
        else if (responsibleUserId.HasValue)
        {
            var name = await dbContext.Users.AsNoTracking().Where(x => x.Id == responsibleUserId && x.Activo).Select(x => x.FullName).SingleOrDefaultAsync(ct)
                ?? throw new AiToolRejectedException("El usuario responsable no existe o no está activo. Buscalo con people.list.");
            details.Add(Detail("Asignada a", $"{currentAssignee} → {name}"));
        }

        var normalized = new JsonObject { ["taskId"] = taskId.ToString() };
        if (title is not null) normalized["title"] = title;
        if (startDate.HasValue) normalized["startDate"] = startDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (dueDate.HasValue) normalized["dueDate"] = dueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (priority is not null) normalized["priority"] = priority;
        if (developerId.HasValue) normalized["developerId"] = developerId.Value.ToString();
        if (responsibleUserId.HasValue) normalized["responsibleUserId"] = responsibleUserId.Value.ToString();

        var verb = dueDate.HasValue || startDate.HasValue ? "Reprogramar" : developerId.HasValue || responsibleUserId.HasValue ? "Reasignar" : "Modificar";
        return new AiActionProposalDto
        {
            ToolName = "tasks.update",
            Title = $"{verb} tarea",
            Summary = $"{verb} la tarea «{task.Titulo}».",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareMeetingUpdateAsync(AiExecutionContext actor, JsonObject args, CancellationToken ct)
    {
        var meetingId = GetGuid(args, "meetingId") ?? throw new AiToolRejectedException("Falta la reunión. Buscala con meetings.list.");
        if (!IsAdministrator(actor) && await meetings.GetByIdAsync(actor.UserId, false, meetingId, ct) is null)
            throw new AiToolRejectedException("No tenés acceso a esa reunión.");
        var meeting = await dbContext.Meetings.AsNoTracking().Where(x => x.Id == meetingId && x.Activo)
            .Select(x => new { x.Titulo, x.Inicio, x.Fin, x.Estado, x.Ubicacion, Project = x.Proyecto != null ? x.Proyecto.Nombre : null }).SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("La reunión indicada no existe. Buscala con meetings.list.");
        if (meeting.Estado == MeetingStatus.Cancelada) throw new AiToolRejectedException("La reunión está cancelada.");

        var currentStart = ToLocal(meeting.Inicio);
        var currentEnd = ToLocal(meeting.Fin);
        var startsAt = GetLocalDateTime(args, "startsAt");
        var endsAt = GetLocalDateTime(args, "endsAt");
        var duration = GetInt(args, "durationMinutes");
        if (duration is < 15 or > 480) throw new AiToolRejectedException("La duración debe estar entre 15 y 480 minutos.");
        var title = GetString(args, "title", 200)?.Trim();
        var location = GetString(args, "location", 300)?.Trim();
        if (startsAt is null && endsAt is null && duration is null && title is null && location is null)
            throw new AiToolRejectedException("Indicá qué querés cambiar de la reunión (horario, duración, título o ubicación).");

        var newStart = startsAt ?? currentStart;
        var newEnd = endsAt ?? (duration.HasValue ? newStart.AddMinutes(duration.Value) : newStart + (currentEnd - currentStart));
        if (newEnd <= newStart) throw new AiToolRejectedException("La hora de finalización debe ser posterior al inicio.");
        if ((newEnd - newStart).TotalHours > 12) throw new AiToolRejectedException("La reunión no puede durar más de 12 horas.");

        var details = new List<AiActionDetailDto> { Detail("Reunión", meeting.Titulo) };
        if (meeting.Project is not null) details.Add(Detail("Proyecto", meeting.Project));
        if (newStart != currentStart || newEnd != currentEnd)
            details.Add(Detail("Horario", $"{FormatRange(currentStart, currentEnd)} → {FormatRange(newStart, newEnd)}"));
        if (title is not null && title != meeting.Titulo) details.Add(Detail("Título", $"{meeting.Titulo} → {title}"));
        if (location is not null) details.Add(Detail("Ubicación", location));

        var normalized = new JsonObject
        {
            ["meetingId"] = meetingId.ToString(),
            ["startsAt"] = newStart.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture),
            ["endsAt"] = newEnd.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture)
        };
        if (!string.IsNullOrWhiteSpace(title)) normalized["title"] = title;
        if (location is not null) normalized["location"] = location;
        return new AiActionProposalDto
        {
            ToolName = "meetings.update",
            Title = "Mover reunión",
            Summary = $"Pasar «{meeting.Titulo}» al {newStart.ToString("dddd d 'de' MMMM 'a las' HH:mm", Spanish)}.",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareMeetingCancelAsync(AiExecutionContext actor, JsonObject args, CancellationToken ct)
    {
        var meetingId = GetGuid(args, "meetingId") ?? throw new AiToolRejectedException("Falta la reunión. Buscala con meetings.list.");
        if (!IsAdministrator(actor) && await meetings.GetByIdAsync(actor.UserId, false, meetingId, ct) is null)
            throw new AiToolRejectedException("No tenés acceso a esa reunión.");
        var meeting = await dbContext.Meetings.AsNoTracking().Where(x => x.Id == meetingId && x.Activo)
            .Select(x => new { x.Titulo, x.Inicio, x.Fin, x.Estado, Project = x.Proyecto != null ? x.Proyecto.Nombre : null, Participants = x.Participantes.Count }).SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("La reunión indicada no existe. Buscala con meetings.list.");
        if (meeting.Estado == MeetingStatus.Cancelada) throw new AiToolRejectedException("La reunión ya está cancelada.");
        var details = new List<AiActionDetailDto> { Detail("Reunión", meeting.Titulo), Detail("Cuándo", FormatRange(ToLocal(meeting.Inicio), ToLocal(meeting.Fin))) };
        if (meeting.Project is not null) details.Add(Detail("Proyecto", meeting.Project));
        if (meeting.Participants > 0) details.Add(Detail("Participantes", meeting.Participants.ToString(CultureInfo.InvariantCulture)));
        return new AiActionProposalDto
        {
            ToolName = "meetings.cancel",
            Title = "Cancelar reunión",
            Summary = $"Cancelar «{meeting.Titulo}». Esta acción no se puede deshacer desde el asistente.",
            Details = details,
            Arguments = new JsonObject { ["meetingId"] = meetingId.ToString() }
        };
    }

    private async Task<AiActionProposalDto> PrepareMovementAsync(AiExecutionContext actor, JsonObject args, DateTime now, CancellationToken ct)
    {
        var type = NormalizeOption(GetEnum(args, "type", MovementTypes), MovementTypes) ?? throw new AiToolRejectedException("Indicá si es un ingreso o un egreso.");
        var amount = GetDecimal(args, "amount") ?? throw new AiToolRejectedException("Falta el monto.");
        if (amount <= 0 || amount > 1_000_000_000) throw new AiToolRejectedException("El monto debe ser mayor a cero.");
        var currency = NormalizeOption(GetEnum(args, "currency", CurrencyOptions), CurrencyOptions) ?? throw new AiToolRejectedException("Indicá la moneda (ARS o USD).");
        var description = GetString(args, "description", 300)?.Trim();
        if (string.IsNullOrWhiteSpace(description)) throw new AiToolRejectedException("Falta la descripción del movimiento.");
        var categoryName = GetString(args, "category", 100)?.Trim();
        var date = GetDate(args, "date") ?? LocalToday(now);
        var settled = GetBool(args, "settled") ?? false;
        var dueDate = GetDate(args, "dueDate");
        var clientId = GetGuid(args, "clientId");
        var scope = NormalizeOption(GetEnum(args, "scope", MovementScopes), MovementScopes);
        var projectId = GetGuid(args, "projectId");
        if (scope == "company")
        {
            if (projectId.HasValue) throw new AiToolRejectedException("Un movimiento general de Kodvian no puede tener proyecto.");
            projectId = null;
        }
        else if (!projectId.HasValue)
        {
            projectId = actor.RequestContext?.ProjectId;
        }
        if (type == "Ingreso" && !projectId.HasValue)
            throw new AiToolRejectedException("Todo ingreso operativo debe indicar el proyecto del que proviene.");
        if (type == "Ingreso" && scope == "company")
            throw new AiToolRejectedException("Un ingreso operativo debe asociarse a un proyecto, no al alcance general de Kodvian.");
        if (settled && date > LocalToday(now)) throw new AiToolRejectedException("Un cobro o pago ya realizado no puede tener fecha futura.");
        if (dueDate.HasValue && dueDate < date) throw new AiToolRejectedException("El vencimiento no puede ser anterior a la fecha del movimiento.");

        var parsedType = Enum.Parse<FinancialMovementType>(type);
        var categories = await dbContext.FinancialCategories.AsNoTracking().Where(x => x.Activo && x.IsActive && x.MovementType == parsedType)
            .OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(ct);
        var available = string.Join(", ", categories.Select(x => x.Name));
        if (string.IsNullOrWhiteSpace(categoryName))
            throw new AiToolRejectedException($"Falta la categoría. Opciones para {type.ToLowerInvariant()}: {available}.");
        var matches = categories.Where(x => string.Equals(x.Name, categoryName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches = categories.Where(x => x.Name.Contains(categoryName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1)
            throw new AiToolRejectedException(matches.Count == 0
                ? $"No encontré la categoría «{categoryName}». Opciones para {type.ToLowerInvariant()}: {available}."
                : $"La categoría «{categoryName}» es ambigua: {string.Join(", ", matches.Select(x => x.Name))}.");
        var category = matches[0];

        var details = new List<AiActionDetailDto>
        {
            Detail("Tipo", type), Detail("Monto", $"{currency} {amount.ToString("N2", Spanish)}"), Detail("Categoría", category.Name),
            Detail("Fecha", FormatDate(date)), Detail("Estado", settled ? (parsedType == FinancialMovementType.Ingreso ? "Cobrado" : "Pagado") : "Pendiente")
        };
        if (dueDate.HasValue) details.Add(Detail("Vence", FormatDate(dueDate.Value)));
        if (clientId.HasValue)
            details.Add(Detail("Cliente", await dbContext.Clients.AsNoTracking().Where(x => x.Id == clientId).Select(x => x.CommercialName).SingleOrDefaultAsync(ct)
                ?? throw new AiToolRejectedException("El cliente indicado no existe. Buscalo con clients.list.")));
        if (projectId.HasValue)
            details.Add(Detail("Proyecto", await dbContext.Projects.AsNoTracking().Where(x => x.Id == projectId && x.Activo && x.Estado != ProjectStatus.Cancelado).Select(x => x.Nombre).SingleOrDefaultAsync(ct)
                ?? throw new AiToolRejectedException("El proyecto indicado no existe. Buscalo con projects.list.")));
        else
            details.Add(Detail("Alcance", "Kodvian general"));

        var normalized = new JsonObject
        {
            ["type"] = type, ["amount"] = amount, ["currency"] = currency, ["description"] = description, ["category"] = category.Name,
            ["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["settled"] = settled,
            ["scope"] = projectId.HasValue ? "project" : "company"
        };
        if (dueDate.HasValue) normalized["dueDate"] = dueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (clientId.HasValue) normalized["clientId"] = clientId.Value.ToString();
        if (projectId.HasValue) normalized["projectId"] = projectId.Value.ToString();
        return new AiActionProposalDto
        {
            ToolName = "finance.create_movement",
            Title = parsedType == FinancialMovementType.Ingreso ? "Registrar ingreso" : "Registrar gasto",
            Summary = $"Registrar {(parsedType == FinancialMovementType.Ingreso ? "un ingreso" : "un gasto")} de {currency} {amount.ToString("N2", Spanish)}: {description}.",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareProspectAsync(JsonObject args, CancellationToken ct)
    {
        var name = GetString(args, "name", 160)?.Trim();
        if (string.IsNullOrWhiteSpace(name)) throw new AiToolRejectedException("Falta el nombre comercial del prospecto.");
        var serviceType = GetString(args, "serviceType", 120)?.Trim();
        var lowered = name.ToLower();
        var existing = await dbContext.Clients.AsNoTracking().Where(x => x.CommercialName.ToLower() == lowered).Select(x => x.CommercialName).FirstOrDefaultAsync(ct);
        if (existing is not null) throw new AiToolRejectedException($"Ya existe un cliente llamado «{existing}». Buscalo con clients.list.");
        var details = new List<AiActionDetailDto> { Detail("Nombre", name), Detail("Estado", "Prospecto") };
        if (!string.IsNullOrWhiteSpace(serviceType)) details.Add(Detail("Servicio", serviceType));
        var normalized = new JsonObject { ["name"] = name };
        if (!string.IsNullOrWhiteSpace(serviceType)) normalized["serviceType"] = serviceType;
        return new AiActionProposalDto
        {
            ToolName = "clients.create_prospect",
            Title = "Crear prospecto",
            Summary = $"Crear el cliente prospecto «{name}».",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareTaskDeleteAsync(JsonObject args, CancellationToken ct)
    {
        var taskId = GetGuid(args, "taskId") ?? throw new AiToolRejectedException("Falta la tarea. Buscala con tasks.list.");
        var task = await dbContext.Tasks.AsNoTracking()
            .Where(x => x.Id == taskId && x.Activo)
            .Select(x => new
            {
                x.Titulo,
                x.Estado,
                ProjectName = x.Proyecto != null ? x.Proyecto.Nombre : null
            })
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("La tarea indicada no existe o ya fue eliminada.");

        if (task.Estado != DomainTaskStatus.Cancelada)
            throw new AiToolRejectedException("Solo se pueden eliminar tareas canceladas. Cancelala primero con tasks.update_status y confirmá cada acción por separado.");

        var details = new List<AiActionDetailDto>
        {
            Detail("Tarea", task.Titulo),
            Detail("Estado", StatusLabel(task.Estado.ToString()))
        };
        if (task.ProjectName is not null) details.Add(Detail("Proyecto", task.ProjectName));

        return new AiActionProposalDto
        {
            ToolName = "tasks.delete",
            Title = "Eliminar tarea",
            Summary = $"Eliminar definitivamente la tarea «{task.Titulo}». Esta acción no se puede deshacer.",
            Details = details,
            Arguments = new JsonObject { ["taskId"] = taskId.ToString() }
        };
    }

    private async Task<AiActionProposalDto> PrepareClientStatusAsync(JsonObject args, CancellationToken ct)
    {
        var clientId = GetGuid(args, "clientId") ?? throw new AiToolRejectedException("Falta el cliente. Buscalo con clients.list.");
        var status = NormalizeOption(GetEnum(args, "status", ClientStatuses), ClientStatuses) ?? throw new AiToolRejectedException("Falta el estado nuevo.");
        var client = await dbContext.Clients.AsNoTracking()
            .Where(x => x.Id == clientId && x.Activo)
            .Select(x => new { x.CommercialName, CurrentStatus = x.Status.ToString() })
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El cliente indicado no existe o no está activo. Buscalo con clients.list.");
        if (string.Equals(client.CurrentStatus, status, StringComparison.OrdinalIgnoreCase))
            throw new AiToolRejectedException($"El cliente «{client.CommercialName}» ya está en estado {status}.");

        return new AiActionProposalDto
        {
            ToolName = "clients.update_status",
            Title = "Cambiar estado de cliente",
            Summary = $"Pasar «{client.CommercialName}» de {client.CurrentStatus} a {status}.",
            Details =
            [
                Detail("Cliente", client.CommercialName),
                Detail("Estado actual", client.CurrentStatus),
                Detail("Estado nuevo", status)
            ],
            Arguments = new JsonObject { ["clientId"] = clientId.ToString(), ["status"] = status }
        };
    }

    private async Task<AiActionProposalDto> PrepareClientUpdateAsync(JsonObject args, CancellationToken ct)
    {
        var clientId = GetGuid(args, "clientId") ?? throw new AiToolRejectedException("Falta el cliente. Buscalo con clients.list.");
        var current = await clients.GetByIdAsync(clientId, ct)
            ?? throw new AiToolRejectedException("El cliente indicado no existe. Buscalo con clients.list.");
        var expectedUpdatedAt = GetExpectedUpdatedAt(args, "expectedUpdatedAt");
        var currentUpdatedAt = current.UpdatedAt ?? current.CreatedAt;
        if (expectedUpdatedAt.HasValue && !SameTimestamp(expectedUpdatedAt.Value, currentUpdatedAt))
            throw new AiToolRejectedException("El cliente cambió desde que preparé la propuesta. Volvé a consultarlo.");

        var commercialNameSpecified = HasArgument(args, "commercialName");
        var commercialName = GetString(args, "commercialName", 160);
        if (commercialNameSpecified)
        {
            commercialName = commercialName?.Trim();
            if (string.IsNullOrWhiteSpace(commercialName)) throw new AiToolRejectedException("El nombre comercial no puede quedar vacío.");
        }
        var legalName = GetString(args, "legalName", 200);
        var taxId = GetString(args, "taxId", 50);
        var contactName = GetString(args, "contactName", 160);
        var contactEmail = GetString(args, "contactEmail", 200);
        var contactPhone = GetString(args, "contactPhone", 60);
        var address = GetString(args, "address", 250);
        var city = GetString(args, "city", 100);
        var province = GetString(args, "province", 100);
        var country = GetString(args, "country", 100);
        var status = NormalizeOption(GetEnum(args, "status", ClientStatuses), ClientStatuses);
        var serviceType = GetString(args, "serviceType", 120);
        var monthlyAmount = GetDecimal(args, "monthlyAmount");
        var billingDay = GetInt(args, "billingDay");
        var notes = GetString(args, "notes", 2000);
        var isActive = GetBool(args, "isActive");
        var monthlyAmountSpecified = HasArgument(args, "monthlyAmount");
        var billingDaySpecified = HasArgument(args, "billingDay");
        var isActiveSpecified = HasArgument(args, "isActive");
        if (isActiveSpecified && !isActive.HasValue)
            throw new AiToolRejectedException("El parámetro isActive no es válido.");
        if (monthlyAmount is < 0 or > 1_000_000_000_000m) throw new AiToolRejectedException("El monto mensual no puede ser negativo.");
        if (billingDay is < 1 or > 31) throw new AiToolRejectedException("El día de cobro debe estar entre 1 y 31.");
        if (contactEmail is not null)
        {
            try { _ = new MailAddress(contactEmail); }
            catch { throw new AiToolRejectedException("El correo electrónico del cliente no es válido."); }
        }

        var changed = commercialNameSpecified && !string.Equals(commercialName, current.CommercialName, StringComparison.Ordinal)
            || HasTextPropertyChange(args, "legalName", legalName, current.LegalName)
            || HasTextPropertyChange(args, "taxId", taxId, current.TaxId)
            || HasTextPropertyChange(args, "contactName", contactName, current.ContactName)
            || HasTextPropertyChange(args, "contactEmail", contactEmail, current.ContactEmail, lower: true)
            || HasTextPropertyChange(args, "contactPhone", contactPhone, current.ContactPhone)
            || HasTextPropertyChange(args, "address", address, current.Address)
            || HasTextPropertyChange(args, "city", city, current.City)
            || HasTextPropertyChange(args, "province", province, current.Province)
            || HasTextPropertyChange(args, "country", country, current.Country)
            || status is not null && !string.Equals(status, current.Status, StringComparison.Ordinal)
            || HasTextPropertyChange(args, "serviceType", serviceType, current.ServiceType)
            || monthlyAmountSpecified && monthlyAmount != current.MonthlyAmount
            || billingDaySpecified && billingDay != current.BillingDay
            || HasTextPropertyChange(args, "notes", notes, current.Notes)
            || isActiveSpecified && isActive!.Value != current.IsActive;
        if (!changed) throw new AiToolRejectedException("El cliente ya tiene esos valores.");

        var details = new List<AiActionDetailDto> { Detail("Cliente", current.CommercialName) };
        AddClientTextDetail(details, "Nombre comercial", commercialNameSpecified, commercialName, current.CommercialName);
        AddClientTextDetail(details, "Razón legal", HasArgument(args, "legalName"), legalName, current.LegalName, sensitive: true);
        AddClientTextDetail(details, "Identificación fiscal", HasArgument(args, "taxId"), taxId, current.TaxId, sensitive: true);
        AddClientTextDetail(details, "Contacto", HasArgument(args, "contactName"), contactName, current.ContactName);
        AddClientTextDetail(details, "Correo", HasArgument(args, "contactEmail"), contactEmail, current.ContactEmail, sensitive: true);
        AddClientTextDetail(details, "Teléfono", HasArgument(args, "contactPhone"), contactPhone, current.ContactPhone, sensitive: true);
        AddClientTextDetail(details, "Dirección", HasArgument(args, "address"), address, current.Address, sensitive: true);
        AddClientTextDetail(details, "Ciudad", HasArgument(args, "city"), city, current.City);
        AddClientTextDetail(details, "Provincia", HasArgument(args, "province"), province, current.Province);
        AddClientTextDetail(details, "País", HasArgument(args, "country"), country, current.Country);
        if (status is not null && !string.Equals(status, current.Status, StringComparison.Ordinal))
            details.Add(Detail("Estado", $"{current.Status} → {status}"));
        AddClientTextDetail(details, "Servicio", HasArgument(args, "serviceType"), serviceType, current.ServiceType);
        if (monthlyAmountSpecified && monthlyAmount != current.MonthlyAmount)
            details.Add(Detail("Monto mensual", $"{current.MonthlyAmount?.ToString("N2", Spanish) ?? "sin monto"} → {monthlyAmount?.ToString("N2", Spanish) ?? "sin monto"}"));
        if (billingDaySpecified && billingDay != current.BillingDay)
            details.Add(Detail("Día de cobro", $"{current.BillingDay?.ToString(CultureInfo.InvariantCulture) ?? "sin día"} → {billingDay?.ToString(CultureInfo.InvariantCulture) ?? "sin día"}"));
        if (HasTextPropertyChange(args, "notes", notes, current.Notes)) details.Add(Detail("Notas", notes is null ? "Quitar" : "Actualizar notas"));
        if (isActiveSpecified && isActive!.Value != current.IsActive)
            details.Add(Detail("Activo", $"{(current.IsActive ? "sí" : "no")} → {(isActive.Value ? "sí" : "no")}"));

        var normalized = new JsonObject
        {
            ["clientId"] = clientId.ToString(),
            ["expectedUpdatedAt"] = currentUpdatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        };
        CopyOptionalString(args, normalized, "commercialName", 160);
        CopyOptionalString(args, normalized, "legalName", 200);
        CopyOptionalString(args, normalized, "taxId", 50);
        CopyOptionalString(args, normalized, "contactName", 160);
        CopyOptionalString(args, normalized, "contactEmail", 200);
        CopyOptionalString(args, normalized, "contactPhone", 60);
        CopyOptionalString(args, normalized, "address", 250);
        CopyOptionalString(args, normalized, "city", 100);
        CopyOptionalString(args, normalized, "province", 100);
        CopyOptionalString(args, normalized, "country", 100);
        CopyOptionalString(args, normalized, "serviceType", 120);
        CopyOptionalString(args, normalized, "notes", 2000);
        if (status is not null) normalized["status"] = status;
        if (monthlyAmountSpecified) normalized["monthlyAmount"] = monthlyAmount;
        if (billingDaySpecified) normalized["billingDay"] = billingDay;
        if (isActiveSpecified) normalized["isActive"] = isActive!.Value;

        return new AiActionProposalDto
        {
            ToolName = "clients.update",
            Title = "Actualizar cliente",
            Summary = $"Actualizar la ficha de «{current.CommercialName}».",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareProjectCreateAsync(JsonObject args, CancellationToken ct)
    {
        var clientId = GetGuid(args, "clientId") ?? throw new AiToolRejectedException("Falta el cliente. Buscalo con clients.list.");
        var name = GetString(args, "name", 200)?.Trim();
        if (string.IsNullOrWhiteSpace(name)) throw new AiToolRejectedException("Falta el nombre del proyecto.");
        var client = await dbContext.Clients.AsNoTracking()
            .Where(x => x.Id == clientId && x.Activo)
            .Select(x => x.CommercialName)
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El cliente indicado no existe o no está activo. Buscalo con clients.list.");

        var description = GetString(args, "description", 2000)?.Trim();
        var responsibleId = GetGuid(args, "responsibleUserId");
        var status = NormalizeOption(GetEnum(args, "status", ProjectStatuses), ProjectStatuses) ?? "Planificacion";
        var priority = NormalizeOption(GetEnum(args, "priority", ProjectPriorities), ProjectPriorities) ?? "Media";
        var startDate = GetDate(args, "startDate");
        var deliveryDate = GetDate(args, "estimatedDeliveryDate");
        var closingDate = GetDate(args, "closingDate");
        var budget = GetDecimal(args, "budget");
        var progress = GetInt(args, "progressPercentage") ?? 0;
        if (progress is < 0 or > 100) throw new AiToolRejectedException("El avance debe estar entre 0 y 100.");
        if (startDate.HasValue && deliveryDate.HasValue && deliveryDate < startDate)
            throw new AiToolRejectedException("La fecha de entrega no puede ser anterior al inicio.");
        if (deliveryDate.HasValue && closingDate.HasValue && closingDate < deliveryDate)
            throw new AiToolRejectedException("La fecha de cierre no puede ser anterior a la entrega estimada.");
        if (responsibleId.HasValue)
        {
            var responsibleExists = await dbContext.Users.AnyAsync(x => x.Id == responsibleId && x.Activo && x.DeveloperId != null
                && x.UserRoles.Any(r => r.Role.Name == RoleNames.Analyst && r.Role.Activo), ct);
            if (!responsibleExists) throw new AiToolRejectedException("El analista indicado no existe, no está activo o no tiene perfil válido. Buscalo con people.list.");
        }

        var details = new List<AiActionDetailDto>
        {
            Detail("Proyecto", name), Detail("Cliente", client), Detail("Estado", status), Detail("Prioridad", priority),
            Detail("Avance", $"{progress}%")
        };
        if (responsibleId.HasValue)
            details.Add(Detail("Analista", await dbContext.Users.AsNoTracking().Where(x => x.Id == responsibleId).Select(x => x.FullName).SingleAsync(ct)));
        if (budget.HasValue) details.Add(Detail("Presupuesto", budget.Value.ToString("N2", Spanish)));
        if (startDate.HasValue) details.Add(Detail("Inicio", FormatDate(startDate.Value)));
        if (deliveryDate.HasValue) details.Add(Detail("Entrega estimada", FormatDate(deliveryDate.Value)));

        var normalized = new JsonObject
        {
            ["clientId"] = clientId.ToString(), ["name"] = name, ["status"] = status, ["priority"] = priority,
            ["progressPercentage"] = progress
        };
        if (!string.IsNullOrWhiteSpace(description)) normalized["description"] = description;
        if (responsibleId.HasValue) normalized["responsibleUserId"] = responsibleId.Value.ToString();
        if (startDate.HasValue) normalized["startDate"] = startDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (deliveryDate.HasValue) normalized["estimatedDeliveryDate"] = deliveryDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (closingDate.HasValue) normalized["closingDate"] = closingDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (budget.HasValue) normalized["budget"] = budget.Value;

        return new AiActionProposalDto
        {
            ToolName = "projects.create",
            Title = "Crear proyecto",
            Summary = $"Crear el proyecto «{name}» para {client}.",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareProjectStatusAsync(JsonObject args, CancellationToken ct)
    {
        var projectId = GetGuid(args, "projectId") ?? throw new AiToolRejectedException("Falta el proyecto. Buscalo con projects.list.");
        var status = NormalizeOption(GetEnum(args, "status", ProjectStatuses), ProjectStatuses);
        var progress = GetInt(args, "progressPercentage");
        if (status is null && !progress.HasValue) throw new AiToolRejectedException("Indicá el nuevo estado o porcentaje de avance.");
        if (progress is < 0 or > 100) throw new AiToolRejectedException("El avance debe estar entre 0 y 100.");

        var project = await projects.GetByIdAsync(projectId, ct)
            ?? throw new AiToolRejectedException("El proyecto indicado no existe. Buscalo con projects.list.");
        var nextStatus = status ?? project.Status;
        var nextProgress = progress ?? project.ProgressPercentage;
        if (string.Equals(project.Status, nextStatus, StringComparison.OrdinalIgnoreCase) && project.ProgressPercentage == nextProgress)
            throw new AiToolRejectedException("El proyecto ya tiene esos valores.");

        return new AiActionProposalDto
        {
            ToolName = "projects.update_status",
            Title = "Actualizar proyecto",
            Summary = $"Actualizar «{project.Name}»" + (status is not null ? $" a {nextStatus}" : string.Empty) + (progress.HasValue ? $" con {nextProgress}% de avance." : "."),
            Details =
            [
                Detail("Proyecto", project.Name),
                Detail("Estado", $"{project.Status} → {nextStatus}"),
                Detail("Avance", $"{project.ProgressPercentage}% → {nextProgress}%")
            ],
            Arguments = new JsonObject
            {
                ["projectId"] = projectId.ToString(),
                ["status"] = nextStatus,
                ["progressPercentage"] = nextProgress
            }
        };
    }

    private async Task<AiActionProposalDto> PrepareProjectUpdateAsync(JsonObject args, CancellationToken ct)
    {
        var projectId = GetGuid(args, "projectId") ?? throw new AiToolRejectedException("Falta el proyecto. Buscalo con projects.list.");
        var current = await projects.GetByIdAsync(projectId, ct)
            ?? throw new AiToolRejectedException("El proyecto indicado no existe. Buscalo con projects.list.");
        var expectedUpdatedAt = GetExpectedUpdatedAt(args, "expectedUpdatedAt");
        var currentUpdatedAt = current.UpdatedAt ?? current.CreatedAt;
        if (expectedUpdatedAt.HasValue && !SameTimestamp(expectedUpdatedAt.Value, currentUpdatedAt))
            throw new AiToolRejectedException("El proyecto cambió desde que preparé la propuesta. Volvé a consultarlo.");

        var clientId = GetGuid(args, "clientId");
        var name = GetString(args, "name", 200);
        if (name is not null)
        {
            name = name.Trim();
            if (string.IsNullOrWhiteSpace(name)) throw new AiToolRejectedException("El nombre del proyecto no puede quedar vacío.");
        }
        var descriptionSpecified = HasArgument(args, "description");
        var description = NormalizeOptionalText(GetString(args, "description", 2000));
        var clearDescription = GetBool(args, "clearDescription") ?? false;
        if (clearDescription && description is not null)
            throw new AiToolRejectedException("Indicá una descripción o pedí quitarla, no ambas.");
        if (descriptionSpecified && description is null) clearDescription = true;
        var calendarColor = GetString(args, "calendarColor", 20);
        if (calendarColor is not null)
        {
            calendarColor = calendarColor.Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(calendarColor, "^#[0-9A-Fa-f]{6}$"))
                throw new AiToolRejectedException("El color de calendario debe tener formato #RRGGBB.");
        }
        var responsibleId = GetGuid(args, "responsibleUserId");
        var clearResponsible = GetBool(args, "clearResponsible") ?? false;
        if (clearResponsible && responsibleId.HasValue)
            throw new AiToolRejectedException("Indicá un analista o pedí quitarlo, no ambas cosas.");
        var status = NormalizeOption(GetEnum(args, "status", ProjectStatuses), ProjectStatuses);
        var priority = NormalizeOption(GetEnum(args, "priority", ProjectPriorities), ProjectPriorities);
        var startDate = GetDate(args, "startDate");
        var deliveryDate = GetDate(args, "estimatedDeliveryDate");
        var closingDate = GetDate(args, "closingDate");
        var budget = GetDecimal(args, "budget");
        var progress = GetInt(args, "progressPercentage");
        var isActive = GetBool(args, "isActive");
        if (budget is < 0 or > 1_000_000_000_000m) throw new AiToolRejectedException("El presupuesto debe estar entre cero y el máximo permitido.");
        if (progress is < 0 or > 100) throw new AiToolRejectedException("El avance debe estar entre 0 y 100.");

        string? clientName = null;
        if (clientId.HasValue)
        {
            clientName = await dbContext.Clients.AsNoTracking()
                .Where(x => x.Id == clientId && x.Activo)
                .Select(x => x.CommercialName)
                .SingleOrDefaultAsync(ct)
                ?? throw new AiToolRejectedException("El cliente indicado no existe o no está activo. Buscalo con clients.list.");
        }
        string? responsibleName = null;
        if (responsibleId.HasValue)
        {
            responsibleName = await dbContext.Users.AsNoTracking()
                .Where(x => x.Id == responsibleId && x.Activo && x.DeveloperId != null
                    && x.UserRoles.Any(r => r.Role.Name == RoleNames.Analyst && r.Role.Activo))
                .Select(x => x.FullName)
                .SingleOrDefaultAsync(ct)
                ?? throw new AiToolRejectedException("El analista indicado no existe, no está activo o no tiene perfil válido. Buscalo con people.list.");
        }

        var nextStartDate = startDate ?? current.StartDate;
        var nextDeliveryDate = deliveryDate ?? current.EstimatedDeliveryDate;
        var nextClosingDate = closingDate ?? current.ClosingDate;
        if (nextStartDate.HasValue && nextDeliveryDate.HasValue && nextDeliveryDate < nextStartDate)
            throw new AiToolRejectedException("La fecha estimada de entrega no puede ser anterior al inicio.");
        if (nextStartDate.HasValue && nextClosingDate.HasValue && nextClosingDate < nextStartDate)
            throw new AiToolRejectedException("La fecha de cierre no puede ser anterior al inicio.");

        var changed = clientId.HasValue && clientId.Value != current.ClientId
            || name is not null && !string.Equals(name, current.Name, StringComparison.Ordinal)
            || clearDescription && current.Description is not null
            || descriptionSpecified && !string.Equals(description, current.Description, StringComparison.Ordinal)
            || calendarColor is not null && !string.Equals(calendarColor, current.CalendarColor, StringComparison.OrdinalIgnoreCase)
            || clearResponsible && current.ResponsibleId.HasValue
            || responsibleId.HasValue && responsibleId.Value != current.ResponsibleId
            || status is not null && !string.Equals(status, current.Status, StringComparison.Ordinal)
            || priority is not null && !string.Equals(priority, current.Priority, StringComparison.Ordinal)
            || startDate.HasValue && startDate.Value != current.StartDate
            || deliveryDate.HasValue && deliveryDate.Value != current.EstimatedDeliveryDate
            || closingDate.HasValue && closingDate.Value != current.ClosingDate
            || budget.HasValue && budget.Value != current.Budget
            || progress.HasValue && progress.Value != current.ProgressPercentage
            || isActive.HasValue && isActive.Value != current.IsActive;
        if (!changed) throw new AiToolRejectedException("El proyecto ya tiene esos valores.");

        var details = new List<AiActionDetailDto> { Detail("Proyecto", current.Name) };
        if (clientId.HasValue && clientId.Value != current.ClientId) details.Add(Detail("Cliente", clientName!));
        if (name is not null && !string.Equals(name, current.Name, StringComparison.Ordinal))
            details.Add(Detail("Nombre", $"{current.Name} → {name}"));
        if (clearDescription && current.Description is not null) details.Add(Detail("Descripción", "Quitar"));
        else if (descriptionSpecified && !string.Equals(description, current.Description, StringComparison.Ordinal))
            details.Add(Detail("Descripción", "Actualizar"));
        if (calendarColor is not null && !string.Equals(calendarColor, current.CalendarColor, StringComparison.OrdinalIgnoreCase))
            details.Add(Detail("Color", $"{current.CalendarColor} → {calendarColor}"));
        if (clearResponsible && current.ResponsibleId.HasValue) details.Add(Detail("Analista", "Quitar"));
        else if (responsibleId.HasValue && responsibleId.Value != current.ResponsibleId) details.Add(Detail("Analista", responsibleName!));
        if (status is not null && !string.Equals(status, current.Status, StringComparison.Ordinal))
            details.Add(Detail("Estado", $"{current.Status} → {status}"));
        if (priority is not null && !string.Equals(priority, current.Priority, StringComparison.Ordinal))
            details.Add(Detail("Prioridad", $"{current.Priority} → {priority}"));
        if (startDate.HasValue && startDate.Value != current.StartDate) details.Add(Detail("Inicio", $"{FormatOptionalDate(current.StartDate)} → {FormatDate(startDate.Value)}"));
        if (deliveryDate.HasValue && deliveryDate.Value != current.EstimatedDeliveryDate) details.Add(Detail("Entrega", $"{FormatOptionalDate(current.EstimatedDeliveryDate)} → {FormatDate(deliveryDate.Value)}"));
        if (closingDate.HasValue && closingDate.Value != current.ClosingDate) details.Add(Detail("Cierre", $"{FormatOptionalDate(current.ClosingDate)} → {FormatDate(closingDate.Value)}"));
        if (budget.HasValue && budget.Value != current.Budget) details.Add(Detail("Presupuesto", $"{current.Budget?.ToString("N2", Spanish) ?? "sin presupuesto"} → {budget.Value.ToString("N2", Spanish)}"));
        if (progress.HasValue && progress.Value != current.ProgressPercentage) details.Add(Detail("Avance", $"{current.ProgressPercentage}% → {progress.Value}%"));
        if (isActive.HasValue && isActive.Value != current.IsActive) details.Add(Detail("Activo", $"{(current.IsActive ? "sí" : "no")} → {(isActive.Value ? "sí" : "no")}"));

        var normalized = new JsonObject
        {
            ["projectId"] = projectId.ToString(),
            ["expectedUpdatedAt"] = currentUpdatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        };
        if (clientId.HasValue) normalized["clientId"] = clientId.Value.ToString();
        if (name is not null) normalized["name"] = name;
        if (clearDescription) normalized["clearDescription"] = true;
        else if (descriptionSpecified) normalized["description"] = description;
        if (calendarColor is not null) normalized["calendarColor"] = calendarColor;
        if (clearResponsible) normalized["clearResponsible"] = true;
        else if (responsibleId.HasValue) normalized["responsibleUserId"] = responsibleId.Value.ToString();
        if (status is not null) normalized["status"] = status;
        if (priority is not null) normalized["priority"] = priority;
        if (startDate.HasValue) normalized["startDate"] = startDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (deliveryDate.HasValue) normalized["estimatedDeliveryDate"] = deliveryDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (closingDate.HasValue) normalized["closingDate"] = closingDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (budget.HasValue) normalized["budget"] = budget.Value;
        if (progress.HasValue) normalized["progressPercentage"] = progress.Value;
        if (isActive.HasValue) normalized["isActive"] = isActive.Value;

        return new AiActionProposalDto
        {
            ToolName = "projects.update",
            Title = "Actualizar proyecto",
            Summary = $"Actualizar la ficha de «{current.Name}».",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareProjectAssignDeveloperAsync(JsonObject args, CancellationToken ct)
    {
        var projectId = GetGuid(args, "projectId") ?? throw new AiToolRejectedException("Falta el proyecto. Buscalo con projects.list.");
        var developerId = GetGuid(args, "developerId") ?? throw new AiToolRejectedException("Falta el desarrollador. Buscalo con people.list.");
        var project = await dbContext.Projects.AsNoTracking()
            .Where(x => x.Id == projectId && x.Activo && x.Estado != ProjectStatus.Cancelado)
            .Select(x => x.Nombre)
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El proyecto indicado no existe, está inactivo o cancelado.");
        var developer = await dbContext.Developers.AsNoTracking()
            .Where(x => x.Id == developerId && x.Activo
                && (!x.Users.Any() || x.Users.Any(u => u.UserRoles.Any(r => r.Role.Activo && r.Role.Name == RoleNames.Developer))))
            .Select(x => x.FullName)
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El desarrollador indicado no existe, no está activo o no tiene un perfil válido. Buscalo con people.list.");
        var existing = await dbContext.ProjectDeveloperAssignments.AsNoTracking()
            .Where(x => x.ProjectId == projectId && x.DeveloperId == developerId)
            .Select(x => new { x.Activo })
            .SingleOrDefaultAsync(ct);
        if (existing?.Activo == true)
            throw new AiToolRejectedException($"«{developer}» ya está asignado al proyecto «{project}».");

        var notes = GetString(args, "notes", 1000)?.Trim();
        var action = existing is null ? "Asignar" : "Reactivar la asignación de";
        var details = new List<AiActionDetailDto>
        {
            Detail("Proyecto", project),
            Detail("Desarrollador", developer)
        };
        if (!string.IsNullOrWhiteSpace(notes)) details.Add(Detail("Notas", notes));

        var normalized = new JsonObject { ["projectId"] = projectId.ToString(), ["developerId"] = developerId.ToString() };
        if (!string.IsNullOrWhiteSpace(notes)) normalized["notes"] = notes;
        return new AiActionProposalDto
        {
            ToolName = "projects.assign_developer",
            Title = "Asignar desarrollador",
            Summary = $"{action} «{developer}» al proyecto «{project}».",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareProjectUnassignDeveloperAsync(JsonObject args, CancellationToken ct)
    {
        var projectId = GetGuid(args, "projectId") ?? throw new AiToolRejectedException("Falta el proyecto. Buscalo con projects.list.");
        var developerId = GetGuid(args, "developerId") ?? throw new AiToolRejectedException("Falta el desarrollador. Buscalo con people.list.");
        var assignment = await dbContext.ProjectDeveloperAssignments.AsNoTracking()
            .Where(x => x.ProjectId == projectId && x.DeveloperId == developerId && x.Activo && x.Project != null && x.Project.Activo
                && x.Project.Estado != ProjectStatus.Cancelado)
            .Select(x => new
            {
                x.Id,
                ProjectName = x.Project!.Nombre,
                DeveloperName = x.Developer != null ? x.Developer.FullName : string.Empty
            })
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("No encontré una asignación activa con ese proyecto y desarrollador.");

        return new AiActionProposalDto
        {
            ToolName = "projects.unassign_developer",
            Title = "Quitar desarrollador",
            Summary = $"Quitar a «{assignment.DeveloperName}» del proyecto «{assignment.ProjectName}».",
            Details =
            [
                Detail("Proyecto", assignment.ProjectName),
                Detail("Desarrollador", assignment.DeveloperName)
            ],
            Arguments = new JsonObject { ["projectId"] = projectId.ToString(), ["developerId"] = developerId.ToString() }
        };
    }

    private async Task<AiActionProposalDto> PrepareDeveloperContractCreateAsync(JsonObject args, DateTime now, CancellationToken ct)
    {
        var projectId = GetGuid(args, "projectId") ?? throw new AiToolRejectedException("Falta el proyecto. Buscalo con projects.list.");
        var developerId = GetGuid(args, "developerId") ?? throw new AiToolRejectedException("Falta el desarrollador. Buscalo con people.list.");
        var project = await dbContext.Projects.AsNoTracking()
            .Where(x => x.Id == projectId && x.Activo && x.Estado != ProjectStatus.Cancelado)
            .Select(x => new { x.Nombre })
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El proyecto indicado no existe, está inactivo o cancelado.");
        var developer = await dbContext.Developers.AsNoTracking()
            .Where(x => x.Id == developerId && x.Activo)
            .Select(x => x.FullName)
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El desarrollador indicado no existe o no está activo. Buscalo con people.list.");

        var paymentMode = NormalizeOption(GetEnum(args, "paymentMode", ContractPaymentModes), ContractPaymentModes)
            ?? throw new AiToolRejectedException("Falta la modalidad del contrato.");
        var percentage = GetDecimal(args, "percentage");
        var agreedAmount = GetDecimal(args, "agreedAmount");
        var currency = NormalizeOption(GetEnum(args, "currency", CurrencyOptions), CurrencyOptions);
        var startDate = GetDate(args, "startDate") ?? LocalToday(now);
        var endDate = GetDate(args, "endDate");
        var notes = NormalizeOptionalText(GetString(args, "notes", 1000));
        ValidateContractTerms(paymentMode, percentage, agreedAmount, currency, startDate, endDate);

        if (await dbContext.ProjectDeveloperContracts.AnyAsync(x => x.ProjectId == projectId && x.DeveloperId == developerId
            && x.Activo && x.DeletedAt == null, ct))
            throw new AiToolRejectedException($"Ya existe un contrato activo para «{developer}» en «{project.Nombre}».");

        var details = new List<AiActionDetailDto>
        {
            Detail("Proyecto", project.Nombre),
            Detail("Desarrollador", developer),
            Detail("Modalidad", paymentMode == "Percentage" ? "Porcentaje" : "Monto fijo")
        };
        if (paymentMode == "Percentage") details.Add(Detail("Porcentaje", $"{percentage!.Value.ToString("N2", Spanish)}%"));
        else details.Add(Detail("Monto acordado", $"{currency} {agreedAmount!.Value.ToString("N2", Spanish)}"));
        details.Add(Detail("Inicio", FormatDate(startDate)));
        if (endDate.HasValue) details.Add(Detail("Fin", FormatDate(endDate.Value)));
        if (notes is not null) details.Add(Detail("Notas", notes));

        var normalized = new JsonObject
        {
            ["projectId"] = projectId.ToString(),
            ["developerId"] = developerId.ToString(),
            ["paymentMode"] = paymentMode,
            ["startDate"] = startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
        if (paymentMode == "Percentage") normalized["percentage"] = percentage!.Value;
        else
        {
            normalized["agreedAmount"] = agreedAmount!.Value;
            normalized["currency"] = currency;
        }
        if (endDate.HasValue) normalized["endDate"] = endDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (notes is not null) normalized["notes"] = notes;

        return new AiActionProposalDto
        {
            ToolName = "developer_contracts.create",
            Title = "Crear contrato de desarrollador",
            Summary = $"Crear un contrato para «{developer}» en «{project.Nombre}».",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareDeveloperContractUpdateAsync(JsonObject args, CancellationToken ct)
    {
        var contractId = GetGuid(args, "contractId") ?? throw new AiToolRejectedException("Falta el contrato. Buscalo con developer_contracts.list.");
        var current = await GetDeveloperContractSnapshotAsync(contractId, ct)
            ?? throw new AiToolRejectedException("El contrato indicado no existe. Buscalo con developer_contracts.list.");
        var expectedUpdatedAt = GetExpectedUpdatedAt(args, "expectedUpdatedAt");
        if (expectedUpdatedAt.HasValue && !SameTimestamp(expectedUpdatedAt.Value, current.UpdatedAt))
            throw new AiToolRejectedException("El contrato cambió desde que preparé la propuesta. Volvé a consultarlo.");

        var developerId = GetGuid(args, "developerId") ?? current.DeveloperId;
        var paymentMode = NormalizeOption(GetEnum(args, "paymentMode", ContractPaymentModes), ContractPaymentModes) ?? current.PaymentMode;
        var percentage = paymentMode == "Percentage"
            ? HasArgument(args, "percentage") ? GetDecimal(args, "percentage") : current.Percentage
            : null;
        var agreedAmount = paymentMode == "FixedAmount"
            ? HasArgument(args, "agreedAmount") ? GetDecimal(args, "agreedAmount") : current.AgreedAmount
            : null;
        var currency = paymentMode == "FixedAmount"
            ? NormalizeOption(GetEnum(args, "currency", CurrencyOptions), CurrencyOptions) ?? current.Currency
            : null;
        var startDate = HasArgument(args, "startDate") ? GetDate(args, "startDate") : current.StartDate;
        if (!startDate.HasValue) throw new AiToolRejectedException("La fecha de inicio del contrato es obligatoria.");
        var clearEndDate = GetBool(args, "clearEndDate") ?? false;
        var endDateSpecified = HasArgument(args, "endDate");
        if (clearEndDate && endDateSpecified) throw new AiToolRejectedException("Indicá una fecha de fin o pedí quitarla, no ambas.");
        var endDate = clearEndDate ? null : endDateSpecified ? GetDate(args, "endDate") : current.EndDate;
        var clearNotes = GetBool(args, "clearNotes") ?? false;
        var notesSpecified = HasArgument(args, "notes");
        if (clearNotes && notesSpecified) throw new AiToolRejectedException("Indicá notas o pedí quitarlas, no ambas.");
        var notes = clearNotes ? null : notesSpecified ? NormalizeOptionalText(GetString(args, "notes", 1000)) : current.Notes;
        var isActive = GetBool(args, "isActive") ?? current.IsActive;

        if (HasArgument(args, "developerId") && developerId == current.DeveloperId
            && GetGuid(args, "developerId") != current.DeveloperId)
            throw new AiToolRejectedException("El desarrollador indicado no es válido.");
        var developer = await dbContext.Developers.AsNoTracking()
            .Where(x => x.Id == developerId && x.Activo)
            .Select(x => x.FullName)
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El desarrollador indicado no existe o no está activo. Buscalo con people.list.");
        ValidateContractTerms(paymentMode, percentage, agreedAmount, currency, startDate.Value, endDate);
        if (current.HasPayments && (developerId != current.DeveloperId || paymentMode != current.PaymentMode
            || !string.Equals(currency, current.Currency, StringComparison.OrdinalIgnoreCase)))
            throw new AiToolRejectedException("Un contrato con pagos no puede cambiar de persona, modalidad o moneda. Creá otro contrato.");

        var changed = developerId != current.DeveloperId
            || !string.Equals(paymentMode, current.PaymentMode, StringComparison.Ordinal)
            || percentage != current.Percentage
            || agreedAmount != current.AgreedAmount
            || !string.Equals(currency, current.Currency, StringComparison.OrdinalIgnoreCase)
            || startDate.Value != current.StartDate
            || endDate != current.EndDate
            || !string.Equals(notes, current.Notes, StringComparison.Ordinal)
            || isActive != current.IsActive;
        if (!changed) throw new AiToolRejectedException("El contrato ya tiene esos valores.");

        var details = new List<AiActionDetailDto>
        {
            Detail("Contrato", $"{current.DeveloperName} · {current.ProjectName}")
        };
        if (developerId != current.DeveloperId) details.Add(Detail("Desarrollador", $"{current.DeveloperName} → {developer}"));
        if (paymentMode != current.PaymentMode) details.Add(Detail("Modalidad", $"{current.PaymentMode} → {paymentMode}"));
        if (percentage != current.Percentage && paymentMode == "Percentage") details.Add(Detail("Porcentaje", $"{current.Percentage?.ToString("N2", Spanish) ?? "sin porcentaje"} → {percentage?.ToString("N2", Spanish)}%"));
        if (agreedAmount != current.AgreedAmount && paymentMode == "FixedAmount") details.Add(Detail("Monto acordado", $"{current.AgreedAmount?.ToString("N2", Spanish) ?? "sin monto"} → {currency} {agreedAmount?.ToString("N2", Spanish)}"));
        if (!string.Equals(currency, current.Currency, StringComparison.OrdinalIgnoreCase) && paymentMode == "FixedAmount") details.Add(Detail("Moneda", $"{current.Currency ?? "sin moneda"} → {currency}"));
        if (startDate.Value != current.StartDate) details.Add(Detail("Inicio", $"{FormatDate(current.StartDate)} → {FormatDate(startDate.Value)}"));
        if (endDate != current.EndDate) details.Add(Detail("Fin", $"{FormatOptionalDate(current.EndDate)} → {FormatOptionalDate(endDate)}"));
        if (!string.Equals(notes, current.Notes, StringComparison.Ordinal)) details.Add(Detail("Notas", notes is null ? "Quitar" : "Actualizar"));
        if (isActive != current.IsActive) details.Add(Detail("Activo", $"{(current.IsActive ? "sí" : "no")} → {(isActive ? "sí" : "no")}"));

        var normalized = new JsonObject
        {
            ["contractId"] = contractId.ToString(),
            ["developerId"] = developerId.ToString(),
            ["paymentMode"] = paymentMode,
            ["startDate"] = startDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["isActive"] = isActive,
            ["expectedUpdatedAt"] = current.UpdatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        };
        if (paymentMode == "Percentage") normalized["percentage"] = percentage!.Value;
        else
        {
            normalized["agreedAmount"] = agreedAmount!.Value;
            normalized["currency"] = currency;
        }
        if (endDate.HasValue) normalized["endDate"] = endDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        else normalized["clearEndDate"] = true;
        if (notes is not null) normalized["notes"] = notes;
        else normalized["clearNotes"] = true;

        return new AiActionProposalDto
        {
            ToolName = "developer_contracts.update",
            Title = "Actualizar contrato de desarrollador",
            Summary = $"Actualizar el contrato de «{current.DeveloperName}» en «{current.ProjectName}».",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareDeveloperContractCancelAsync(JsonObject args, CancellationToken ct)
    {
        var contractId = GetGuid(args, "contractId") ?? throw new AiToolRejectedException("Falta el contrato. Buscalo con developer_contracts.list.");
        var current = await GetDeveloperContractSnapshotAsync(contractId, ct)
            ?? throw new AiToolRejectedException("El contrato indicado no existe. Buscalo con developer_contracts.list.");
        var expectedUpdatedAt = GetExpectedUpdatedAt(args, "expectedUpdatedAt");
        if (expectedUpdatedAt.HasValue && !SameTimestamp(expectedUpdatedAt.Value, current.UpdatedAt))
            throw new AiToolRejectedException("El contrato cambió desde que preparé la propuesta. Volvé a consultarlo.");
        if (!current.IsActive) throw new AiToolRejectedException("El contrato ya está inactivo.");
        if (current.ProjectStatus != ProjectStatus.Cancelado)
            throw new AiToolRejectedException("Solo se pueden anular contratos de proyectos cancelados.");

        var details = new List<AiActionDetailDto>
        {
            Detail("Contrato", $"{current.DeveloperName} · {current.ProjectName}"),
            Detail("Acción", "Anular contrato y pagos asociados")
        };
        if (current.ActivePaymentCount > 0) details.Add(Detail("Pagos afectados", current.ActivePaymentCount.ToString(CultureInfo.InvariantCulture)));

        return new AiActionProposalDto
        {
            ToolName = "developer_contracts.cancel",
            Title = "Anular contrato de desarrollador",
            Summary = $"Anular el contrato de «{current.DeveloperName}» en «{current.ProjectName}» y sus pagos asociados.",
            Details = details,
            Arguments = new JsonObject
            {
                ["contractId"] = contractId.ToString(),
                ["expectedUpdatedAt"] = current.UpdatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            }
        };
    }

    private async Task<AiActionProposalDto> PrepareDeveloperPaymentCreateAsync(JsonObject args, DateTime now, CancellationToken ct)
    {
        var contractId = GetGuid(args, "contractId") ?? throw new AiToolRejectedException("Falta el contrato. Buscalo con developer_contracts.list.");
        var contract = await GetDeveloperContractSnapshotAsync(contractId, ct)
            ?? throw new AiToolRejectedException("El contrato indicado no existe. Buscalo con developer_contracts.list.");
        EnsureContractCanReceivePayment(contract);

        var paymentDate = GetDate(args, "paymentDate") ?? LocalToday(now);
        var amount = GetDecimal(args, "amount") ?? throw new AiToolRejectedException("Falta el importe pagado.");
        var currency = NormalizeOption(GetEnum(args, "currency", CurrencyOptions), CurrencyOptions)
            ?? throw new AiToolRejectedException("Falta la moneda del pago.");
        var appliedCurrency = NormalizeOption(GetEnum(args, "appliedCurrency", CurrencyOptions), CurrencyOptions)
            ?? throw new AiToolRejectedException("Falta la moneda de aplicación.");
        var appliedAmount = GetDecimal(args, "appliedAmount") ?? throw new AiToolRejectedException("Falta el importe aplicado al contrato.");
        var periodYear = GetInt(args, "periodYear") ?? paymentDate.Year;
        var periodMonth = GetInt(args, "periodMonth") ?? paymentDate.Month;
        var existingMovementId = GetGuid(args, "existingMovementId");
        var reference = NormalizeOptionalText(GetString(args, "reference", 120));
        var notes = NormalizeOptionalText(GetString(args, "notes", 1000));
        ValidatePaymentBasics(paymentDate, amount, currency, appliedCurrency, appliedAmount, periodYear, periodMonth, LocalToday(now));
        ValidateContractPaymentCurrency(contract, appliedCurrency);
        await ValidatePaymentBalanceAsync(contract, null, appliedCurrency, appliedAmount, periodYear, periodMonth, ct);
        string? movementDescription = null;
        if (existingMovementId.HasValue)
            movementDescription = await ValidateExistingPaymentMovementAsync(contract, existingMovementId.Value, amount, currency, paymentDate, null, ct);

        var details = new List<AiActionDetailDto>
        {
            Detail("Contrato", $"{contract.DeveloperName} · {contract.ProjectName}"),
            Detail("Pago", $"{currency} {amount.ToString("N2", Spanish)}"),
            Detail("Aplicado", $"{appliedCurrency} {appliedAmount.ToString("N2", Spanish)}"),
            Detail("Período", $"{periodMonth:00}/{periodYear}"),
            Detail("Fecha", FormatDate(paymentDate))
        };
        if (reference is not null) details.Add(Detail("Referencia", reference));
        if (existingMovementId.HasValue) details.Add(Detail("Egreso existente", movementDescription ?? existingMovementId.Value.ToString()));

        var normalized = new JsonObject
        {
            ["contractId"] = contractId.ToString(),
            ["paymentDate"] = paymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["amount"] = amount,
            ["currency"] = currency,
            ["appliedCurrency"] = appliedCurrency,
            ["appliedAmount"] = appliedAmount,
            ["periodYear"] = periodYear,
            ["periodMonth"] = periodMonth
        };
        if (existingMovementId.HasValue) normalized["existingMovementId"] = existingMovementId.Value.ToString();
        if (reference is not null) normalized["reference"] = reference;
        if (notes is not null) normalized["notes"] = notes;

        return new AiActionProposalDto
        {
            ToolName = "developer_payments.create",
            Title = "Registrar pago a desarrollador",
            Summary = $"Registrar un pago a «{contract.DeveloperName}» por el período {periodMonth:00}/{periodYear}.",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareDeveloperPaymentUpdateAsync(JsonObject args, CancellationToken ct)
    {
        var paymentId = GetGuid(args, "paymentId") ?? throw new AiToolRejectedException("Falta el pago. Buscalo con developer_payments.list.");
        var current = await GetDeveloperPaymentSnapshotAsync(paymentId, ct)
            ?? throw new AiToolRejectedException("El pago indicado no existe. Buscalo con developer_payments.list.");
        if (!current.IsActive) throw new AiToolRejectedException("El pago ya está anulado.");
        var expectedVersion = GetGuid(args, "expectedVersion");
        if (expectedVersion.HasValue && expectedVersion != current.Version)
            throw new AiToolRejectedException("El pago cambió desde que preparé la propuesta. Volvé a consultarlo.");
        var contract = await GetDeveloperContractSnapshotAsync(current.ContractId, ct)
            ?? throw new AiToolRejectedException("El contrato del pago ya no existe.");
        EnsureContractCanReceivePayment(contract);

        var paymentDate = HasArgument(args, "paymentDate") ? GetDate(args, "paymentDate") : current.PaymentDate;
        if (!paymentDate.HasValue) throw new AiToolRejectedException("La fecha del pago es obligatoria.");
        var amount = HasArgument(args, "amount") ? GetDecimal(args, "amount") : current.Amount;
        var currency = NormalizeOption(GetEnum(args, "currency", CurrencyOptions), CurrencyOptions) ?? current.Currency
            ?? throw new AiToolRejectedException("El pago no tiene moneda válida.");
        var appliedCurrency = NormalizeOption(GetEnum(args, "appliedCurrency", CurrencyOptions), CurrencyOptions) ?? current.AppliedCurrency
            ?? throw new AiToolRejectedException("El pago no tiene moneda de aplicación válida.");
        var appliedAmount = HasArgument(args, "appliedAmount") ? GetDecimal(args, "appliedAmount") : current.AppliedAmount;
        if (!amount.HasValue || !appliedAmount.HasValue)
            throw new AiToolRejectedException("El pago necesita importe pagado e importe aplicado.");
        var periodYear = GetInt(args, "periodYear") ?? current.PeriodYear;
        var periodMonth = GetInt(args, "periodMonth") ?? current.PeriodMonth;
        var existingMovementId = HasArgument(args, "existingMovementId") ? GetGuid(args, "existingMovementId") : current.FinancialMovementId;
        var clearReference = GetBool(args, "clearReference") ?? false;
        var referenceSpecified = HasArgument(args, "reference");
        if (clearReference && referenceSpecified) throw new AiToolRejectedException("Indicá una referencia o pedí quitarla, no ambas.");
        var reference = clearReference ? null : referenceSpecified ? NormalizeOptionalText(GetString(args, "reference", 120)) : current.Reference;
        var clearNotes = GetBool(args, "clearNotes") ?? false;
        var notesSpecified = HasArgument(args, "notes");
        if (clearNotes && notesSpecified) throw new AiToolRejectedException("Indicá notas o pedí quitarlas, no ambas.");
        var notes = clearNotes ? null : notesSpecified ? NormalizeOptionalText(GetString(args, "notes", 1000)) : current.Notes;

        ValidatePaymentBasics(paymentDate.Value, amount.Value, currency, appliedCurrency, appliedAmount.Value, periodYear, periodMonth, DateOnly.FromDateTime(DateTime.UtcNow));
        ValidateContractPaymentCurrency(contract, appliedCurrency);
        await ValidatePaymentBalanceAsync(contract, current, appliedCurrency, appliedAmount.Value, periodYear, periodMonth, ct);
        string? movementDescription = null;
        if (existingMovementId.HasValue)
            movementDescription = await ValidateExistingPaymentMovementAsync(contract, existingMovementId.Value, amount.Value, currency, paymentDate.Value, current.Id, ct);
        else if (current.FinancialMovementId.HasValue)
            throw new AiToolRejectedException("El egreso vinculado no se puede quitar de un pago.");

        var changed = paymentDate.Value != current.PaymentDate
            || amount.Value != current.Amount
            || !string.Equals(currency, current.Currency, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(appliedCurrency, current.AppliedCurrency, StringComparison.OrdinalIgnoreCase)
            || appliedAmount.Value != current.AppliedAmount
            || existingMovementId != current.FinancialMovementId
            || periodYear != current.PeriodYear
            || periodMonth != current.PeriodMonth
            || !string.Equals(reference, current.Reference, StringComparison.Ordinal)
            || !string.Equals(notes, current.Notes, StringComparison.Ordinal);
        if (!changed) throw new AiToolRejectedException("El pago ya tiene esos valores.");

        var details = new List<AiActionDetailDto>
        {
            Detail("Pago", $"{current.DeveloperName} · {current.ProjectName}"),
            Detail("Importe", $"{current.Currency ?? "?"} {current.Amount.ToString("N2", Spanish)} → {currency} {amount.Value.ToString("N2", Spanish)}")
        };
        if (paymentDate.Value != current.PaymentDate) details.Add(Detail("Fecha", $"{FormatDate(current.PaymentDate)} → {FormatDate(paymentDate.Value)}"));
        if (appliedAmount.Value != current.AppliedAmount || !string.Equals(appliedCurrency, current.AppliedCurrency, StringComparison.OrdinalIgnoreCase))
            details.Add(Detail("Aplicado", $"{current.AppliedCurrency ?? "?"} {current.AppliedAmount?.ToString("N2", Spanish) ?? "sin importe"} → {appliedCurrency} {appliedAmount.Value.ToString("N2", Spanish)}"));
        if (periodYear != current.PeriodYear || periodMonth != current.PeriodMonth)
            details.Add(Detail("Período", $"{current.PeriodMonth:00}/{current.PeriodYear} → {periodMonth:00}/{periodYear}"));
        if (!string.Equals(reference, current.Reference, StringComparison.Ordinal)) details.Add(Detail("Referencia", reference ?? "Quitar"));
        if (!string.Equals(notes, current.Notes, StringComparison.Ordinal)) details.Add(Detail("Notas", notes is null ? "Quitar" : "Actualizar"));
        if (existingMovementId != current.FinancialMovementId) details.Add(Detail("Egreso", movementDescription ?? "Vincular egreso"));

        var normalized = new JsonObject
        {
            ["paymentId"] = paymentId.ToString(),
            ["paymentDate"] = paymentDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["amount"] = amount.Value,
            ["currency"] = currency,
            ["appliedCurrency"] = appliedCurrency,
            ["appliedAmount"] = appliedAmount.Value,
            ["periodYear"] = periodYear,
            ["periodMonth"] = periodMonth,
            ["expectedVersion"] = current.Version.ToString()
        };
        if (existingMovementId.HasValue) normalized["existingMovementId"] = existingMovementId.Value.ToString();
        if (reference is not null) normalized["reference"] = reference;
        else normalized["clearReference"] = true;
        if (notes is not null) normalized["notes"] = notes;
        else normalized["clearNotes"] = true;

        return new AiActionProposalDto
        {
            ToolName = "developer_payments.update",
            Title = "Actualizar pago a desarrollador",
            Summary = $"Actualizar el pago de «{current.DeveloperName}» del período {current.PeriodMonth:00}/{current.PeriodYear}.",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<AiActionProposalDto> PrepareDeveloperPaymentCancelAsync(JsonObject args, CancellationToken ct)
    {
        var paymentId = GetGuid(args, "paymentId") ?? throw new AiToolRejectedException("Falta el pago. Buscalo con developer_payments.list.");
        var current = await GetDeveloperPaymentSnapshotAsync(paymentId, ct)
            ?? throw new AiToolRejectedException("El pago indicado no existe. Buscalo con developer_payments.list.");
        if (!current.IsActive) throw new AiToolRejectedException("El pago ya está anulado.");
        var expectedVersion = GetGuid(args, "expectedVersion");
        if (expectedVersion.HasValue && expectedVersion != current.Version)
            throw new AiToolRejectedException("El pago cambió desde que preparé la propuesta. Volvé a consultarlo.");
        if (!current.FinancialMovementId.HasValue)
            throw new AiToolRejectedException("El pago no tiene un egreso vinculado; revisalo manualmente antes de anularlo.");

        return new AiActionProposalDto
        {
            ToolName = "developer_payments.cancel",
            Title = "Anular pago a desarrollador",
            Summary = $"Anular el pago de «{current.DeveloperName}» del período {current.PeriodMonth:00}/{current.PeriodYear} y su egreso.",
            Details =
            [
                Detail("Pago", $"{current.DeveloperName} · {current.ProjectName}"),
                Detail("Importe", $"{current.Currency ?? "?"} {current.Amount.ToString("N2", Spanish)}"),
                Detail("Acción", "Anular pago y egreso vinculado")
            ],
            Arguments = new JsonObject
            {
                ["paymentId"] = paymentId.ToString(),
                ["expectedVersion"] = current.Version.ToString()
            }
        };
    }

    private async Task<DeveloperContractSnapshot?> GetDeveloperContractSnapshotAsync(Guid id, CancellationToken ct) =>
        await dbContext.ProjectDeveloperContracts.AsNoTracking()
            .Where(x => x.Id == id && x.DeletedAt == null)
            .Select(x => new DeveloperContractSnapshot
            {
                Id = x.Id,
                ProjectId = x.ProjectId,
                ProjectName = x.Project != null ? x.Project.Nombre : string.Empty,
                ProjectStatus = x.Project != null ? x.Project.Estado : ProjectStatus.Planificacion,
                DeveloperId = x.DeveloperId,
                DeveloperName = x.Developer != null ? x.Developer.FullName : string.Empty,
                PaymentMode = x.PaymentMode.ToString(),
                Percentage = x.Percentage,
                AgreedAmount = x.AgreedAmount,
                Currency = x.Currency,
                StartDate = x.StartDate,
                EndDate = x.EndDate,
                Notes = x.Notes,
                IsActive = x.Activo,
                HasPayments = x.Payments.Any(p => p.Activo),
                ActivePaymentCount = x.Payments.Count(p => p.Activo),
                UpdatedAt = x.FechaActualizacion ?? x.FechaCreacion
            })
            .SingleOrDefaultAsync(ct);

    private async Task<DeveloperPaymentSnapshot?> GetDeveloperPaymentSnapshotAsync(Guid id, CancellationToken ct) =>
        await dbContext.DeveloperPayments.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new DeveloperPaymentSnapshot
            {
                Id = x.Id,
                ContractId = x.ContractId,
                ProjectName = x.Contract != null && x.Contract.Project != null ? x.Contract.Project.Nombre : string.Empty,
                DeveloperName = x.Contract != null && x.Contract.Developer != null ? x.Contract.Developer.FullName : string.Empty,
                ContractPaymentMode = x.Contract != null ? x.Contract.PaymentMode.ToString() : string.Empty,
                ContractCurrency = x.Contract != null ? x.Contract.Currency : null,
                PaymentDate = x.PaymentDate,
                Amount = x.Amount,
                Currency = x.Currency,
                AppliedCurrency = x.AppliedCurrency,
                AppliedAmount = x.AppliedAmount,
                FinancialMovementId = x.FinancialMovementId,
                Version = x.Version,
                IsActive = x.Activo,
                PeriodYear = x.PeriodYear,
                PeriodMonth = x.PeriodMonth,
                Reference = x.Reference,
                Notes = x.Notes,
                MovementDescription = x.FinancialMovement != null ? x.FinancialMovement.Description : null
            })
            .SingleOrDefaultAsync(ct);

    private static void ValidateContractTerms(string paymentMode, decimal? percentage, decimal? agreedAmount, string? currency, DateOnly startDate, DateOnly? endDate)
    {
        if (paymentMode == "Percentage")
        {
            if (!percentage.HasValue || percentage <= 0 || percentage > 100)
                throw new AiToolRejectedException("El porcentaje debe estar entre 0 y 100.");
            if (Math.Round(percentage.Value, 2) != percentage.Value)
                throw new AiToolRejectedException("El porcentaje admite hasta dos decimales.");
        }
        else
        {
            if (!agreedAmount.HasValue || agreedAmount <= 0)
                throw new AiToolRejectedException("El monto acordado debe ser mayor a cero.");
            if (currency is null) throw new AiToolRejectedException("Los contratos de monto fijo requieren moneda.");
        }
        if (endDate.HasValue && endDate.Value < startDate)
            throw new AiToolRejectedException("El fin del contrato no puede ser anterior al inicio.");
    }

    private static void EnsureContractCanReceivePayment(DeveloperContractSnapshot contract)
    {
        if (!contract.IsActive) throw new AiToolRejectedException("El contrato está inactivo.");
        if (contract.ProjectStatus == ProjectStatus.Cancelado) throw new AiToolRejectedException("El proyecto del contrato está cancelado.");
    }

    private static void ValidateContractPaymentCurrency(DeveloperContractSnapshot contract, string appliedCurrency)
    {
        if (contract.PaymentMode == "FixedAmount" && !string.Equals(contract.Currency, appliedCurrency, StringComparison.OrdinalIgnoreCase))
            throw new AiToolRejectedException("La moneda aplicada debe coincidir con la moneda del contrato.");
    }

    private static void ValidatePaymentBasics(DateOnly paymentDate, decimal amount, string currency, string appliedCurrency, decimal appliedAmount,
        int periodYear, int periodMonth, DateOnly today)
    {
        if (paymentDate > today) throw new AiToolRejectedException("La fecha del pago no puede ser futura.");
        if (amount <= 0 || appliedAmount <= 0) throw new AiToolRejectedException("Los importes del pago deben ser mayores a cero.");
        if (!CurrencyOptions.Contains(currency, StringComparer.OrdinalIgnoreCase)
            || !CurrencyOptions.Contains(appliedCurrency, StringComparer.OrdinalIgnoreCase))
            throw new AiToolRejectedException("La moneda del pago no es válida.");
        if (currency == appliedCurrency && amount != appliedAmount)
            throw new AiToolRejectedException("Los importes deben coincidir si la moneda es la misma.");
        if (periodYear is < 2000 or > 2100 || periodMonth is < 1 or > 12)
            throw new AiToolRejectedException("El período del pago no es válido.");
    }

    private async Task ValidatePaymentBalanceAsync(DeveloperContractSnapshot contract, DeveloperPaymentSnapshot? current,
        string appliedCurrency, decimal appliedAmount, int periodYear, int periodMonth, CancellationToken ct)
    {
        var ledger = await developerContracts.GetLedgerAsync(contract.Id, periodYear, ct)
            ?? throw new AiToolRejectedException("No pude obtener el saldo del contrato.");
        var currency = ledger.Currencies.SingleOrDefault(x => x.Currency == appliedCurrency)
            ?? throw new AiToolRejectedException("La moneda aplicada no está disponible en el contrato.");
        var balance = contract.PaymentMode == "FixedAmount"
            ? currency.TotalBalance
            : currency.Months.Single(x => x.Month == periodMonth).Balance;
        if (current?.AppliedAmount is { } previous
            && string.Equals(current.AppliedCurrency, appliedCurrency, StringComparison.OrdinalIgnoreCase)
            && (contract.PaymentMode == "FixedAmount" || current.PeriodYear == periodYear && current.PeriodMonth == periodMonth))
            balance += previous;
        if (appliedAmount > balance)
            throw new AiToolRejectedException("El importe aplicado supera el saldo del contrato para esa moneda y período.");
    }

    private async Task<string?> ValidateExistingPaymentMovementAsync(DeveloperContractSnapshot contract, Guid movementId,
        decimal amount, string currency, DateOnly paymentDate, Guid? currentPaymentId, CancellationToken ct)
    {
        var movement = await dbContext.FinancialMovements.AsNoTracking()
            .Where(x => x.Id == movementId)
            .Select(x => new { x.Description, x.Activo, x.Status, x.MovementType, x.Nature, x.Funding, x.ExchangeId, x.Amount, x.Currency, x.SettlementDate, x.ProjectId })
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El egreso indicado no existe.");
        var alreadyLinked = await dbContext.DeveloperPayments.AsNoTracking()
            .AnyAsync(x => x.FinancialMovementId == movementId && x.Activo && x.Id != currentPaymentId, ct);
        if (alreadyLinked || !movement.Activo || movement.Status is not (FinancialMovementStatus.Pagado or FinancialMovementStatus.Pendiente or FinancialMovementStatus.Vencido)
            || movement.MovementType != FinancialMovementType.Egreso || movement.Nature != "Operacion" || movement.Funding != "Empresa"
            || movement.ExchangeId.HasValue || movement.Amount != amount || !string.Equals(movement.Currency, currency, StringComparison.OrdinalIgnoreCase)
            || movement.Status == FinancialMovementStatus.Pagado && movement.SettlementDate != paymentDate
            || movement.ProjectId.HasValue && movement.ProjectId != contract.ProjectId)
            throw new AiToolRejectedException("Seleccioná un egreso operativo sin vínculo del mismo importe, moneda y proyecto.");
        return movement.Description;
    }

    private async Task<AiActionProposalDto> PrepareSettleMovementAsync(JsonObject args, DateTime now, CancellationToken ct)
    {
        var movementId = GetGuid(args, "movementId") ?? throw new AiToolRejectedException("Falta el movimiento. Buscalo con finance.list_movements o finance.list_pending.");
        var movement = await movements.GetByIdAsync(movementId, ct)
            ?? throw new AiToolRejectedException("El movimiento indicado no existe.");
        var active = await dbContext.FinancialMovements.AsNoTracking()
            .Where(x => x.Id == movementId)
            .Select(x => x.Activo)
            .SingleOrDefaultAsync(ct);
        if (!active) throw new AiToolRejectedException("El movimiento indicado está anulado o inactivo.");
        if (movement.Status is not ("Pendiente" or "Vencido"))
            throw new AiToolRejectedException($"El movimiento ya está en estado {movement.Status}; solo se pueden cobrar o pagar pendientes y vencidos.");
        if (movement.MovementType == "Ingreso" && !movement.ProjectId.HasValue)
            throw new AiToolRejectedException("Todo ingreso operativo debe estar asociado a un proyecto.");

        var settlementDate = GetDate(args, "settlementDate") ?? LocalToday(now);
        if (settlementDate > LocalToday(now))
            throw new AiToolRejectedException("La fecha efectiva del cobro o pago no puede ser futura.");
        var settledStatus = movement.MovementType == "Ingreso" ? "Cobrado" : "Pagado";
        var details = new List<AiActionDetailDto>
        {
            Detail("Movimiento", movement.Description),
            Detail("Tipo", movement.MovementType == "Ingreso" ? "Ingreso" : "Egreso"),
            Detail("Monto", $"{movement.Currency} {movement.Amount.ToString("N2", Spanish)}"),
            Detail("Estado", $"{movement.Status} → {settledStatus}"),
            Detail("Fecha efectiva", FormatDate(settlementDate))
        };
        if (movement.ProjectName is not null) details.Add(Detail("Proyecto", movement.ProjectName));
        if (movement.ClientName is not null) details.Add(Detail("Cliente", movement.ClientName));

        return new AiActionProposalDto
        {
            ToolName = "finance.settle_movement",
            Title = movement.MovementType == "Ingreso" ? "Registrar cobro" : "Registrar pago",
            Summary = $"Marcar como {settledStatus.ToLowerInvariant()} el movimiento «{movement.Description}».",
            Details = details,
            Arguments = new JsonObject
            {
                ["movementId"] = movementId.ToString(),
                ["settlementDate"] = settlementDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            }
        };
    }

    private static FinancialMovementUpsertRequestDto ToSettlementRequest(FinancialMovementDetailDto movement, string status, DateOnly settlementDate) => new()
    {
        MovementType = movement.MovementType,
        CategoryId = movement.CategoryId,
        ClientId = movement.ClientId,
        ProviderId = movement.ProviderId,
        ProjectId = movement.ProjectId,
        Description = movement.Description,
        Amount = movement.Amount,
        Currency = movement.Currency,
        Nature = movement.Nature,
        Funding = movement.Funding,
        PartnerId = movement.PartnerId,
        SettlementDate = settlementDate,
        SettlementDateEstimated = false,
        ExpectedVersion = movement.Version,
        RequestId = Guid.Empty,
        MovementDate = movement.MovementDate,
        DueDate = movement.DueDate,
        Status = status,
        PaymentMethod = movement.PaymentMethod,
        ReceiptNumber = movement.ReceiptNumber,
        Notes = movement.Notes
    };

    private static string? NormalizeOptionalText(string? value, bool lower = false)
    {
        var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return lower ? normalized?.ToLowerInvariant() : normalized;
    }

    private static bool HasArgument(JsonObject args, string property) =>
        args.TryGetPropertyValue(property, out _);

    private static bool HasTextPropertyChange(JsonObject args, string property, string? requested, string? current, bool lower = false) =>
        HasArgument(args, property)
        && !string.Equals(NormalizeOptionalText(requested, lower), NormalizeOptionalText(current, lower), StringComparison.Ordinal);

    private static void AddClientTextDetail(List<AiActionDetailDto> details, string label, bool specified, string? requested, string? current, bool sensitive = false)
    {
        if (!specified || string.Equals(NormalizeOptionalText(requested), NormalizeOptionalText(current), StringComparison.Ordinal)) return;
        var normalized = NormalizeOptionalText(requested);
        details.Add(Detail(label, normalized is null ? "Quitar" : sensitive ? "Actualizar" : normalized));
    }

    private static void CopyOptionalString(JsonObject source, JsonObject target, string property, int maxLength)
    {
        if (source.TryGetPropertyValue(property, out _))
        {
            var value = GetString(source, property, maxLength);
            target[property] = property == "commercialName"
                ? value?.Trim()
                : NormalizeOptionalText(value, lower: property == "contactEmail");
        }
    }

    private static bool SameTimestamp(DateTime left, DateTime right) =>
        ToUtc(left) == ToUtc(right);

    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();

    private static string? GetClientOptionalText(JsonObject args, string property, int maxLength, string? current) =>
        HasArgument(args, property)
            ? NormalizeOptionalText(GetString(args, property, maxLength), lower: property == "contactEmail")
            : current;

    private static DateTime? GetExpectedUpdatedAt(JsonObject args, string property)
    {
        var value = GetString(args, property, 40);
        if (value is null) return null;
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : throw new AiToolRejectedException($"La versión de {property} no es válida.");
    }

    private async Task<AiActionProposalDto> PrepareMovementUpdateAsync(JsonObject args, DateTime now, CancellationToken ct)
    {
        var movementId = GetGuid(args, "movementId") ?? throw new AiToolRejectedException("Falta el movimiento. Buscalo con finance.list_movements.");
        var current = await movements.GetByIdAsync(movementId, ct)
            ?? throw new AiToolRejectedException("El movimiento indicado no existe.");
        var stored = await dbContext.FinancialMovements.AsNoTracking()
            .Where(x => x.Id == movementId)
            .Select(x => new { x.Activo, x.ExchangeId, DeveloperPaymentId = x.DeveloperPayment != null ? x.DeveloperPayment.Id : (Guid?)null })
            .SingleOrDefaultAsync(ct)
            ?? throw new AiToolRejectedException("El movimiento indicado no existe.");
        if (!stored.Activo) throw new AiToolRejectedException("El movimiento indicado está anulado o inactivo.");
        if (stored.ExchangeId.HasValue)
            throw new AiToolRejectedException("Los cambios de moneda se corrigen anulando el cambio completo y registrando la corrección.");
        if (stored.DeveloperPaymentId.HasValue)
            throw new AiToolRejectedException("Este egreso está vinculado a un pago; editá o anulá el pago desde el proyecto.");
        if (current.Status == "Anulado")
            throw new AiToolRejectedException("Un movimiento anulado no se puede editar desde el asistente.");
        if (current.MovementType == "Ingreso" && !current.ProjectId.HasValue)
            throw new AiToolRejectedException("Todo ingreso operativo debe estar asociado a un proyecto.");

        var expectedVersion = GetGuid(args, "expectedVersion");
        if (expectedVersion.HasValue && expectedVersion != current.Version)
            throw new AiToolRejectedException("El movimiento cambió desde que preparé la propuesta. Volvé a consultarlo.");

        var description = GetString(args, "description", 300);
        if (description is not null)
        {
            description = description.Trim();
            if (string.IsNullOrWhiteSpace(description)) throw new AiToolRejectedException("La descripción no puede quedar vacía.");
        }
        var amount = GetDecimal(args, "amount");
        if (amount is <= 0 or > 1_000_000_000) throw new AiToolRejectedException("El monto debe ser mayor a cero.");
        var categoryName = GetString(args, "category", 100)?.Trim();
        var movementDate = GetDate(args, "date");
        var dueDate = GetDate(args, "dueDate");
        var status = NormalizeOption(GetEnum(args, "status", MovementStatuses), MovementStatuses);
        var settlementDateArgument = GetDate(args, "settlementDate");
        if (description is null && !amount.HasValue && categoryName is null && !movementDate.HasValue && !dueDate.HasValue
            && status is null && !settlementDateArgument.HasValue)
            throw new AiToolRejectedException("Indicá qué querés corregir del movimiento.");

        var nextStatus = status ?? current.Status;
        if ((current.MovementType == "Ingreso" && nextStatus == "Pagado")
            || (current.MovementType == "Egreso" && nextStatus == "Cobrado"))
            throw new AiToolRejectedException("El estado no corresponde al tipo de movimiento.");
        var settled = nextStatus is "Cobrado" or "Pagado";
        var nextSettlementDate = settled ? settlementDateArgument ?? current.SettlementDate : null;
        if (settled && !nextSettlementDate.HasValue)
            throw new AiToolRejectedException("Para un movimiento cobrado o pagado indicá la fecha efectiva.");
        if (!settled && nextStatus != "Anulado" && settlementDateArgument.HasValue)
            throw new AiToolRejectedException("Un movimiento pendiente o vencido no puede tener fecha efectiva.");
        if (nextSettlementDate.HasValue && nextSettlementDate > LocalToday(now))
            throw new AiToolRejectedException("La fecha efectiva del cobro o pago no puede ser futura.");

        var nextMovementDate = movementDate ?? current.MovementDate;
        var nextDueDate = dueDate ?? current.DueDate;
        if (nextDueDate.HasValue && nextDueDate < nextMovementDate)
            throw new AiToolRejectedException("El vencimiento no puede ser anterior a la fecha del movimiento.");

        Guid? categoryId = null;
        string? nextCategoryName = null;
        if (categoryName is not null)
        {
            var category = await ResolveMovementCategoryForUpdateAsync(current.MovementType, categoryName, ct);
            categoryId = category.Id;
            nextCategoryName = category.Name;
        }

        var changed = description is not null && !string.Equals(description, current.Description, StringComparison.Ordinal)
            || amount.HasValue && amount.Value != current.Amount
            || categoryId.HasValue && categoryId.Value != current.CategoryId
            || movementDate.HasValue && movementDate.Value != current.MovementDate
            || dueDate.HasValue && dueDate.Value != current.DueDate
            || status is not null && !string.Equals(status, current.Status, StringComparison.Ordinal)
            || settlementDateArgument.HasValue && settlementDateArgument.Value != current.SettlementDate;
        if (!changed) throw new AiToolRejectedException("El movimiento ya tiene esos valores.");

        var details = new List<AiActionDetailDto> { Detail("Movimiento", current.Description) };
        if (description is not null && !string.Equals(description, current.Description, StringComparison.Ordinal))
            details.Add(Detail("Descripción", $"{current.Description} → {description}"));
        if (amount.HasValue && amount.Value != current.Amount)
            details.Add(Detail("Monto", $"{current.Currency} {current.Amount.ToString("N2", Spanish)} → {amount.Value.ToString("N2", Spanish)}"));
        if (nextCategoryName is not null && categoryId != current.CategoryId)
            details.Add(Detail("Categoría", $"{current.CategoryName} → {nextCategoryName}"));
        if (movementDate.HasValue && movementDate.Value != current.MovementDate)
            details.Add(Detail("Fecha", $"{FormatDate(current.MovementDate)} → {FormatDate(movementDate.Value)}"));
        if (dueDate.HasValue && dueDate.Value != current.DueDate)
            details.Add(Detail("Vencimiento", $"{FormatOptionalDate(current.DueDate)} → {FormatDate(dueDate.Value)}"));
        if (status is not null && !string.Equals(status, current.Status, StringComparison.Ordinal))
            details.Add(Detail("Estado", $"{current.Status} → {status}"));
        if (settlementDateArgument.HasValue && settlementDateArgument.Value != current.SettlementDate)
            details.Add(Detail("Fecha efectiva", $"{FormatOptionalDate(current.SettlementDate)} → {FormatDate(settlementDateArgument.Value)}"));

        var normalized = new JsonObject
        {
            ["movementId"] = movementId.ToString(),
            ["expectedVersion"] = current.Version.ToString()
        };
        if (description is not null) normalized["description"] = description;
        if (amount.HasValue) normalized["amount"] = amount.Value;
        if (nextCategoryName is not null) normalized["category"] = nextCategoryName;
        if (movementDate.HasValue) normalized["date"] = movementDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (dueDate.HasValue) normalized["dueDate"] = dueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (status is not null) normalized["status"] = status;
        if (settlementDateArgument.HasValue) normalized["settlementDate"] = settlementDateArgument.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        return new AiActionProposalDto
        {
            ToolName = "finance.update_movement",
            Title = "Corregir movimiento financiero",
            Summary = $"Corregir el movimiento «{current.Description}».",
            Details = details,
            Arguments = normalized
        };
    }

    private async Task<(Guid Id, string Name)> ResolveMovementCategoryForUpdateAsync(string movementType, string categoryName, CancellationToken ct)
    {
        var parsedType = Enum.Parse<FinancialMovementType>(movementType);
        var categories = await dbContext.FinancialCategories.AsNoTracking()
            .Where(x => x.Activo && x.IsActive && x.MovementType == parsedType)
            .OrderBy(x => x.Name)
            .Select(x => new { x.Id, x.Name })
            .ToListAsync(ct);
        var matches = categories.Where(x => string.Equals(x.Name, categoryName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches = categories.Where(x => x.Name.Contains(categoryName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1)
            throw new AiToolRejectedException(matches.Count == 0
                ? $"No encontré la categoría «{categoryName}» para este movimiento."
                : $"La categoría «{categoryName}» es ambigua: {string.Join(", ", matches.Select(x => x.Name))}.");
        return (matches[0].Id, matches[0].Name);
    }

    private async Task<AiActionOutcomeDto> ExecuteExtendedActionAsync(AiExecutionContext actor, Guid actionId, AiActionProposalDto prepared, CancellationToken ct)
    {
        var args = prepared.Arguments;
        var now = DateTime.UtcNow;
        switch (prepared.ToolName)
        {
            case "tasks.update":
            {
                var taskId = GetGuid(args, "taskId")!.Value;
                var current = await tasks.GetByIdAsync(taskId, ct) ?? throw new AiToolRejectedException("La tarea ya no existe.");
                var request = ToUpsert(current);
                var before = TaskSnapshot(request);
                if (GetString(args, "title", 200) is { } title) request.Title = title;
                if (GetDate(args, "startDate") is { } start) request.StartDate = start;
                if (GetDate(args, "dueDate") is { } due) request.DueDate = due;
                if (GetString(args, "priority", 20) is { } priority) request.Priority = priority;
                if (GetGuid(args, "developerId") is { } developerId) { request.DeveloperId = developerId; request.ResponsibleId = null; }
                if (GetGuid(args, "responsibleUserId") is { } responsibleId) { request.ResponsibleId = responsibleId; request.DeveloperId = null; }
                var updated = await tasks.UpdateAsync(taskId, request, ct) ?? throw new AiToolRejectedException("La tarea ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, actualicé la tarea «{updated.Title}»" + (updated.DueDate.HasValue ? $" (vence el {FormatDate(updated.DueDate.Value)})." : "."),
                    Link = "/tareas", EntityId = taskId,
                    Source = Source("tasks.update", "Kodvian.Core.Application.Tasks", now, null, null, null, "/tareas"),
                    UndoData = new JsonObject { ["before"] = before, ["after"] = TaskSnapshot(ToUpsert(updated)) }
                };
            }
            case "tasks.delete":
            {
                var taskId = GetGuid(args, "taskId")!.Value;
                var task = await tasks.GetByIdAsync(taskId, ct)
                    ?? throw new AiToolRejectedException("La tarea ya no existe.");
                if (!await tasks.DeleteAsync(taskId, ct))
                    throw new AiToolRejectedException("La tarea ya no existe o no se pudo eliminar.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, eliminé la tarea «{task.Title}».",
                    Link = "/tareas",
                    EntityId = taskId,
                    Source = Source("tasks.delete", "Kodvian.Core.Application.Tasks", now, null, null, null, "/tareas")
                };
            }
            case "meetings.update":
            {
                var meetingId = GetGuid(args, "meetingId")!.Value;
                var current = await meetings.GetByIdAsync(actor.UserId, IsAdministrator(actor), meetingId, ct) ?? throw new AiToolRejectedException("La reunión ya no existe o no tenés permiso para modificarla.");
                var request = ToUpsert(current);
                var before = MeetingSnapshot(request);
                request.StartsAt = TimeZoneInfo.ConvertTimeToUtc(GetLocalDateTime(args, "startsAt")!.Value, BuenosAiresTimeZone);
                request.EndsAt = TimeZoneInfo.ConvertTimeToUtc(GetLocalDateTime(args, "endsAt")!.Value, BuenosAiresTimeZone);
                if (GetString(args, "title", 200) is { } title) request.Title = title;
                if (GetString(args, "location", 300) is { } location) request.Location = location;
                var updated = await meetings.UpdateAsync(actor.UserId, IsAdministrator(actor), meetingId, request, ct) ?? throw new AiToolRejectedException("La reunión ya no existe o no tenés permiso para modificarla.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, moví «{updated.Title}» al {ToLocal(updated.StartsAt).ToString("dddd d 'de' MMMM 'a las' HH:mm", Spanish)}.",
                    Link = "/agenda", EntityId = meetingId,
                    Source = Source("meetings.update", "Kodvian.Core.Application.Meetings", now, null, null, null, "/agenda"),
                    UndoData = new JsonObject { ["before"] = before, ["after"] = MeetingSnapshot(ToUpsert(updated)) }
                };
            }
            case "meetings.cancel":
            {
                var meetingId = GetGuid(args, "meetingId")!.Value;
                var cancelled = await meetings.CancelAsync(actor.UserId, IsAdministrator(actor), meetingId, ct) ?? throw new AiToolRejectedException("La reunión ya no existe o no tenés permiso para modificarla.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, cancelé «{cancelled.Title}».", Link = "/agenda", EntityId = meetingId,
                    Source = Source("meetings.cancel", "Kodvian.Core.Application.Meetings", now, null, null, null, "/agenda")
                };
            }
            case "projects.create":
            {
                var created = await projects.CreateAsync(new ProjectUpsertRequestDto
                {
                    ClientId = GetGuid(args, "clientId")!.Value,
                    Name = GetString(args, "name", 200)!,
                    Description = GetString(args, "description", 2000),
                    ResponsibleId = GetGuid(args, "responsibleUserId"),
                    Status = GetString(args, "status", 30) ?? "Planificacion",
                    Priority = GetString(args, "priority", 20) ?? "Media",
                    StartDate = GetDate(args, "startDate"),
                    EstimatedDeliveryDate = GetDate(args, "estimatedDeliveryDate"),
                    ClosingDate = GetDate(args, "closingDate"),
                    Budget = GetDecimal(args, "budget"),
                    ProgressPercentage = GetInt(args, "progressPercentage") ?? 0,
                    IsActive = true
                }, ct);
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, creé el proyecto «{created.Name}».",
                    Link = "/proyectos",
                    EntityId = created.Id,
                    Source = Source("projects.create", "Kodvian.Core.Application.Projects", now, null, null, null, "/proyectos")
                };
            }
            case "projects.update_status":
            {
                var projectId = GetGuid(args, "projectId")!.Value;
                var current = await projects.GetByIdAsync(projectId, ct) ?? throw new AiToolRejectedException("El proyecto ya no existe.");
                var updated = await projects.UpdateAsync(projectId, new ProjectUpsertRequestDto
                {
                    ClientId = current.ClientId,
                    Name = current.Name,
                    Description = current.Description,
                    CalendarColor = current.CalendarColor,
                    ResponsibleId = current.ResponsibleId,
                    Status = GetString(args, "status", 30) ?? current.Status,
                    Priority = current.Priority,
                    StartDate = current.StartDate,
                    EstimatedDeliveryDate = current.EstimatedDeliveryDate,
                    ClosingDate = current.ClosingDate,
                    Budget = current.Budget,
                    ProgressPercentage = GetInt(args, "progressPercentage") ?? current.ProgressPercentage,
                    IsActive = current.IsActive,
                    ExpectedUpdatedAt = current.UpdatedAt
                }, ct) ?? throw new AiToolRejectedException("El proyecto ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, actualicé el proyecto «{updated.Name}».",
                    Link = "/proyectos",
                    EntityId = updated.Id,
                    Source = Source("projects.update_status", "Kodvian.Core.Application.Projects", now, null, null, null, "/proyectos")
                };
            }
            case "projects.update":
            {
                var projectId = GetGuid(args, "projectId")!.Value;
                var current = await projects.GetByIdAsync(projectId, ct) ?? throw new AiToolRejectedException("El proyecto ya no existe.");
                var clearDescription = GetBool(args, "clearDescription") ?? false;
                var description = clearDescription
                    ? null
                    : HasArgument(args, "description") ? NormalizeOptionalText(GetString(args, "description", 2000)) : current.Description;
                var clearResponsible = GetBool(args, "clearResponsible") ?? false;
                var updated = await projects.UpdateAsync(projectId, new ProjectUpsertRequestDto
                {
                    ClientId = GetGuid(args, "clientId") ?? current.ClientId,
                    Name = GetString(args, "name", 200) ?? current.Name,
                    Description = description,
                    CalendarColor = GetString(args, "calendarColor", 20) ?? current.CalendarColor,
                    ResponsibleId = clearResponsible ? null : GetGuid(args, "responsibleUserId") ?? current.ResponsibleId,
                    Status = GetString(args, "status", 30) ?? current.Status,
                    Priority = GetString(args, "priority", 20) ?? current.Priority,
                    StartDate = HasArgument(args, "startDate") ? GetDate(args, "startDate") : current.StartDate,
                    EstimatedDeliveryDate = HasArgument(args, "estimatedDeliveryDate") ? GetDate(args, "estimatedDeliveryDate") : current.EstimatedDeliveryDate,
                    ClosingDate = HasArgument(args, "closingDate") ? GetDate(args, "closingDate") : current.ClosingDate,
                    Budget = HasArgument(args, "budget") ? GetDecimal(args, "budget") : current.Budget,
                    ProgressPercentage = GetInt(args, "progressPercentage") ?? current.ProgressPercentage,
                    IsActive = GetBool(args, "isActive") ?? current.IsActive,
                    ExpectedUpdatedAt = GetExpectedUpdatedAt(args, "expectedUpdatedAt")
                }, ct) ?? throw new AiToolRejectedException("El proyecto ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, actualicé la ficha del proyecto «{updated.Name}».",
                    Link = "/proyectos",
                    EntityId = updated.Id,
                    Source = Source("projects.update", "Kodvian.Core.Application.Projects", now, null, null, null, "/proyectos")
                };
            }
            case "projects.assign_developer":
            {
                var projectId = GetGuid(args, "projectId")!.Value;
                var assignment = await projectAssignments.CreateAsync(projectId, new ProjectDeveloperAssignmentCreateRequestDto
                {
                    DeveloperId = GetGuid(args, "developerId")!.Value,
                    Notes = GetString(args, "notes", 1000)
                }, ct);
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, asigné a «{assignment.DeveloperName}» al proyecto «{assignment.ProjectName}».",
                    Link = "/proyectos",
                    EntityId = assignment.Id,
                    Source = Source("projects.assign_developer", "Kodvian.Core.Application.Developers", now, null, null, null, "/proyectos")
                };
            }
            case "projects.unassign_developer":
            {
                var projectId = GetGuid(args, "projectId")!.Value;
                var developerId = GetGuid(args, "developerId")!.Value;
                var assignment = await dbContext.ProjectDeveloperAssignments.AsNoTracking()
                    .Where(x => x.ProjectId == projectId && x.DeveloperId == developerId && x.Activo)
                    .Select(x => new { x.Id, DeveloperName = x.Developer != null ? x.Developer.FullName : string.Empty })
                    .SingleOrDefaultAsync(ct)
                    ?? throw new AiToolRejectedException("La asignación ya no existe o ya fue desactivada.");
                if (!await projectAssignments.DeactivateAsync(assignment.Id, ct))
                    throw new AiToolRejectedException("La asignación ya no existe o ya fue desactivada.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, quité a «{assignment.DeveloperName}» del proyecto.",
                    Link = "/proyectos",
                    EntityId = assignment.Id,
                    Source = Source("projects.unassign_developer", "Kodvian.Core.Application.Developers", now, null, null, null, "/proyectos")
                };
            }
            case "developer_contracts.create":
            {
                var created = await developerContracts.CreateAsync(GetGuid(args, "projectId")!.Value, new ProjectDeveloperContractUpsertRequestDto
                {
                    DeveloperId = GetGuid(args, "developerId")!.Value,
                    PaymentMode = GetString(args, "paymentMode", 30)!,
                    Percentage = GetDecimal(args, "percentage"),
                    AgreedAmount = GetDecimal(args, "agreedAmount"),
                    Currency = GetString(args, "currency", 3),
                    StartDate = GetDate(args, "startDate")!.Value,
                    EndDate = GetDate(args, "endDate"),
                    IsActive = true,
                    Notes = GetString(args, "notes", 1000)
                }, ct);
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, creé el contrato de «{created.DeveloperName}» para «{created.ProjectName}».",
                    Link = "/proyectos",
                    EntityId = created.Id,
                    Source = Source("developer_contracts.create", "Kodvian.Core.Application.Developers", now, null, null, null, "/proyectos")
                };
            }
            case "developer_contracts.update":
            {
                var contractId = GetGuid(args, "contractId")!.Value;
                var updated = await developerContracts.UpdateAsync(contractId, new ProjectDeveloperContractUpsertRequestDto
                {
                    DeveloperId = GetGuid(args, "developerId")!.Value,
                    PaymentMode = GetString(args, "paymentMode", 30)!,
                    Percentage = GetDecimal(args, "percentage"),
                    AgreedAmount = GetDecimal(args, "agreedAmount"),
                    Currency = GetString(args, "currency", 3),
                    StartDate = GetDate(args, "startDate")!.Value,
                    EndDate = GetDate(args, "endDate"),
                    IsActive = GetBool(args, "isActive") ?? true,
                    Notes = GetString(args, "notes", 1000)
                }, ct) ?? throw new AiToolRejectedException("El contrato ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, actualicé el contrato de «{updated.DeveloperName}» en «{updated.ProjectName}».",
                    Link = "/proyectos",
                    EntityId = updated.Id,
                    Source = Source("developer_contracts.update", "Kodvian.Core.Application.Developers", now, null, null, null, "/proyectos")
                };
            }
            case "developer_contracts.cancel":
            {
                var contractId = GetGuid(args, "contractId")!.Value;
                if (!await developerContracts.CancelAsync(contractId, ct))
                    throw new AiToolRejectedException("El contrato ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = "Listo, anulé el contrato y sus pagos y egresos asociados.",
                    Link = "/proyectos",
                    EntityId = contractId,
                    Source = Source("developer_contracts.cancel", "Kodvian.Core.Application.Developers", now, null, null, null, "/proyectos")
                };
            }
            case "developer_payments.create":
            {
                var contractId = GetGuid(args, "contractId")!.Value;
                var created = await developerPayments.CreateAsync(contractId, new DeveloperPaymentCreateRequestDto
                {
                    PaymentDate = GetDate(args, "paymentDate")!.Value,
                    Amount = GetDecimal(args, "amount")!.Value,
                    Currency = GetString(args, "currency", 3)!,
                    AppliedCurrency = GetString(args, "appliedCurrency", 3)!,
                    AppliedAmount = GetDecimal(args, "appliedAmount")!.Value,
                    ExistingMovementId = GetGuid(args, "existingMovementId"),
                    RequestId = actionId,
                    ExpectedVersion = Guid.Empty,
                    PeriodYear = GetInt(args, "periodYear")!.Value,
                    PeriodMonth = GetInt(args, "periodMonth")!.Value,
                    Reference = GetString(args, "reference", 120),
                    Notes = GetString(args, "notes", 1000)
                }, ct);
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, registré el pago de {created.Currency} {created.Amount.ToString("N2", Spanish)}.",
                    Link = "/finanzas",
                    EntityId = created.Id,
                    Source = Source("developer_payments.create", "Kodvian.Core.Application.Developers", now, null, null, created.Currency, "/finanzas")
                };
            }
            case "developer_payments.update":
            {
                var paymentId = GetGuid(args, "paymentId")!.Value;
                var updated = await developerPayments.UpdateAsync(paymentId, new DeveloperPaymentCreateRequestDto
                {
                    PaymentDate = GetDate(args, "paymentDate")!.Value,
                    Amount = GetDecimal(args, "amount")!.Value,
                    Currency = GetString(args, "currency", 3)!,
                    AppliedCurrency = GetString(args, "appliedCurrency", 3)!,
                    AppliedAmount = GetDecimal(args, "appliedAmount")!.Value,
                    ExistingMovementId = GetGuid(args, "existingMovementId"),
                    RequestId = Guid.Empty,
                    ExpectedVersion = GetGuid(args, "expectedVersion")!.Value,
                    PeriodYear = GetInt(args, "periodYear")!.Value,
                    PeriodMonth = GetInt(args, "periodMonth")!.Value,
                    Reference = GetString(args, "reference", 120),
                    Notes = GetString(args, "notes", 1000)
                }, ct);
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, actualicé el pago de {updated.Currency} {updated.Amount.ToString("N2", Spanish)}.",
                    Link = "/finanzas",
                    EntityId = updated.Id,
                    Source = Source("developer_payments.update", "Kodvian.Core.Application.Developers", now, null, null, updated.Currency, "/finanzas")
                };
            }
            case "developer_payments.cancel":
            {
                var paymentId = GetGuid(args, "paymentId")!.Value;
                await developerPayments.CancelAsync(paymentId, GetGuid(args, "expectedVersion")!.Value, ct);
                return new AiActionOutcomeDto
                {
                    Message = "Listo, anulé el pago y su egreso vinculado.",
                    Link = "/finanzas",
                    EntityId = paymentId,
                    Source = Source("developer_payments.cancel", "Kodvian.Core.Application.Developers", now, null, null, null, "/finanzas")
                };
            }
            case "clients.update_status":
            {
                var clientId = GetGuid(args, "clientId")!.Value;
                var updated = await clients.ChangeStatusAsync(clientId, new ChangeClientStatusRequestDto
                {
                    Status = GetString(args, "status", 30)!
                }, ct) ?? throw new AiToolRejectedException("El cliente ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, actualicé el estado de «{updated.CommercialName}».",
                    Link = "/clientes",
                    EntityId = updated.Id,
                    Source = Source("clients.update_status", "Kodvian.Core.Application.Clients", now, null, null, null, "/clientes")
                };
            }
            case "clients.update":
            {
                var clientId = GetGuid(args, "clientId")!.Value;
                var current = await clients.GetByIdAsync(clientId, ct) ?? throw new AiToolRejectedException("El cliente ya no existe.");
                var updated = await clients.UpdateAsync(clientId, new ClientUpsertRequestDto
                {
                    CommercialName = GetString(args, "commercialName", 160) ?? current.CommercialName,
                    LegalName = GetClientOptionalText(args, "legalName", 200, current.LegalName),
                    TaxId = GetClientOptionalText(args, "taxId", 50, current.TaxId),
                    ContactName = GetClientOptionalText(args, "contactName", 160, current.ContactName),
                    ContactEmail = GetClientOptionalText(args, "contactEmail", 200, current.ContactEmail),
                    ContactPhone = GetClientOptionalText(args, "contactPhone", 60, current.ContactPhone),
                    Address = GetClientOptionalText(args, "address", 250, current.Address),
                    City = GetClientOptionalText(args, "city", 100, current.City),
                    Province = GetClientOptionalText(args, "province", 100, current.Province),
                    Country = GetClientOptionalText(args, "country", 100, current.Country),
                    Status = GetString(args, "status", 30) ?? current.Status,
                    ServiceType = GetClientOptionalText(args, "serviceType", 120, current.ServiceType),
                    MonthlyAmount = HasArgument(args, "monthlyAmount") ? GetDecimal(args, "monthlyAmount") : current.MonthlyAmount,
                    BillingDay = HasArgument(args, "billingDay") ? GetInt(args, "billingDay") : current.BillingDay,
                    Notes = GetClientOptionalText(args, "notes", 2000, current.Notes),
                    IsActive = GetBool(args, "isActive") ?? current.IsActive
                }, ct) ?? throw new AiToolRejectedException("El cliente ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, actualicé la ficha de «{updated.CommercialName}».",
                    Link = "/clientes",
                    EntityId = updated.Id,
                    Source = Source("clients.update", "Kodvian.Core.Application.Clients", now, null, null, null, "/clientes")
                };
            }
            case "finance.settle_movement":
            {
                var movementId = GetGuid(args, "movementId")!.Value;
                var current = await movements.GetByIdAsync(movementId, ct)
                    ?? throw new AiToolRejectedException("El movimiento ya no existe.");
                var settlementDate = GetDate(args, "settlementDate")!.Value;
                var status = current.MovementType == "Ingreso" ? "Cobrado" : "Pagado";
                var updated = await movements.UpdateAsync(movementId, ToSettlementRequest(current, status, settlementDate), ct)
                    ?? throw new AiToolRejectedException("El movimiento ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, registré el {(current.MovementType == "Ingreso" ? "cobro" : "pago")} de «{updated.Description}».",
                    Link = "/finanzas",
                    EntityId = updated.Id,
                    Source = Source("finance.settle_movement", "Kodvian.Core.Application.Finances", now, null, null, updated.Currency, "/finanzas")
                };
            }
            case "finance.update_movement":
            {
                var movementId = GetGuid(args, "movementId")!.Value;
                var current = await movements.GetByIdAsync(movementId, ct)
                    ?? throw new AiToolRejectedException("El movimiento ya no existe.");
                var categoryId = current.CategoryId;
                if (GetString(args, "category", 100) is { } categoryName)
                    categoryId = (await ResolveMovementCategoryForUpdateAsync(current.MovementType, categoryName, ct)).Id;
                var status = NormalizeOption(GetEnum(args, "status", MovementStatuses), MovementStatuses) ?? current.Status;
                var settlementDate = status is "Cobrado" or "Pagado"
                    ? GetDate(args, "settlementDate") ?? current.SettlementDate
                    : null;
                if (status is "Cobrado" or "Pagado" && !settlementDate.HasValue)
                    throw new AiToolRejectedException("Para un movimiento cobrado o pagado indicá la fecha efectiva.");
                var updated = await movements.UpdateAsync(movementId, new FinancialMovementUpsertRequestDto
                {
                    MovementType = current.MovementType,
                    CategoryId = categoryId,
                    ClientId = current.ClientId,
                    ProviderId = current.ProviderId,
                    ProjectId = current.ProjectId,
                    Description = GetString(args, "description", 300) ?? current.Description,
                    Amount = GetDecimal(args, "amount") ?? current.Amount,
                    Currency = current.Currency,
                    Nature = current.Nature,
                    Funding = current.Funding,
                    PartnerId = current.PartnerId,
                    SettlementDate = settlementDate,
                    SettlementDateEstimated = settlementDate.HasValue && GetDate(args, "settlementDate") is null
                        ? current.SettlementDateEstimated
                        : false,
                    ExpectedVersion = current.Version,
                    RequestId = Guid.Empty,
                    MovementDate = GetDate(args, "date") ?? current.MovementDate,
                    DueDate = GetDate(args, "dueDate") ?? current.DueDate,
                    Status = status,
                    PaymentMethod = current.PaymentMethod,
                    ReceiptNumber = current.ReceiptNumber,
                    Notes = current.Notes
                }, ct) ?? throw new AiToolRejectedException("El movimiento ya no existe.");
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, actualicé el movimiento «{updated.Description}».",
                    Link = "/finanzas",
                    EntityId = updated.Id,
                    Source = Source("finance.update_movement", "Kodvian.Core.Application.Finances", now, null, null, updated.Currency, "/finanzas")
                };
            }
            case "finance.create_movement":
            {
                var type = GetString(args, "type", 20)!;
                var parsedType = Enum.Parse<FinancialMovementType>(type);
                var categoryName = GetString(args, "category", 100)!;
                var categoryId = await dbContext.FinancialCategories.AsNoTracking()
                    .Where(x => x.Activo && x.IsActive && x.MovementType == parsedType && x.Name == categoryName).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
                    ?? throw new AiToolRejectedException("La categoría ya no está disponible.");
                var settled = GetBool(args, "settled") ?? false;
                var date = GetDate(args, "date")!.Value;
                var created = await movements.CreateAsync(actor.UserId, new FinancialMovementUpsertRequestDto
                {
                    // El id de la acción se usa como identificador de operación: si se reintenta, no se duplica el movimiento.
                    RequestId = actionId,
                    MovementType = type,
                    CategoryId = categoryId,
                    Amount = GetDecimal(args, "amount")!.Value,
                    Currency = GetString(args, "currency", 3)!,
                    Description = GetString(args, "description", 300)!,
                    MovementDate = date,
                    DueDate = GetDate(args, "dueDate"),
                    Status = settled ? (parsedType == FinancialMovementType.Ingreso ? "Cobrado" : "Pagado") : "Pendiente",
                    SettlementDate = settled ? date : null,
                    ClientId = GetGuid(args, "clientId"),
                    ProjectId = GetGuid(args, "projectId"),
                    Nature = "Operacion",
                    Funding = "Empresa"
                }, ct);
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, registré {(parsedType == FinancialMovementType.Ingreso ? "el ingreso" : "el gasto")} de {created.Currency} {created.Amount.ToString("N2", Spanish)} ({created.Description}).",
                    Link = "/finanzas", EntityId = created.Id,
                    Source = Source("finance.create_movement", "Kodvian.Core.Application.Finances", now, null, null, created.Currency, "/finanzas")
                };
            }
            case "clients.create_prospect":
            {
                var created = await clients.CreateAsync(new ClientUpsertRequestDto
                {
                    CommercialName = GetString(args, "name", 160)!,
                    ServiceType = GetString(args, "serviceType", 120),
                    Status = "Prospecto",
                    IsActive = true
                }, ct);
                return new AiActionOutcomeDto
                {
                    Message = $"Listo, creé el prospecto «{created.CommercialName}».", Link = "/clientes", EntityId = created.Id,
                    Source = Source("clients.create_prospect", "Kodvian.Core.Application.Clients", now, null, null, null, "/clientes")
                };
            }
            case "preferences.update":
            {
                var before = await AiPreferencesService.LoadAsync(dbContext, actor.UserId, ct);
                var after = AiPreferenceRules.Normalize(new AiUserPreferencesDto
                {
                    PreferredCurrency = GetString(args, "preferredCurrency", 3), DefaultMeetingMinutes = GetInt(args, "defaultMeetingMinutes"),
                    DefaultTaskPriority = GetString(args, "defaultTaskPriority", 20), ResponseStyle = GetString(args, "responseStyle", 20),
                    DefaultScope = GetString(args, "defaultScope", 10), Notes = GetString(args, "notes", AiPreferenceRules.MaxNotesLength)
                });
                await AiPreferencesService.SaveAsync(dbContext, actor.UserId, after, ct);
                return new AiActionOutcomeDto
                {
                    Message = "Listo, guardé tus preferencias. Las voy a tener en cuenta desde la próxima respuesta.",
                    EntityId = actor.UserId,
                    UndoData = new JsonObject { ["before"] = PreferencesSnapshot(before), ["after"] = PreferencesSnapshot(after) }
                };
            }
            default:
                throw new AiToolRejectedException("La acción solicitada no está habilitada.");
        }
    }

    public async Task<AiActionOutcomeDto> UndoActionAsync(AiExecutionContext actor, Guid actionId, string toolName, Guid entityId, JsonObject undoData, CancellationToken cancellationToken)
    {
        var definition = Definitions.SingleOrDefault(x => x.Name == toolName && x.RequiresConfirmation)
            ?? throw new AiToolRejectedException("La acción no se puede deshacer.");
        if (!CanUse(actor, definition))
        {
            await WriteAuditAsync(actor, actionId, toolName, "Denied", "permission_denied", cancellationToken);
            throw new AiToolRejectedException("No tenés permisos para deshacer esta acción.");
        }
        if (!await sessionValidator.IsValidAsync(actor.UserId, actor.SessionVersion, cancellationToken))
        {
            await WriteAuditAsync(actor, actionId, toolName, "Denied", "session_revoked", cancellationToken);
            throw new UnauthorizedAccessException("La sesión dejó de estar vigente.");
        }

        var outcome = await RunGuardedAsync(actor, actionId, toolName, () => UndoCoreAsync(actor, toolName, entityId, undoData, cancellationToken), cancellationToken);
        await WriteAuditAsync(actor, actionId, toolName, "Undone", "user_undo", cancellationToken);
        return outcome;
    }

    private async Task<AiActionOutcomeDto> UndoCoreAsync(AiExecutionContext actor, string toolName, Guid entityId, JsonObject undoData, CancellationToken ct)
    {
        const string changedSince = "Alguien la modificó después de confirmarla; revisala desde su pantalla.";
        var now = DateTime.UtcNow;
        switch (toolName)
        {
            case "tasks.create":
            {
                var task = await dbContext.Tasks.AsNoTracking().Where(x => x.Id == entityId).Select(x => new { x.Titulo, x.FechaActualizacion, x.Activo }).SingleOrDefaultAsync(ct)
                    ?? throw new AiToolRejectedException("La tarea ya no existe.");
                if (task.FechaActualizacion.HasValue || !task.Activo) throw new AiToolRejectedException(changedSince);
                // Las tareas solo se eliminan canceladas: se cancela y se elimina en el mismo paso.
                await tasks.UpdateStatusAsync(entityId, new TaskStatusUpdateRequestDto { Status = "Cancelada" }, ct);
                await tasks.DeleteAsync(entityId, ct);
                return new AiActionOutcomeDto { Message = $"Deshice la creación de «{task.Titulo}».", Link = "/tareas", Source = Source("tasks.create", "Kodvian.Core.Application.Tasks", now, null, null, null, "/tareas") };
            }
            case "tasks.update_status":
            {
                var task = await dbContext.Tasks.AsNoTracking().Where(x => x.Id == entityId).Select(x => new { x.Titulo, x.Estado, x.DeveloperId, x.ResponsableId }).SingleOrDefaultAsync(ct)
                    ?? throw new AiToolRejectedException("La tarea ya no existe.");
                if (!actor.Permissions.Contains(PermissionCodes.TasksWrite) && !await IsOwnTaskAsync(actor, task.DeveloperId, task.ResponsableId, ct))
                    throw new AiToolRejectedException("Solo podés cambiar el estado de tus propias tareas.");
                if (!string.Equals(task.Estado.ToString(), undoData["newStatus"]?.GetValue<string>(), StringComparison.Ordinal)) throw new AiToolRejectedException(changedSince);
                var previous = undoData["previousStatus"]!.GetValue<string>();
                await tasks.UpdateStatusAsync(entityId, new TaskStatusUpdateRequestDto { Status = previous, KanbanOrder = undoData["previousKanbanOrder"]?.GetValue<int>() ?? 0 }, ct);
                return new AiActionOutcomeDto { Message = $"Listo, «{task.Titulo}» volvió a {StatusLabel(previous)}.", Link = "/tareas", Source = Source("tasks.update_status", "Kodvian.Core.Application.Tasks", now, null, null, null, "/tareas") };
            }
            case "tasks.update":
            {
                var current = await tasks.GetByIdAsync(entityId, ct) ?? throw new AiToolRejectedException("La tarea ya no existe.");
                var request = ToUpsert(current);
                if (!JsonNode.DeepEquals(TaskSnapshot(request), undoData["after"])) throw new AiToolRejectedException(changedSince);
                var before = undoData["before"]!.AsObject();
                request.Title = before["title"]!.GetValue<string>();
                request.StartDate = ParseOptionalDate(before["startDate"]);
                request.DueDate = ParseOptionalDate(before["dueDate"]);
                request.Priority = before["priority"]!.GetValue<string>();
                request.DeveloperId = ParseOptionalGuid(before["developerId"]);
                request.ResponsibleId = ParseOptionalGuid(before["responsibleId"]);
                await tasks.UpdateAsync(entityId, request, ct);
                return new AiActionOutcomeDto { Message = $"Listo, la tarea «{request.Title}» volvió a como estaba.", Link = "/tareas", Source = Source("tasks.update", "Kodvian.Core.Application.Tasks", now, null, null, null, "/tareas") };
            }
            case "meetings.create":
            {
                var cancelled = await meetings.CancelAsync(actor.UserId, IsAdministrator(actor), entityId, ct) ?? throw new AiToolRejectedException("La reunión ya no existe o no tenés permiso para modificarla.");
                return new AiActionOutcomeDto { Message = $"Deshice la reunión «{cancelled.Title}» (quedó cancelada).", Link = "/agenda", Source = Source("meetings.create", "Kodvian.Core.Application.Meetings", now, null, null, null, "/agenda") };
            }
            case "meetings.update":
            {
                var current = await meetings.GetByIdAsync(actor.UserId, IsAdministrator(actor), entityId, ct) ?? throw new AiToolRejectedException("La reunión ya no existe o no tenés permiso para modificarla.");
                var request = ToUpsert(current);
                if (!JsonNode.DeepEquals(MeetingSnapshot(request), undoData["after"])) throw new AiToolRejectedException(changedSince);
                var before = undoData["before"]!.AsObject();
                request.StartsAt = DateTime.Parse(before["startsAt"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                request.EndsAt = DateTime.Parse(before["endsAt"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                request.Title = before["title"]!.GetValue<string>();
                request.Location = before["location"]?.GetValue<string>();
                await meetings.UpdateAsync(actor.UserId, IsAdministrator(actor), entityId, request, ct);
                return new AiActionOutcomeDto { Message = $"Listo, «{request.Title}» volvió a su horario original.", Link = "/agenda", Source = Source("meetings.update", "Kodvian.Core.Application.Meetings", now, null, null, null, "/agenda") };
            }
            case "preferences.update":
            {
                if (entityId != actor.UserId) throw new AiToolRejectedException("Estas preferencias no son tuyas.");
                var current = await AiPreferencesService.LoadAsync(dbContext, actor.UserId, ct);
                if (!JsonNode.DeepEquals(PreferencesSnapshot(current), undoData["after"])) throw new AiToolRejectedException("Las preferencias cambiaron después; revisalas desde Preferencias.");
                await AiPreferencesService.SaveAsync(dbContext, actor.UserId, PreferencesFromSnapshot(undoData["before"]!.AsObject()), ct);
                return new AiActionOutcomeDto { Message = "Listo, tus preferencias volvieron a como estaban." };
            }
            default:
                throw new AiToolRejectedException("Esta acción no se puede deshacer.");
        }
    }

    private static TaskUpsertRequestDto ToUpsert(Kodvian.Core.Application.Tasks.Dtos.TaskDetailDto task) => new()
    {
        ProjectId = task.ProjectId, Title = task.Title, Description = task.Description, DeveloperId = task.DeveloperId, ResponsibleId = task.ResponsibleId,
        Status = task.Status, Priority = task.Priority, StartDate = task.StartDate, DueDate = task.DueDate, FinishedDate = task.FinishedDate,
        EstimatedHours = task.EstimatedHours, RealHours = task.RealHours, KanbanOrder = task.KanbanOrder, IsActive = task.IsActive
    };

    private static MeetingUpsertRequestDto ToUpsert(Kodvian.Core.Application.Meetings.Dtos.MeetingDto meeting) => new()
    {
        ProjectId = meeting.ProjectId, Title = meeting.Title, Description = meeting.Description, StartsAt = DateTime.SpecifyKind(meeting.StartsAt, DateTimeKind.Utc),
        EndsAt = DateTime.SpecifyKind(meeting.EndsAt, DateTimeKind.Utc), Priority = meeting.Priority, Status = meeting.Status, Link = meeting.Link, Location = meeting.Location,
        ParticipantIds = meeting.Participants.Select(x => x.Id).ToArray()
    };

    private static JsonObject TaskSnapshot(TaskUpsertRequestDto task) => new()
    {
        ["title"] = task.Title,
        ["startDate"] = task.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["dueDate"] = task.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["priority"] = task.Priority,
        ["developerId"] = task.DeveloperId?.ToString(),
        ["responsibleId"] = task.ResponsibleId?.ToString()
    };

    private static JsonObject MeetingSnapshot(MeetingUpsertRequestDto meeting) => new()
    {
        ["startsAt"] = DateTime.SpecifyKind(meeting.StartsAt, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        ["endsAt"] = DateTime.SpecifyKind(meeting.EndsAt, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        ["title"] = meeting.Title,
        ["location"] = meeting.Location
    };

    private static DateOnly? ParseOptionalDate(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static Guid? ParseOptionalGuid(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id) ? id : null;

    private static DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), BuenosAiresTimeZone);

    private static string FormatRange(DateTime start, DateTime end) =>
        $"{start.ToString("ddd d/M HH:mm", Spanish)}–{end:HH:mm}" + (end.Date != start.Date ? $" del {end.ToString("d/M", Spanish)}" : string.Empty);

    private static string FormatOptionalDate(DateOnly? date) => date.HasValue ? FormatDate(date.Value) : "sin fecha";

    private static decimal? GetDecimal(JsonObject args, string property)
    {
        if (!args.TryGetPropertyValue(property, out var value) || value is null) return null;
        // Sirve tanto para valores que vienen del JSON del modelo como para valores numéricos creados en código (int, double, decimal).
        if (value is JsonValue number && number.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && decimal.TryParse(number.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedNumber)) return Math.Round(parsedNumber, 2);
        if (value is JsonValue textValue && textValue.TryGetValue<string>(out var text)
            && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)) return Math.Round(parsed, 2);
        throw new AiToolRejectedException($"El parámetro {property} no es válido.");
    }

    private static JsonObject NumberSchema(decimal min, decimal max) => new() { ["type"] = "number", ["minimum"] = min, ["maximum"] = max };
}
