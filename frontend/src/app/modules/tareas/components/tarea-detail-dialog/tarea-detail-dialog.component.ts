import { Component, Inject, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { AuthSessionService } from '../../../../core/auth/auth-session.service';
import { TareaAttachmentsComponent } from '../tarea-attachments/tarea-attachments.component';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';

import { parseIsoDate } from '../../../../core/date.utils';
import { TareaDetalle } from '../../models/tareas.models';

@Component({
  selector: 'app-tarea-detail-dialog',
  standalone: true,
  imports: [TareaAttachmentsComponent, MatDialogModule, MatButtonModule, MatIconModule],
  templateUrl: './tarea-detail-dialog.component.html',
  styleUrl: './tarea-detail-dialog.component.scss'
})
export class TareaDetailDialogComponent {
  private readonly session = inject(AuthSessionService);
  private readonly dialogRef = inject(MatDialogRef<TareaDetailDialogComponent>);
  busy = false;
  get canWriteAttachments(): boolean {
    const user = this.session.user;
    return !!user && (user.permissions.includes('tasks.write') ||
      (this.tarea.isActive && !!user.developerId && user.developerId === this.tarea.developerId && user.permissions.includes('developer.tasks.status.write')));
  }
  setBusy(value: boolean): void { this.busy = value; this.dialogRef.disableClose = value; }
  constructor(@Inject(MAT_DIALOG_DATA) public readonly tarea: TareaDetalle) {}

  valor(texto?: string | number | null): string {
    return texto === null || texto === undefined || texto === '' ? '-' : String(texto);
  }

  mostrarFecha(fecha?: string | null): string {
    if (!fecha) return '-';
    const date = parseIsoDate(fecha.split('T')[0]);
    if (!date) return fecha;
    return `${String(date.getDate()).padStart(2, '0')}/${String(date.getMonth() + 1).padStart(2, '0')}/${date.getFullYear()}`;
  }

  mostrarFechaHora(fecha?: string | null): string {
    if (!fecha) return '-';
    const date = new Date(fecha);
    if (Number.isNaN(date.getTime())) return this.mostrarFecha(fecha);
    return new Intl.DateTimeFormat('es-AR', {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit'
    }).format(date);
  }

  mostrarHoras(horas?: number | null): string {
    return horas === null || horas === undefined ? '-' : `${horas} h`;
  }

  mostrarEstado(estado: string): string {
    if (estado === 'EnCurso') return 'En curso';
    return estado;
  }
}
