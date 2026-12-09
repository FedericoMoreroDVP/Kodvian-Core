using Kodvian.Core.Application.Common.Files;
using Kodvian.Core.Application.Common.Models;
using Kodvian.Core.Application.Meetings.Requests;
using Kodvian.Core.Application.Projects.Requests;
using Kodvian.Core.Application.Tasks.Requests;
using Kodvian.Core.Domain.Entities;
using Kodvian.Core.Infrastructure.Persistence;
using Kodvian.Core.Infrastructure.Services;
using Kodvian.Core.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using DomainTaskStatus = Kodvian.Core.Domain.Enums.TaskStatus;

namespace Kodvian.Core.Application.Tests;

public sealed class ConcurrencyProtectionTests
{
    [Fact]
    public async Task TaskUpdateRejectsAnObsoleteUpdatedAt()
    {
        await using var db = CreateDb();
        var client = new Client { CommercialName = "Cliente" };
        var project = new Project { Cliente = client, Nombre = "Proyecto" };
        var creator = new User { FullName = "Creador", Email = "creator@example.test", PasswordHash = "hash" };
        var updatedAt = DateTime.UtcNow;
        var task = new TaskItem
        {
            Proyecto = project,
            CreadoPor = creator,
            Titulo = "Tarea",
            FechaActualizacion = updatedAt
        };
        db.AddRange(client, project, creator, task);
        await db.SaveChangesAsync();

        var service = new TaskService(db, new NoStorage(), NullLogger<TaskService>.Instance);
        var request = new TaskUpsertRequestDto
        {
            ProjectId = project.Id,
            Title = "Cambio obsoleto",
            Status = DomainTaskStatus.Pendiente.ToString(),
            Priority = "Media",
            ExpectedUpdatedAt = updatedAt.AddSeconds(-1)
        };

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            service.UpdateAsync(task.Id, request));
    }

    [Fact]
    public async Task MeetingUpdateRejectsAnObsoleteUpdatedAt()
    {
        await using var db = CreateDb();
        var client = new Client { CommercialName = "Cliente" };
        var project = new Project { Cliente = client, Nombre = "Proyecto" };
        var creator = new User { FullName = "Creador", Email = "meeting@example.test", PasswordHash = "hash" };
        var updatedAt = DateTime.UtcNow;
        var meeting = new Meeting
        {
            Proyecto = project,
            CreadoPor = creator,
            Titulo = "Reunión",
            Inicio = DateTime.UtcNow.AddHours(1),
            Fin = DateTime.UtcNow.AddHours(2),
            FechaActualizacion = updatedAt
        };
        db.AddRange(client, project, creator, meeting);
        await db.SaveChangesAsync();

        var service = new MeetingService(db);
        var request = new MeetingUpsertRequestDto
        {
            ProjectId = project.Id,
            Title = "Cambio obsoleto",
            StartsAt = DateTime.UtcNow.AddHours(1),
            EndsAt = DateTime.UtcNow.AddHours(2),
            ExpectedUpdatedAt = updatedAt.AddSeconds(-1)
        };

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            service.UpdateAsync(creator.Id, true, meeting.Id, request));
    }

    [Fact]
    public async Task ProjectUpdateRejectsAnObsoleteUpdatedAt()
    {
        await using var db = CreateDb();
        var client = new Client { CommercialName = "Cliente" };
        var project = new Project
        {
            Cliente = client,
            Nombre = "Proyecto",
            FechaActualizacion = DateTime.UtcNow
        };
        db.AddRange(client, project);
        await db.SaveChangesAsync();

        var service = new ProjectService(db, new NoStorage(), Options.Create(new StorageOptions()));
        var request = new ProjectUpsertRequestDto
        {
            ClientId = client.Id,
            Name = "Cambio obsoleto",
            CalendarColor = "#5AB0FF",
            ExpectedUpdatedAt = project.FechaActualizacion!.Value.AddSeconds(-1)
        };

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            service.UpdateAsync(project.Id, request));
    }

    [Fact]
    public async Task MyWorkStatusUpdateRejectsAnObsoleteUpdatedAt()
    {
        await using var db = CreateDb();
        var developerId = Guid.NewGuid();
        var project = new Project { Nombre = "Proyecto" };
        var task = new TaskItem
        {
            Proyecto = project,
            Titulo = "Tarea",
            DeveloperId = developerId,
            FechaActualizacion = DateTime.UtcNow
        };
        db.AddRange(project, task);
        await db.SaveChangesAsync();

        var service = new MyWorkService(db);
        var request = new TaskStatusUpdateRequestDto
        {
            Status = DomainTaskStatus.EnCurso.ToString(),
            ExpectedUpdatedAt = task.FechaActualizacion!.Value.AddSeconds(-1)
        };

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            service.UpdateTaskStatusAsync(developerId, task.Id, request));
    }

    private static KodvianDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<KodvianDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private sealed class NoStorage : IFileStorageService
    {
        public Task<string> SaveAsync(byte[] content, string extension, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<byte[]> ReadAsync(string storagePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string storagePath, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
