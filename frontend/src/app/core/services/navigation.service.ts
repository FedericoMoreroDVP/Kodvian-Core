import { Injectable } from '@angular/core';

import { CurrentUser } from '../auth/auth.models';
import { NavigationItem } from '../../shared/models/navigation-item.model';

@Injectable({
  providedIn: 'root'
})
export class NavigationService {
  private readonly items: NavigationItem[] = [
    { label: 'Resumen', icon: 'dashboard', route: '/dashboard', permission: 'dashboard.read', group: 'General' },
    { label: 'Proyectos', icon: 'folder_open', route: '/proyectos', permission: 'projects.read', group: 'General' },
    { label: 'Tareas', icon: 'task_alt', route: '/tareas', permission: 'tasks.read', group: 'General' },
    { label: 'Clientes', icon: 'groups', route: '/clientes', permission: 'clients.read', group: 'General' },
    { label: 'Agenda', icon: 'calendar_month', route: '/agenda', permission: 'meetings.read', group: 'General' },
    { label: 'Finanzas', icon: 'account_balance_wallet', route: '/finanzas', permission: 'finances.read', group: 'General' },
    { label: 'Oficina Inteligente', icon: 'auto_awesome', route: '/oficina-inteligente', permission: 'ai.office.use', group: 'Herramientas' },
    { label: 'Mi trabajo', icon: 'work_outline', route: '/mi-trabajo', permission: 'developer.work.read', group: 'Herramientas' },
    { label: 'Equipo', icon: 'engineering', route: '/equipo', permission: 'team.read', group: 'Herramientas' },
    { label: 'Visión financiera', icon: 'insights', route: '/vision-financiera', permission: 'finances.read', group: 'Herramientas' },
    { label: 'Administración', icon: 'admin_panel_settings', route: '/administracion', permission: 'administration.read', group: 'Sistema' }
  ];

  getItems(user: CurrentUser | null): NavigationItem[] {
    if (!user) {
      return [];
    }

    return this.items.filter(item => (!item.permission || user.permissions.includes(item.permission))
      && (item.route !== '/administracion' || user.roles.includes('Administrador')));
  }
}
