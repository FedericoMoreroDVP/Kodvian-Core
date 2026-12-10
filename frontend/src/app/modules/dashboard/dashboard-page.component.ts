import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';

import { AuthSessionService } from '../../core/auth/auth-session.service';
import { CurrentUser } from '../../core/auth/auth.models';
import { GlobalSearchService } from '../../core/services/global-search.service';
import { AgendaService } from '../agenda/services/agenda.service';
import { Reunion } from '../agenda/models/agenda.models';
import { ProyectoListado } from '../proyectos/models/proyectos.models';
import { ProyectosService } from '../proyectos/services/proyectos.service';
import { DashboardOverview } from './models/dashboard.models';
import { DashboardService } from './services/dashboard.service';

@Component({
  selector: 'app-dashboard-page',
  standalone: true,
  imports: [DatePipe, RouterLink, MatButtonModule, MatIconModule, MatSnackBarModule],
  templateUrl: './dashboard-page.component.html',
  styleUrl: './dashboard-page.component.scss'
})
export class DashboardPageComponent implements OnInit {
  private readonly authSession = inject(AuthSessionService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dashboardService = inject(DashboardService);
  private readonly globalSearch = inject(GlobalSearchService);
  private readonly proyectosService = inject(ProyectosService);
  private readonly agendaService = inject(AgendaService);
  private readonly snackBar = inject(MatSnackBar);

  cargando = false;
  cargandoProyectos = false;
  cargandoReuniones = false;
  user: CurrentUser | null = null;
  readonly fechaActualLabel = new Intl.DateTimeFormat('es-AR', {
    weekday: 'long',
    day: 'numeric',
    month: 'long'
  }).format(new Date());
  terminoBusqueda = '';
  proyectos: ProyectoListado[] = [];
  reunionesDeHoy: Reunion[] = [];

  resumen: DashboardOverview = {
    kpis: {
      activeClients: 0,
      projectsInProgress: 0,
      overdueTasks: 0,
      tasksForToday: 0,
      monthlyIncome: 0,
      monthlyExpense: 0,
      monthlyResult: 0,
      pendingCollections: 0,
      pendingPayments: 0
    },
    priorityTasks: [],
    upcomingCollections: [],
    recentMovements: []
  };

  ngOnInit(): void {
    this.globalSearch.query$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((query) => {
        this.terminoBusqueda = query.trim().toLowerCase();
      });

    this.authSession.ensureSessionLoaded().subscribe((user) => {
      this.user = user;

      if (this.can('projects.read')) {
        this.cargarProyectos();
      }

      if (this.can('meetings.read')) {
        this.cargarReunionesDeHoy();
      }
    });

    this.cargarResumen();
  }

  cargarResumen(): void {
    this.cargando = true;

    this.dashboardService.obtenerResumen().subscribe({
      next: (data) => {
        this.resumen = data;
        this.cargando = false;
      },
      error: () => {
        this.cargando = false;
        this.snackBar.open('Ocurrió un error al cargar el resumen del dashboard.', 'Cerrar', { duration: 3500 });
      }
    });
  }

  cargarProyectos(): void {
    this.cargandoProyectos = true;

    this.proyectosService.obtenerListado({ pageNumber: 1, pageSize: 4 }).subscribe({
      next: (data) => {
        this.proyectos = data.items;
        this.cargandoProyectos = false;
      },
      error: () => {
        this.proyectos = [];
        this.cargandoProyectos = false;
      }
    });
  }

  cargarReunionesDeHoy(): void {
    const now = new Date();
    const from = new Date(now);
    const to = new Date(now);
    from.setHours(0, 0, 0, 0);
    to.setHours(23, 59, 59, 999);
    this.cargandoReuniones = true;

    this.agendaService.obtenerTodasLasReuniones({
      from: from.toISOString(),
      to: to.toISOString()
    }).subscribe({
      next: (meetings) => {
        this.reunionesDeHoy = meetings
          .filter((meeting) => meeting.status !== 'Cancelada')
          .sort((a, b) => new Date(a.startsAt).getTime() - new Date(b.startsAt).getTime());
        this.cargandoReuniones = false;
      },
      error: () => {
        this.reunionesDeHoy = [];
        this.cargandoReuniones = false;
      }
    });
  }

  mostrarEstado(status: string): string {
    const labels: Record<string, string> = {
      EnCurso: 'En curso',
      Finalizado: 'Completado',
      Finalizada: 'Completada',
      Planificacion: 'Planificación',
      Presupuestado: 'Presupuestado',
      Pausado: 'Pausado',
      Cancelado: 'Cancelado',
      Cancelada: 'Cancelada',
      Pendiente: 'Pendiente',
      Bloqueada: 'Bloqueada'
    };

    return labels[status] ?? status;
  }

  claseEstado(status: string): string {
    if (status === 'EnCurso') return 'status-progress';
    if (status === 'Finalizado' || status === 'Finalizada') return 'status-done';
    if (status === 'Cancelado' || status === 'Cancelada' || status === 'Bloqueada') return 'status-danger';
    return 'status-review';
  }

  iconoMovimiento(type: string): string {
    return type === 'Ingreso' ? 'south_west' : 'north_east';
  }

  iniciales(value: string | undefined): string {
    const parts = (value ?? '').trim().split(/\s+/).filter(Boolean);
    if (parts.length >= 2) {
      return `${parts[0][0]}${parts[1][0]}`.toUpperCase();
    }

    return (parts[0]?.slice(0, 2) || '—').toUpperCase();
  }

  formatearMonto(value: number | undefined, currency = 'ARS'): string {
    return new Intl.NumberFormat('es-AR', {
      style: 'currency',
      currency,
      currencyDisplay: 'code',
      maximumFractionDigits: 0
    }).format(value ?? 0);
  }

  hora(value: string | undefined): string {
    if (!value) return '—';
    return new Intl.DateTimeFormat('es-AR', { hour: '2-digit', minute: '2-digit' }).format(new Date(value));
  }

  can(permission: string): boolean {
    return this.user?.permissions.includes(permission) ?? false;
  }

  get nombreUsuario(): string {
    const name = this.user?.fullName?.trim() || 'equipo';
    return name.split(/\s+/)[0];
  }

  get tareasPendientes(): number {
    return this.resumen.kpis.overdueTasks + this.resumen.kpis.tasksForToday;
  }

  get resumenFinanciero() {
    return this.resumen.finance?.currencies.find((item) => item.currency === 'ARS')
      ?? this.resumen.finance?.currencies[0];
  }

  get monedaFinanciera(): string {
    return this.resumenFinanciero?.currency ?? 'ARS';
  }

  get proximaReunion(): Reunion | undefined {
    return this.reunionesDeHoy.find((meeting) => new Date(meeting.endsAt).getTime() >= Date.now());
  }

  get proyectosVisibles(): ProyectoListado[] {
    if (!this.terminoBusqueda) return this.proyectos;

    return this.proyectos.filter((project) => [
      project.name,
      project.clientName,
      project.responsibleName
    ].some((value) => value?.toLowerCase().includes(this.terminoBusqueda)));
  }

  get tareasVisibles() {
    if (!this.terminoBusqueda) return this.resumen.priorityTasks;

    return this.resumen.priorityTasks.filter((task) => [
      task.title,
      task.projectName,
      task.responsibleName
    ].some((value) => value?.toLowerCase().includes(this.terminoBusqueda)));
  }

  mostrarExportacion(): void {
    this.snackBar.open('La exportación del resumen estará disponible próximamente.', 'Cerrar', { duration: 2800 });
  }
}
